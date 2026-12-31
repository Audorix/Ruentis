using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.PhonePush;
using Audorix.Ruentis.PushGateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 125: the push gateway, started for real on this computer, with invented Google and Apple services.</summary>
public sealed class PushGatewayTests
{
    private const string Android = "fcm-registration-token-of-a-phone:APA91b";
    private static readonly string Apple = new('a', 64);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_server_registers_itself_and_notifies_phones_without_telling_what_the_message_says()
    {
        await using var gateway = await Gateway.StartAsync();
        var (server, key) = await gateway.RegisterAsync();

        var answer = await gateway.SendAsync(key, new { platform = "android", token = Android, id = "note-0001", expiresInSeconds = 60 }, new { platform = "ios", token = Apple, id = "note-0002" });
        Assert.Equal(["delivered", "delivered"], await OutcomesAsync(answer));

        // Google and Apple get the numbers of the server and the notification, and nothing else to read.
        var google = JsonDocument.Parse(gateway.Services.Requests.Single(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal)).Body).RootElement.GetProperty("message");
        Assert.Equal((Android, "60s"), (google.GetProperty("token").GetString(), google.GetProperty("android").GetProperty("ttl").GetString()));
        Assert.Equal($$"""{"server":"{{server}}","id":"note-0001"}""", google.GetProperty("data").GetRawText());
        var apple = gateway.Services.Requests.Single(r => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal));
        Assert.Equal($"https://apns.test/3/device/{Apple}", apple.Url);
        Assert.Equal($$$"""{"aps":{"alert":{"title":"Ruentis","body":"New message"},"sound":"default","mutable-content":1},"body":{"server":"{{{server}}}","id":"note-0002"}}""", apple.Body);

        var view = await gateway.ViewAsync(key);
        Assert.Equal((server, 2, 2, JsonValueKind.Null), (view.GetProperty("serverId").GetString(), view.GetProperty("phones").GetInt32(), view.GetProperty("sentToday").GetInt32(), view.GetProperty("phoneLimit").ValueKind));
        Assert.Equal(["android", "ios"], view.GetProperty("platforms").EnumerateArray().Select(p => p.GetString()));

        // Neither the file nor the log contains a key or a token.
        var file = Encoding.Latin1.GetString(await gateway.ReadDatabaseAsync());
        foreach (var secret in new[] { key, Android, Apple, "note-0001" })
        {
            Assert.DoesNotContain(secret, file, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(gateway.Log, line => line.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Each_phone_has_its_own_result_and_phones_that_are_gone_no_longer_count()
    {
        await using var gateway = await Gateway.StartAsync();
        var (_, key) = await gateway.RegisterAsync();
        await gateway.SendAsync(key, new { platform = "android", token = Android, id = "note-0001" }, new { platform = "ios", token = Apple, id = "note-0002" });

        gateway.Services.Fcm = HttpStatusCode.NotFound;
        gateway.Services.Apns = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(["gone", "failed", "invalid", "invalid", "invalid", "invalid"], await OutcomesAsync(await gateway.SendAsync(key,
            new { platform = "android", token = Android, id = "note-0003" }, new { platform = "ios", token = Apple, id = "note-0004" },
            new { platform = "windows", token = Android, id = "note-0005" }, new { platform = "ios", token = "zz", id = "note-0006" },
            new { platform = "android", token = Android, id = "Ana says hello" }, null)));
        var view = await gateway.ViewAsync(key);
        Assert.Equal((1, 8), (view.GetProperty("phones").GetInt32(), view.GetProperty("sentToday").GetInt32()));

        // An invented token never counts.
        await gateway.SendAsync(key, new { platform = "android", token = "invented-token-of-nobody", id = "note-0007" });
        Assert.Equal(1, (await gateway.ViewAsync(key)).GetProperty("phones").GetInt32());

        foreach (var count in new[] { 0, 101 })
        {
            var refused = await gateway.SendAsync(key, [.. Enumerable.Range(0, count).Select(i => new { platform = "android", token = Android, id = $"note-{i:0000}" })]);
            Assert.Equal((HttpStatusCode.BadRequest, "notifications_invalid"), (refused.StatusCode, await CodeAsync(refused)));
        }
    }

    [Fact]
    public async Task Only_the_right_key_opens_a_server_and_it_can_be_replaced_blocked_and_removed()
    {
        await using var gateway = await Gateway.StartAsync();
        var (server, key) = await gateway.RegisterAsync();
        var (_, other) = await gateway.RegisterAsync();
        foreach (var wrong in new[] { null, "", "secret", key[..^1] + (key[^1] == 'A' ? 'B' : 'A'), key[..37] + other[37..] })
        {
            var refused = await gateway.RequestAsync(HttpMethod.Get, "/v1/servers/me", wrong);
            Assert.Equal((HttpStatusCode.Unauthorized, "key_invalid"), (refused.StatusCode, await CodeAsync(refused)));
        }

        var replaced = await JsonAsync(await gateway.RequestAsync(HttpMethod.Post, "/v1/servers/me/key", key));
        var fresh = replaced.GetProperty("key").GetString()!;
        Assert.Equal(server, replaced.GetProperty("serverId").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await gateway.RequestAsync(HttpMethod.Get, "/v1/servers/me", key)).StatusCode);
        Assert.Equal(["delivered"], await OutcomesAsync(await gateway.SendAsync(fresh, new { platform = "android", token = Android, id = "note-0001" })));

        // Audorix blocks a server at the command line, while the gateway runs.
        Assert.Equal((0, "Done."), gateway.Command("block", server));
        var blocked = await gateway.SendAsync(fresh, new { platform = "android", token = Android, id = "note-0002" });
        Assert.Equal((HttpStatusCode.Forbidden, "server_blocked"), (blocked.StatusCode, await CodeAsync(blocked)));
        Assert.Contains("1 phones, 1 sent today, BLOCKED", gateway.Command("servers").Output, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await gateway.RequestAsync(HttpMethod.Delete, "/v1/servers/me", fresh)).StatusCode);
        Assert.Equal((0, "Done."), gateway.Command("unblock", server));
        Assert.Equal((1, "There is no server with this number."), gateway.Command("block", Guid.NewGuid().ToString("N")));
        Assert.Equal(1, gateway.Command("limit", server, "0").Code);

        Assert.Equal(HttpStatusCode.NoContent, (await gateway.RequestAsync(HttpMethod.Delete, "/v1/servers/me", fresh)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await gateway.RequestAsync(HttpMethod.Get, "/v1/servers/me", fresh)).StatusCode);
        Assert.DoesNotContain(server, gateway.Command("servers").Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_much_is_refused_for_a_server_a_phone_and_an_address()
    {
        await using var gateway = await Gateway.StartAsync(new()
        {
            ["Gateway:RegistrationsPerAddressPerDay"] = "2",
            ["Gateway:NotificationsPerMinute"] = "100",
            ["Gateway:NotificationsPerDay"] = "150",
            ["Gateway:NotificationsPerPhonePerMinute"] = "3",
        });
        var (_, key) = await gateway.RegisterAsync();
        await gateway.RegisterAsync();
        var third = await gateway.RequestAsync(HttpMethod.Post, "/v1/servers", null);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_registrations"), (third.StatusCode, await CodeAsync(third)));

        object[] Many(int count) => [.. Enumerable.Range(0, count).Select(i => new { platform = "android", token = Android, id = $"note-{i:0000}" })];
        Assert.Equal(["delivered", "delivered", "delivered", "too_many"], await OutcomesAsync(await gateway.SendAsync(key, Many(4))));
        var busy = await gateway.SendAsync(key, Many(97));
        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_notifications"), (busy.StatusCode, await CodeAsync(busy)));
        Assert.NotNull(busy.Headers.RetryAfter);

        await gateway.SendAsync(key, Many(96));
        gateway.Time.Advance(TimeSpan.FromMinutes(1));
        var tomorrow = await gateway.SendAsync(key, Many(51));
        Assert.Equal((HttpStatusCode.TooManyRequests, "daily_limit"), (tomorrow.StatusCode, await CodeAsync(tomorrow)));
        gateway.Time.Advance(TimeSpan.FromDays(1));
        Assert.Equal("delivered", (await OutcomesAsync(await gateway.SendAsync(key, Many(51))))[0]);
        await gateway.RegisterAsync();
    }

    [Fact]
    public async Task A_limit_of_phones_refuses_new_ones_and_keeps_those_that_count()
    {
        await using var gateway = await Gateway.StartAsync(new() { ["Gateway:PhoneLimit"] = "2" });
        var (server, key) = await gateway.RegisterAsync();
        static object Phone(int number) => new { platform = "android", token = $"registration-token-of-phone-{number}", id = "note-0001" };
        Assert.Equal(["delivered"], await OutcomesAsync(await gateway.SendAsync(key, Phone(1))));
        Assert.Equal(["delivered", "delivered", "phone_limit", "delivered"], await OutcomesAsync(await gateway.SendAsync(key, Phone(1), Phone(2), Phone(3), Phone(2))));
        Assert.Equal(["phone_limit", "delivered"], await OutcomesAsync(await gateway.SendAsync(key, Phone(3), Phone(1))));
        Assert.Equal(2, (await gateway.ViewAsync(key)).GetProperty("phoneLimit").GetInt32());

        // A server can have its own limit, or none.
        gateway.Command("limit", server, "3");
        Assert.Equal(["delivered", "phone_limit"], await OutcomesAsync(await gateway.SendAsync(key, Phone(3), Phone(4))));
        gateway.Command("limit", server, "none");
        Assert.Equal(["delivered"], await OutcomesAsync(await gateway.SendAsync(key, Phone(4))));
        gateway.Command("limit", server, "default");
        Assert.Equal(["phone_limit"], await OutcomesAsync(await gateway.SendAsync(key, Phone(5))));

        // Phones without a notification for 30 days make room.
        gateway.Time.Advance(TimeSpan.FromDays(GatewayStore.PhoneDays));
        Assert.Equal(["delivered"], await OutcomesAsync(await gateway.SendAsync(key, Phone(5))));
        Assert.Equal(1, (await gateway.ViewAsync(key)).GetProperty("phones").GetInt32());
    }

    [Fact]
    public async Task Without_credentials_or_with_registration_closed_it_says_so()
    {
        await using var gateway = await Gateway.StartAsync(new() { ["Notifications:Apns:Key"] = null, ["Notifications:Apns:KeyId"] = null, ["Notifications:Apns:TeamId"] = null });
        var (_, key) = await gateway.RegisterAsync();
        Assert.Equal(["not_available"], await OutcomesAsync(await gateway.SendAsync(key, new { platform = "ios", token = Apple, id = "note-0001" })));
        Assert.Equal(["android"], (await gateway.ViewAsync(key)).GetProperty("platforms").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(HttpStatusCode.OK, (await gateway.RequestAsync(HttpMethod.Get, "/health", null)).StatusCode);

        await using var closed = await Gateway.StartAsync(new() { ["Gateway:AllowRegistration"] = "false" });
        var refused = await closed.RequestAsync(HttpMethod.Post, "/v1/servers", null);
        Assert.Equal((HttpStatusCode.Forbidden, "registration_closed"), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Fact]
    public async Task Old_rows_are_forgotten_but_blocked_servers_stay_blocked()
    {
        await using var gateway = await Gateway.StartAsync();
        var (used, key) = await gateway.RegisterAsync();
        var (never, _) = await gateway.RegisterAsync();
        var (blocked, _) = await gateway.RegisterAsync();
        gateway.Command("block", blocked);
        await gateway.SendAsync(key, new { platform = "android", token = Android, id = "note-0001" });

        gateway.Time.Advance(TimeSpan.FromDays(100));
        gateway.Store.Clean();
        var servers = gateway.Command("servers").Output;
        Assert.Equal((true, false, true), (servers.Contains(used, StringComparison.Ordinal), servers.Contains(never, StringComparison.Ordinal), servers.Contains(blocked, StringComparison.Ordinal)));
        Assert.False(gateway.Store.Known(Guid.Parse(used), [GatewayKeys.Hash(Android)])[0]);

        gateway.Time.Advance(TimeSpan.FromDays(300));
        gateway.Store.Clean();
        servers = gateway.Command("servers").Output;
        Assert.Equal((false, true), (servers.Contains(used, StringComparison.Ordinal), servers.Contains(blocked, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(null, null, "127.0.0.1")]
    [InlineData("127.0.0.1", "203.0.113.7", "203.0.113.7")]
    [InlineData("10.0.0.0/8", "203.0.113.7", "127.0.0.1")]
    public async Task The_address_behind_a_proxy_is_believed_only_from_a_named_proxy(string? proxy, string? forwarded, string counted)
    {
        await using var gateway = await Gateway.StartAsync(new() { ["Gateway:TrustedProxies:0"] = proxy, ["Gateway:RegistrationsPerAddressPerDay"] = "1" });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/servers");
        if (forwarded is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwarded);
        }

        Assert.Equal(HttpStatusCode.Created, (await gateway.Http.SendAsync(request, Ct)).StatusCode);
        Assert.False(gateway.Limiter.TryTake($"new:{counted}", 1, 1, TimeSpan.FromDays(1)));
    }

    [Fact]
    public void Wrong_settings_are_named()
    {
        Assert.Empty(new GatewaySettings().Validate());
        Assert.Contains("TrustedProxies", Assert.Single(new GatewaySettings { TrustedProxies = ["proxy"] }.Validate()), StringComparison.Ordinal);
        Assert.Contains("NotificationsPerMinute", Assert.Single(new GatewaySettings { NotificationsPerMinute = 99 }.Validate()), StringComparison.Ordinal);
        Assert.Contains("PhoneLimit", Assert.Single(new GatewaySettings { PhoneLimit = 0 }.Validate()), StringComparison.Ordinal);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string?> CodeAsync(HttpResponseMessage response) => (await JsonAsync(response)).GetProperty("code").GetString();

    private static async Task<string[]> OutcomesAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await JsonAsync(response)).GetProperty("results").EnumerateArray().Select(r => r.GetProperty("outcome").GetString()!)];
    }

    private sealed class Gateway : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"ruentis-gateway-{Guid.NewGuid():N}");
        private WebApplication _app = null!;

        public PushServices Services { get; } = new();

        public ManualTime Time { get; } = new();

        public ConcurrentQueue<string> Log { get; } = new();

        public HttpClient Http { get; private set; } = null!;

        public GatewayStore Store => _app.Services.GetRequiredService<GatewayStore>();

        public GatewayLimiter Limiter => _app.Services.GetRequiredService<GatewayLimiter>();

        public static async Task<Gateway> StartAsync(Dictionary<string, string?>? settings = null)
        {
            var gateway = new Gateway();
            Directory.CreateDirectory(gateway._folder);
            using var google = RSA.Create(2048);
            using var apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var all = new Dictionary<string, string?>
            {
                ["Gateway:DatabasePath"] = Path.Combine(gateway._folder, "data", "gateway.db"),
                ["Notifications:Fcm:ServiceAccountJson"] = JsonSerializer.Serialize(new { project_id = "ruentis-test", client_email = "push@example.test", private_key = google.ExportPkcs8PrivateKeyPem(), token_uri = "https://oauth.test/token" }),
                ["Notifications:Fcm:Endpoint"] = "https://fcm.test",
                ["Notifications:Apns:Key"] = apple.ExportPkcs8PrivateKeyPem(),
                ["Notifications:Apns:KeyId"] = "KEY123ABCD",
                ["Notifications:Apns:TeamId"] = "TEAM123ABC",
                ["Notifications:Apns:Endpoint"] = "https://apns.test",
            };
            foreach (var (name, value) in settings ?? [])
            {
                all[name] = value;
            }

            // In a folder of its own, so that no settings file of another program is read.
            gateway._app = GatewayApp.Create([$"--contentRoot={gateway._folder}"], builder =>
            {
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Configuration.AddInMemoryCollection(all.Where(s => s.Value is not null));
                builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(new Lines(gateway.Log));
            }, services =>
            {
                services.AddSingleton<TimeProvider>(gateway.Time);
                services.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => gateway.Services);
                services.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => gateway.Services);
            });
            await gateway._app.StartAsync(Ct);
            gateway.Http = new HttpClient { BaseAddress = new Uri(gateway._app.Urls.Single()) };
            return gateway;
        }

        public async Task<(string Server, string Key)> RegisterAsync()
        {
            var response = await RequestAsync(HttpMethod.Post, "/v1/servers", null);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var body = await JsonAsync(response);
            return (body.GetProperty("serverId").GetString()!, body.GetProperty("key").GetString()!);
        }

        public Task<HttpResponseMessage> SendAsync(string key, params object?[] notifications) => RequestAsync(HttpMethod.Post, "/v1/notifications", key, new { notifications });

        public async Task<JsonElement> ViewAsync(string key) => await JsonAsync(await RequestAsync(HttpMethod.Get, "/v1/servers/me", key));

        public async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string path, string? key, object? body = null)
        {
            using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
            request.Headers.Authorization = string.IsNullOrEmpty(key) ? null : new AuthenticationHeaderValue("Bearer", key);
            return await Http.SendAsync(request, Ct);
        }

        public (int Code, string Output) Command(params string[] args)
        {
            using var output = new StringWriter();
            var code = GatewayCommands.Run(args, Store, output);
            return (code, output.ToString().Trim());
        }

        public async Task<byte[]> ReadDatabaseAsync()
        {
            using var all = new MemoryStream();
            foreach (var file in Directory.GetFiles(Path.Combine(_folder, "data")))
            {
                await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                await stream.CopyToAsync(all, Ct);
            }

            Assert.True(all.Length > 1000);
            return all.ToArray();
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await _app.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
                // Another test's connection was just opened; the system clears its temporary folder.
            }
        }
    }

    private sealed class PushServices : HttpMessageHandler
    {
        public ConcurrentQueue<(string Url, string Body)> Requests { get; } = new();

        public HttpStatusCode Fcm { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode Apns { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Requests.Enqueue((url, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return url.StartsWith("https://oauth.test/", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"access-1","expires_in":3600}""", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(url.StartsWith("https://fcm.test/", StringComparison.Ordinal) ? Fcm : Apns) { Content = new StringContent("{}") };
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2027, 1, 4, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class Lines(ConcurrentQueue<string> log) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            log.Enqueue(formatter(state, exception) + exception);

        public void Dispose()
        {
        }
    }
}
