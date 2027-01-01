using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Audorix.Ruentis.PhonePush;
using Audorix.Ruentis.PushGateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 126: a server and the real push gateway together. Google sees a number; the phone gets the text from its server.</summary>
public sealed class PhoneGatewayTests
{
    private const string Token = "fcm-registration-token-for-bens-phone:APA91b";
    private const string Key = "bens-phone-secret-0123456789-abcdefghijk";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Google_gets_only_a_number_and_the_phone_gets_the_text_from_its_server(string provider)
    {
        await using var gateway = await Gateway.StartAsync();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartServerAsync(db, gateway);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        Assert.Contains("push_key_invalid", await (await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = Token, key = "short" })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = Token, key = Key }));
        // An app from before the gateway: it could not show anything.
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = "token-of-an-older-app-of-ben" }));

        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        await SendAsync(ana, direct, "Are you there?");
        var (server, id, token) = await gateway.NextAsync();
        Assert.Equal(Token, token);
        Assert.DoesNotContain(gateway.Google, m => m.Contains("Ana", StringComparison.Ordinal) || m.Contains("there?", StringComparison.Ordinal) || m.Contains(direct.ToString(), StringComparison.Ordinal));

        // The phone asks without a session. Another key, or none, opens nothing.
        using var phone = api.CreateClient();
        foreach (var wrong in new[] { null, "", Key + "x", new string('a', 40) })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await FetchAsync(phone, id, wrong)).StatusCode);
        }

        var answer = await FetchAsync(phone, id, Key);
        Assert.True(answer.Headers.CacheControl!.NoStore);
        var notice = await JsonAsync(answer);
        Assert.Equal(("Ana", "Are you there?", $"/conversations?id={direct}", direct), (notice.GetProperty("title").GetString(), notice.GetProperty("body").GetString(),
            notice.GetProperty("url").GetString(), notice.GetProperty("conversationId").GetGuid()));
        Assert.True(notice.GetProperty("sequence").GetInt64() > 0);
        Assert.Equal((2, 2), (notice.GetProperty("unread").GetInt32(), notice.GetProperty("unreadTotal").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await FetchAsync(phone, id, Key)).StatusCode); // the first answer may have been lost

        // The text waits protected in the database.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
            Assert.DoesNotContain(await context.PushedNotices.Select(n => n.ProtectedContent).ToListAsync(Ct), c => c.Contains("there?", StringComparison.Ordinal));
            Assert.DoesNotContain(await context.NativePushDevices.Select(d => d.KeyHash).ToListAsync(Ct), k => k == Key);
        }

        // A message deleted before the phone asked is not shown any more.
        var deleted = await SendAsync(ana, direct, "Sent by mistake");
        var second = await gateway.NextAsync();
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{direct}/messages/{deleted}"));
        Assert.Equal(HttpStatusCode.NotFound, (await FetchAsync(phone, second.Id, Key)).StatusCode);

        // After signing out, the phone gets nothing and its waiting notifications are over.
        await SendAsync(ana, direct, "Last one");
        var third = await gateway.NextAsync();
        Assert.Equal(server, third.Server);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/auth/logout"));
        Assert.Equal(HttpStatusCode.NotFound, (await FetchAsync(phone, third.Id, Key)).StatusCode);
        Assert.DoesNotContain(gateway.Google, m => m.Contains("older-app", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Notifications_wait_while_the_gateway_is_away_and_a_forgotten_server_registers_again(string provider)
    {
        await using var gateway = await Gateway.StartAsync();
        gateway.Link.Away = true;
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartServerAsync(db, gateway, phones: null);
        var (admin, adminId) = await SignedInAsync(api, "admin@example.org", "Admin");
        await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = admin;
        async Task<HttpResponseMessage> ChooseAsync(string phones) =>
            await admin.SendAsync(HttpMethod.Put, "/api/v1/admin/settings", new { values = new Dictionary<string, object?> { ["Notifications:Phones"] = phones } });
        Assert.Equal("own", (await JsonAsync(await admin.GetAsync("/api/v1/admin/notifications/phones"))).GetProperty("delivery").GetString());
        AssertStatus(HttpStatusCode.OK, await ChooseAsync("gateway"));
        await BecomeContactsAsync(ana, anaId, ben, benId);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = Token, key = Key }));
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        await SendAsync(ana, direct, "While it is away");
        var status = await StatusAsync(admin, s => s.GetProperty("problem").GetString() == "gateway_unreachable");
        Assert.Equal(("gateway", JsonValueKind.Null, 1, 0), (status.GetProperty("delivery").GetString(), status.GetProperty("serverId").ValueKind, status.GetProperty("androidPhones").GetInt32(), status.GetProperty("oldApps").GetInt32()));
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync("/api/v1/admin/notifications/phones")).StatusCode);

        gateway.Link.Away = false;
        await NoLongerWaitAsync(api);
        await gateway.NextAsync();
        status = await StatusAsync(admin, s => s.GetProperty("lastSentAtUtc").ValueKind != JsonValueKind.Null);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("problem").ValueKind);
        var first = status.GetProperty("serverId").GetString()!;
        Assert.Equal(first, (await JsonAsync(await ben.GetAsync("/api/v1/notifications/devices"))).GetProperty("gatewayServer").GetString());

        // The gateway forgot this server (its data was lost): the notification still arrives, under a new number.
        Assert.True(gateway.Store.Remove(Guid.Parse(first)));
        await SendAsync(ana, direct, "After the loss");
        await StatusAsync(admin, s => s.GetProperty("problem").GetString() == "key_invalid" || s.GetProperty("serverId").GetString() != first);
        await NoLongerWaitAsync(api);
        var (server, id, _) = await gateway.NextAsync();
        Assert.NotEqual(first, server);
        using var phone = api.CreateClient();
        Assert.Equal("After the loss", (await JsonAsync(await FetchAsync(phone, id, Key))).GetProperty("body").GetString());

        // Blocked: administrators see it.
        gateway.Store.Block(Guid.Parse(server), true);
        await SendAsync(ana, direct, "Blocked");
        await StatusAsync(admin, s => s.GetProperty("problem").GetString() == "server_blocked");
        gateway.Store.Block(Guid.Parse(server), false);
        await NoLongerWaitAsync(api);
        await gateway.NextAsync();

        // Another choice: the gateway forgets the server, and phones get nothing.
        AssertStatus(HttpStatusCode.OK, await ChooseAsync("off"));
        status = await StatusAsync(admin, s => s.GetProperty("serverId").ValueKind == JsonValueKind.Null);
        Assert.Equal("off", status.GetProperty("delivery").GetString());
        Assert.Null(gateway.Store.Find(Guid.Parse(server)));
        Assert.Empty((await JsonAsync(await ben.GetAsync("/api/v1/notifications/devices"))).GetProperty("platforms").EnumerateArray());
        AssertStatus(HttpStatusCode.BadRequest, await ChooseAsync("pigeon"));
    }

    [Fact]
    public async Task A_phone_that_is_gone_is_forgotten_and_a_failed_one_is_tried_again()
    {
        await using var gateway = await Gateway.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartServerAsync(db, gateway);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = Token, key = Key }));
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();

        gateway.GoogleStatus = HttpStatusCode.ServiceUnavailable;
        await SendAsync(ana, direct, "Twice");
        var failed = await gateway.NextAsync();
        await WaitAsync(api, c => c.PushedNotices.AnyAsync(n => n.Attempts == 1, Ct));
        gateway.GoogleStatus = HttpStatusCode.OK;
        await NoLongerWaitAsync(api);
        Assert.Equal(failed.Id, (await gateway.NextAsync()).Id);

        gateway.GoogleStatus = HttpStatusCode.NotFound;
        await SendAsync(ana, direct, "Nobody home");
        await gateway.NextAsync();
        await WaitAsync(api, async c => !await c.NativePushDevices.AnyAsync(Ct) && !await c.PushedNotices.AnyAsync(Ct));

        // The same phone, now somebody else's: what waited for Ben is not Carl's.
        gateway.GoogleStatus = HttpStatusCode.OK;
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = Token, key = Key }));
        await SendAsync(ana, direct, "For Ben only");
        var last = await gateway.NextAsync();
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _3 = carl;
        AssertStatus(HttpStatusCode.NoContent, await carl.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = Token, key = Key }));
        using var phone = api.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await FetchAsync(phone, last.Id, Key)).StatusCode);
    }

    private static async Task<RuentisApiFactory> StartServerAsync(TestDatabase db, Gateway gateway, string? phones = "gateway") => await StartAsync(db, new()
    {
        ["Notifications:DispatchInterval"] = "00:00:00.200",
        ["Notifications:EmailEnabled"] = "false",
        ["Notifications:GatewayUrl"] = "https://push.test",
        ["Notifications:Phones"] = phones,
    }, s => s.AddHttpClient("push-gateway").ConfigurePrimaryHttpMessageHandler(() => gateway.Link));

    private static async Task<Guid> SendAsync(ApiSession from, Guid conversation, string body)
    {
        var response = await from.PostAsync($"/api/v1/conversations/{conversation}/messages", new { clientMessageId = Guid.NewGuid().ToString("N"), body });
        AssertStatus(HttpStatusCode.Created, response);
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<HttpResponseMessage> FetchAsync(HttpClient phone, string id, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/notifications/phone/{id}");
        if (key is not null)
        {
            request.Headers.Add("X-Ruentis-Phone-Key", key);
        }

        return await phone.SendAsync(request, Ct);
    }

    private static async Task<JsonElement> StatusAsync(ApiSession admin, Func<JsonElement, bool> until)
    {
        JsonElement status = default;
        for (var i = 0; i < 150; i++)
        {
            status = await JsonAsync(await admin.GetAsync("/api/v1/admin/notifications/phones"));
            if (until(status))
            {
                return status;
            }

            await Task.Delay(100, Ct);
        }

        Assert.Fail(status.GetRawText());
        return status;
    }

    private static async Task WaitAsync(RuentisApiFactory api, Func<RuentisDbContext, Task<bool>> until)
    {
        for (var i = 0; i < 150; i++)
        {
            await using var scope = api.Services.CreateAsyncScope();
            if (await until(scope.ServiceProvider.GetRequiredService<RuentisDbContext>()))
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        Assert.Fail("It did not happen.");
    }

    /// <summary>Instead of waiting half a minute for the next attempt.</summary>
    private static async Task NoLongerWaitAsync(RuentisApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        await context.PushGatewayRegistrations.ExecuteUpdateAsync(s => s.SetProperty(r => r.WaitUntilTicks, 0), Ct);
        await context.PushedNotices.Where(n => n.NextAttemptTicks > 0).ExecuteUpdateAsync(s => s.SetProperty(n => n.NextAttemptTicks, 1), Ct);
    }

    /// <summary>The push gateway itself, with an invented Google.</summary>
    private sealed class Gateway : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"ruentis-gateway-{Guid.NewGuid():N}");
        private WebApplication _app = null!;
        private int _seen;

        public GatewayLink Link { get; private set; } = null!;

        public ConcurrentQueue<string> Google { get; } = new();

        public HttpStatusCode GoogleStatus { get; set; } = HttpStatusCode.OK;

        public GatewayStore Store => _app.Services.GetRequiredService<GatewayStore>();

        public static async Task<Gateway> StartAsync()
        {
            var gateway = new Gateway();
            Directory.CreateDirectory(gateway._folder);
            using var google = RSA.Create(2048);
            var settings = new Dictionary<string, string?>
            {
                ["Gateway:DatabasePath"] = Path.Combine(gateway._folder, "gateway.db"),
                ["Notifications:Fcm:ServiceAccountJson"] = JsonSerializer.Serialize(new { project_id = "ruentis-test", client_email = "push@example.test", private_key = google.ExportPkcs8PrivateKeyPem(), token_uri = "https://oauth.test/token" }),
                ["Notifications:Fcm:Endpoint"] = "https://fcm.test",
            };
            gateway._app = GatewayApp.Create([$"--contentRoot={gateway._folder}"], builder =>
            {
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Configuration.AddInMemoryCollection(settings);
                builder.Logging.ClearProviders();
            }, services => services.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeGoogle(gateway)));
            await gateway._app.StartAsync(Ct);
            gateway.Link = new GatewayLink(new Uri(gateway._app.Urls.Single()));
            return gateway;
        }

        /// <summary>The next notification Google got.</summary>
        public async Task<(string Server, string Id, string Token)> NextAsync()
        {
            for (var i = 0; i < 150 && Google.Count <= _seen; i++)
            {
                await Task.Delay(100, Ct);
            }

            Assert.True(Google.Count > _seen, "Google got no notification.");
            var message = JsonDocument.Parse(Google.ElementAt(_seen++)).RootElement.GetProperty("message");
            var data = message.GetProperty("data");
            Assert.Equal(["server", "id"], data.EnumerateObject().Select(p => p.Name));
            return (data.GetProperty("server").GetString()!, data.GetProperty("id").GetString()!, message.GetProperty("token").GetString()!);
        }

        public async ValueTask DisposeAsync()
        {
            await _app.DisposeAsync();
            Link.Close();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
                // The system clears its temporary folder.
            }
        }
    }

    /// <summary>The network between the server and the gateway: https://push.test leads to the gateway on this computer.</summary>
    private sealed class GatewayLink(Uri address) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _network = new(new SocketsHttpHandler());

        public bool Away { get; set; }

        public void Close() => _network.Dispose();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("push.test", request.RequestUri!.Host);
            if (Away)
            {
                throw new HttpRequestException("The gateway is away.");
            }

            request.RequestUri = new Uri(address, request.RequestUri.PathAndQuery);
            return await _network.SendAsync(request, cancellationToken);
        }
    }

    private sealed class FakeGoogle(Gateway gateway) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host == "oauth.test")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"access-1","expires_in":3600}""", Encoding.UTF8, "application/json") };
            }

            var status = gateway.GoogleStatus;
            gateway.Google.Enqueue(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status) { Content = new StringContent("{}") };
        }
    }
}
