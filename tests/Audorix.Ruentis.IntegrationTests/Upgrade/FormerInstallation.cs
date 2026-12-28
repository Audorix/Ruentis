using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests.Upgrade;

/// <summary>
/// Sets up an installation with everything that depends on a stored name or secret and packs it (Phase 154). It is compiled
/// into the tests of an <em>older</em> version and run there: scripts/write-former-installation.ps1. The result is in
/// Upgrade/Installations, and <see cref="UpgradeTests"/> checks it with today's code. All data in it is made up.
/// </summary>
public sealed class FormerInstallation
{
    public const string WriteTo = "RUENTIS_WRITE_INSTALLATION";
    public const string Shop = "https://shop.example.org";
    public const string Support = "support@shop.example.org";
    public const string InboundSecret = "an-inbound-secret-for-tests-with-enough-length";
    public const string Company = "acme.example";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Dictionary<string, string?> Settings(string storage) => new()
    {
        ["Storage:Local:Path"] = storage,
        ["SupportEmail:Enabled"] = "true",
        ["SupportEmail:InboundSecret"] = InboundSecret,
        ["SupportEmail:PollInterval"] = "00:00:01",
        ["Exports:PollInterval"] = "00:00:00.100",
        ["Imports:PollInterval"] = "00:00:00.100",
    };

    [Fact]
    public async Task Write()
    {
        var target = Environment.GetEnvironmentVariable(WriteTo);
        Assert.SkipWhen(string.IsNullOrEmpty(target), $"Writes an installation with an older version. Needs {WriteTo}.");
        var values = new Dictionary<string, string> { ["writtenAt"] = DateTimeOffset.UtcNow.ToString("O") };
        await using var db = new SqliteTestDatabase();
        var storage = Path.Combine(Path.GetDirectoryName(db.FilePath)!, "storage");
        Directory.CreateDirectory(storage);
        var dns = new TxtRecords();
        void Services(IServiceCollection services)
        {
            services.RemoveAll<IDomainTxtRecordLookup>();
            services.AddSingleton<IDomainTxtRecordLookup>(dns);
#if !VERSION_1_2_1
            foreach (var worker in services.Where(s => s.ImplementationType?.Name is "WebhookWorker" or "TicketWorker").ToList())
            {
                services.Remove(worker); // Nothing leaves this computer.
            }

            services.AddHttpClient("zendesk").ConfigurePrimaryHttpMessageHandler(() => new Outliving(_zendesk));
            services.AddHttpClient("ai-organization").ConfigurePrimaryHttpMessageHandler(() => new Outliving(_ai));
            _microsoft.Use(services);
            _drives.Use(services);
#endif
        }

#if VERSION_1_2_1
        await using (var api = await StartAsync(db, Settings(storage), Services))
#else
        await using (var api = await AppSignInTests.StartAsync(db, _idp, Services, Settings(storage)))
#endif
        {
            await FillAsync(api, dns, values);
        }

        Pack(target!, db.FilePath, storage, values);
    }

    private static async Task FillAsync(RuentisApiFactory api, TxtRecords dns, Dictionary<string, string> values)
    {
        // People, an organization, a group with a file.
        var (first, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        first.Dispose();
        using var ana = await KeepSignedInAsync(api, "ana@example.org", "ana", values);
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var organization = $"/api/v1/organizations/{org}";
        var group = await IdAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Plans", userIds = new[] { benId }, organizationId = org }));
        var file = await IdAsync(await ben.UploadAsync($"/api/v1/conversations/{group}/attachments", "plan.pdf", TestFiles.Pdf(), "application/pdf"));
        await IdAsync(await ben.PostAsync($"/api/v1/conversations/{group}/messages", new { clientMessageId = "b1", body = "Here is the plan", attachmentIds = new[] { file } }));
        (values["ana"], values["org"], values["group"], values["file"]) = ($"{anaId}", $"{org}", $"{group}", $"{file}");
        values["pushKey"] = await TextAsync(await ana.GetAsync("/api/v1/notifications/push"));

        // A proven domain and single sign-on.
        var claimed = await JsonAsync(await ana.PostAsync($"{organization}/domains", new { domain = Company }));
        (dns.Name, dns.Value) = (claimed.GetProperty("txtRecordName").GetString()!, claimed.GetProperty("txtRecordValue").GetString()!);
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{organization}/domains/{claimed.GetProperty("id").GetGuid()}/verify"));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{organization}/domains/automatic-enrollment", new { enabled = true }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{organization}/sso", new { issuer = "https://idp.test", clientId = "acme-client", clientSecret = "sso-secret" }));
        // A second domain is claimed but not proven yet: its record must still be accepted after the upgrade.
        var open = await JsonAsync(await ana.PostAsync($"{organization}/domains", new { domain = "later.example" }));
        (values["openDomain"], values["openName"], values["openValue"]) = ($"{open.GetProperty("id").GetGuid()}", open.GetProperty("txtRecordName").GetString()!, open.GetProperty("txtRecordValue").GetString()!);

        // A website chat with a signed-in customer.
        var created = await JsonAsync(await ana.PostAsync($"{organization}/widgets", new { name = "Shop" }));
        var widget = created.GetProperty("widget").GetProperty("id").GetGuid();
        (values["widget"], values["widgetSecret"]) = ($"{widget}", created.GetProperty("signingSecret").GetString()!);
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{organization}/widgets/{widget}",
            new { allowedOrigins = new[] { Shop }, responderIds = new[] { anaId }, enabled = true, inboundEmail = Support }));
        var token = IdentityTokens.Sign(values["widgetSecret"], widget, "customer-1", "Dora", null, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        values["visitor"] = await VisitAsync(api, widget, token, "Where is my order?");
        var chat = Assert.Single((await JsonAsync(await ana.GetAsync($"{organization}/support"))).EnumerateArray()).GetProperty("conversationId").GetGuid();
        values["chat"] = $"{chat}";

        // A case by email, and the team's reply to it.
        var mailed = await ReceiveAsync(api, Mail("Order 42", "<m1@example.org>", "It never arrived."));
        var caseId = mailed.GetProperty("conversationId").GetGuid();
        await IdAsync(await ana.PostAsync($"/api/v1/conversations/{caseId}/messages", new { clientMessageId = "r1", body = "It ships today." }));
        await UntilAsync(() => Task.FromResult(api.Emails.Sent.Any(m => m.Thread is not null)));
        (values["emailCase"], values["emailReply"]) = ($"{caseId}", api.Emails.Sent.Single(m => m.Thread is not null).Thread!.MessageId);
#if !VERSION_1_2_1
        await ConnectAsync(api, ana, organization, group, chat, caseId, values);
#endif
    }

#if !VERSION_1_2_1
    private static readonly AppSignInTests.FakeProvider _idp = new();
    private static readonly TicketTests.FakeZendesk _zendesk = new();
    private static readonly AiTests.FakeAi _ai = new();
    private static readonly DriveTests.FakeMicrosoft _microsoft = new();
    private static readonly FileStoreTests.FakeDrives _drives = new();

    /// <summary>What exists since the versions after 1.2.1: outside services, exports and imports.</summary>
    private static async Task ConnectAsync(RuentisApiFactory api, ApiSession ana, string organization, Guid group, Guid chat, Guid mailed, Dictionary<string, string> values)
    {
        var hook = await JsonAsync(await ana.PostAsync($"{organization}/webhooks", new { name = "CRM", url = "https://receiver.example/hook", events = new[] { "case.created" } }));
        (values["webhook"], values["webhookSecret"]) = ($"{hook.GetProperty("id").GetGuid()}", hook.GetProperty("secret").GetString()!);
        values["serviceKey"] = (await JsonAsync(await ana.PostAsync($"{organization}/service-accounts", new { name = "CRM", readMessages = true, expiresInDays = 90 }))).GetProperty("key").GetString()!;

        // One ticket is linked. For the other the answer got lost: only its reference can find it again.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{organization}/ticket-system", new { account = "acme", clientId = "knock-twice", clientSecret = "zendesk-client-secret", fields = Array.Empty<string>() }));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/support/conversations/{chat}/ticket", new { subject = "Order", summary = "Please check." }));
        _zendesk.LoseAnswers = true;
        await ana.PostAsync($"/api/v1/support/conversations/{mailed}/ticket", new { subject = "Lost", summary = "Please check." });
        values["tickets"] = JsonSerializer.Serialize(_zendesk.Tickets.ToDictionary(t => t.Key, t => t.Value.ExternalId));

        // A person's company drive, the organization's own file storage, its AI key.
        var drive = $"{organization}/drives/microsoft";
        AssertStatus(HttpStatusCode.OK, await DriveTests.SetupAsync(ana, drive));
        await DriveTests.ConnectAsync(ana, drive, _microsoft);
        AssertStatus(HttpStatusCode.OK, await FileStoreTests.SharePointAsync(ana, $"{organization}/file-stores"));
        var stored = await IdAsync(await ana.UploadAsync($"/api/v1/conversations/{group}/attachments", "salaries.pdf", TestFiles.Pdf(), "application/pdf"));
        await IdAsync(await ana.PostAsync($"/api/v1/conversations/{group}/messages", new { clientMessageId = "a1", body = "", attachmentIds = new[] { stored } }));
        (values["storedFile"], values["storedName"], values["storedFolder"]) = ($"{stored}", _drives.Files.Single().Key, _drives.Folders["F1"]);
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{organization}/ai/translation", AiTests.Own()));

        // A finished export, and a finished import.
        var exports = $"/api/v1/conversations/{group}/exports";
        var export = await IdAsync(await ana.PostAsync(exports, new { includeFiles = false }));
        await UntilAsync(async () => Status(await JsonAsync(await ana.GetAsync(exports)), export) == "ready");
        values["export"] = $"{export}";
        var imports = $"{organization}/imports";
        var import = await IdAsync(await ana.UploadAsync(imports, "slack.zip", Slack("general"), "application/zip"));
        await UntilAsync(async () => (await JsonAsync(await ana.GetAsync($"{imports}/{import}"))).GetProperty("status").GetString() == "checked");
        var workspace = (await JsonAsync(await ana.GetAsync($"{organization}/workspaces")))[0].GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{imports}/{import}/start", new { workspaceId = workspace, channelIds = new[] { "C1" } }));
        await UntilAsync(async () => (await JsonAsync(await ana.GetAsync($"{imports}/{import}"))).GetProperty("status").GetString() == "completed");
        values["import"] = $"{import}";

        // Somebody who came with Apple: deleting the account later must still tell Apple.
        await AppleAsync(api, values);
    }

    private static async Task AppleAsync(RuentisApiFactory api, Dictionary<string, string> values)
    {
        using var browser = new ApiSession(api.CreateHttpsClient());
        var cookies = new CookieContainer();
        using var app = new ApiSession(Client(api, cookies));
        var back = await AppSignInTests.OidcAsync(_idp, browser, await browser.Client.GetAsync(new Uri($"/api/v1/auth/external/apple?app={AppSignInTests.Challenge}", UriKind.Relative), Ct),
            "/api/v1/auth/external/signin-apple", new() { ["sub"] = "apple-1", ["email"] = "hedy@example.org", ["email_verified"] = "true" });
        AssertStatus(HttpStatusCode.OK, await app.PostAsync("/api/v1/auth/app/session", new { code = back[(back.IndexOf("code=", StringComparison.Ordinal) + 5)..], verifier = AppSignInTests.Verifier }));
        values["hedyCookie"] = Cookie(cookies);
    }

#endif

    // ---- Shared with UpgradeTests ----

    public static HttpClient Client(RuentisApiFactory api, CookieContainer cookies)
    {
        var client = api.CreateDefaultClient(new Uri("https://localhost"), new CookieContainerHandler(cookies));
        client.Timeout = TimeSpan.FromMinutes(5);
        return client;
    }

    private static async Task<ApiSession> KeepSignedInAsync(RuentisApiFactory api, string email, string name, Dictionary<string, string> values)
    {
        var cookies = new CookieContainer();
        var session = new ApiSession(Client(api, cookies));
        AssertStatus(HttpStatusCode.OK, await session.LoginAsync(email, Password, rememberMe: true));
        values[name + "Cookie"] = Cookie(cookies);
        return session;
    }

    private static string Cookie(CookieContainer cookies) =>
        cookies.GetAllCookies().Single(c => c.Name.EndsWith("chatx.auth", StringComparison.Ordinal)) is var c ? $"{c.Name}={c.Value}" : string.Empty;

    /// <summary>A visitor of the shop writes; returns their session token.</summary>
    public static async Task<string> VisitAsync(RuentisApiFactory api, Guid widget, string? identity, string text)
    {
        using var client = api.CreateHttpsClient();
        var started = await client.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { identityToken = identity, parentOrigin = Shop }, Ct);
        AssertStatus(HttpStatusCode.OK, started, await TextAsync(started));
        var token = (await JsonAsync(started)).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var sent = await client.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = Guid.NewGuid().ToString("N"), body = text }, Ct);
        AssertStatus(HttpStatusCode.Created, sent, await TextAsync(sent));
        return token;
    }

    public static async Task<JsonElement> ReceiveAsync(RuentisApiFactory api, string mail)
    {
        using var client = api.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/support/email/inbound") { Content = new StringContent(mail, Encoding.UTF8, "message/rfc822") };
        request.Headers.Add("X-ChatX-Inbound-Secret", InboundSecret); // As the providers were set up then.
        var response = await client.SendAsync(request, Ct);
        AssertStatus(HttpStatusCode.OK, response, await TextAsync(response));
        return await JsonAsync(response);
    }

    public static string Mail(string subject, string id, string body, string extra = "") =>
        $"From: Fay <fay@example.org>\r\nTo: {Support}\r\nSubject: {subject}\r\nMessage-ID: {id}\r\nDate: Mon, 30 Nov 2026 10:00:00 +0000\r\n{extra}MIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n{body}\r\n";

    /// <summary>A Slack export with one channel and two messages.</summary>
    public static byte[] Slack(string channel, string id = "C1")
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in new[]
            {
                ("users.json", """[{"id":"U1","profile":{"display_name":"ana.s","email":"ana@example.org"}}]"""),
                ("channels.json", $$"""[{"id":"{{id}}","name":"{{channel}}","created":1599999000,"members":["U1"]}]"""),
                (channel + "/2020-09-13.json", """[{"type":"message","user":"U1","text":"From Slack","ts":"1600000001.000100"},{"type":"message","user":"U1","text":"More","ts":"1600000002.000100"}]"""),
            })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    public static string Status(JsonElement list, Guid id) =>
        list.GetProperty("items").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id).GetProperty("status").GetString()!;

    internal static async Task UntilAsync(Func<Task<bool>> done)
    {
        for (var i = 0; i < 300; i++)
        {
            if (await done())
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        Assert.Fail("It did not get there in time.");
    }

    public static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        var text = await TextAsync(response);
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    public static Task<string> TextAsync(HttpResponseMessage response) => response.Content.ReadAsStringAsync(Ct);

    private static void Pack(string target, string database, string storage, Dictionary<string, string> values)
    {
        // One file without a write-ahead log, and without a trace of deleted rows.
        SqliteConnection.ClearAllPools();
        var copy = database + ".packed";
        using (var connection = new SqliteConnection($"Data Source={database};Pooling=False"))
        {
            connection.Open();
            using var vacuum = connection.CreateCommand();
            vacuum.CommandText = $"VACUUM INTO '{copy.Replace("'", "''", StringComparison.Ordinal)}'";
            vacuum.ExecuteNonQuery();
        }

        File.Delete(target);
        using var zip = ZipFile.Open(target, ZipArchiveMode.Create);
        zip.CreateEntryFromFile(copy, "chatx.db", CompressionLevel.SmallestSize);
        foreach (var file in Directory.EnumerateFiles(storage, "*", SearchOption.AllDirectories))
        {
            zip.CreateEntryFromFile(file, "storage/" + Path.GetRelativePath(storage, file).Replace('\\', '/'));
        }

        using var writer = new StreamWriter(zip.CreateEntry("values.json").Open());
        writer.Write(JsonSerializer.Serialize(values));
    }

    /// <summary>Knows one TXT record, and only under its exact name.</summary>
    public sealed class TxtRecords : IDomainTxtRecordLookup
    {
        public string Name { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;

        public Task<IReadOnlyList<string>> LookupAsync(string domain, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(domain == Name ? [Value] : []);
    }

    /// <summary>The client factory disposes its handlers; the simulated service outlives them.</summary>
    public sealed class Outliving(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _inner = new(inner, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _inner.SendAsync(request, cancellationToken);
    }
}
