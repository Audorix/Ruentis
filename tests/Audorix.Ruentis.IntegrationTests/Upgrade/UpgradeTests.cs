using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.Tickets;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;
using static Audorix.Ruentis.IntegrationTests.Upgrade.FormerInstallation;

namespace Audorix.Ruentis.IntegrationTests.Upgrade;

/// <summary>
/// Upgrades installations that older versions really wrote (Phase 154): sign-ins, stored secrets, proven domains, website
/// chats and every connection must go on working. See <see cref="FormerInstallation"/> for how they were made.
/// </summary>
public sealed class UpgradeTests
{
    public static TheoryData<string> Everyone => ["1.2.1", "before-the-renaming"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task People_stay_signed_in_and_find_their_chats(string from)
    {
        await using var old = await Installation.UpgradeAsync(from);
        await using var api = await old.StartAsync();
        using var ana = old.SignedIn(api, "ana");

        // The packed databases have lost their write-ahead log, as after a restore with VACUUM INTO.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var mode = await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().Database.SqlQueryRaw<string>("SELECT journal_mode AS Value FROM pragma_journal_mode").SingleAsync(Ct);
            Assert.Equal("wal", mode);
        }

        Assert.Equal(old["ana"], (await JsonAsync(await ana.GetAsync("/api/v1/users/me"))).GetProperty("id").GetString());
        var history = await TextAsync(await ana.GetAsync($"/api/v1/conversations/{old["group"]}/history"));
        Assert.Contains("Here is the plan", history, StringComparison.Ordinal);
        var file = await ana.GetAsync($"/api/v1/attachments/{old["file"]}/content");
        AssertStatus(HttpStatusCode.OK, file);
        Assert.Equal(TestFiles.Pdf(), await file.Content.ReadAsByteArrayAsync(Ct));

        // Browsers that get push messages know the server by this key, and it is needed to send them.
        Assert.Equal(old["pushKey"], await TextAsync(await ana.GetAsync("/api/v1/notifications/push")));

        // The password still fits, too.
        using var ben = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.OK, await ben.LoginAsync("ben@example.org", Password));
        await IdAsync(await ben.PostAsync($"/api/v1/conversations/{old["group"]}/messages", new { clientMessageId = "after", body = "After the upgrade" }));
    }

    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task Proven_domains_and_single_sign_on_still_work(string from)
    {
        await using var old = await Installation.UpgradeAsync(from);
        var dns = new TxtRecords { Name = old["openName"], Value = old["openValue"] };
        using var idp = new AppSignInTests.FakeProvider();
        // Today's clock: browsers throw away cookies that seem to have run out.
        await using var api = await old.StartAsync(idp, services =>
        {
            services.RemoveAll<IDomainTxtRecordLookup>();
            services.AddSingleton<IDomainTxtRecordLookup>(dns);
        }, today: true);
        using var ana = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.OK, await ana.LoginAsync("ana@example.org", Password));
        var domains = (await JsonAsync(await ana.GetAsync($"{old.Organization}/domains"))).EnumerateArray().ToDictionary(d => d.GetProperty("domain").GetString()!, d => d.GetProperty("verified").GetBoolean());
        Assert.Equal((true, false), (domains[Company], domains["later.example"]));

        // The record somebody was asked to publish before the upgrade is accepted after it.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{old.Organization}/domains/{old["openDomain"]}/verify"));

        // A new colleague signs in with the company's account: the stored client secret is sent to the provider.
        using var browser = new ApiSession(api.CreateHttpsClient());
        using var app = new ApiSession(api.CreateHttpsClient());
        var back = await AppSignInTests.OidcAsync(idp, browser, await browser.GetAsync($"/api/v1/auth/organization-sso/{old["org"]}?app={AppSignInTests.Challenge}"),
            $"/api/v1/auth/organization-sso/callback/{old["org"]}",
            new() { ["sub"] = "joan", ["email"] = "joan@" + Company, ["email_verified"] = "true", ["name"] = "Joan" });
        Assert.Contains("code=", back, StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.OK, await app.PostAsync("/api/v1/auth/app/session", new { code = back[(back.IndexOf("code=", StringComparison.Ordinal) + 5)..], verifier = AppSignInTests.Verifier }));
        Assert.Equal("sso-secret", idp.Forms.Single(f => f.Path == "/token").Values["client_secret"]);
        AssertStatus(HttpStatusCode.OK, await app.GetAsync(old.Organization)); // Joined automatically, through the domain.
    }

    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task Website_chats_and_email_threads_go_on(string from)
    {
        await using var old = await Installation.UpgradeAsync(from);
        await using var api = await old.StartAsync();
        var widget = Guid.Parse(old["widget"]);
        using var ana = old.SignedIn(api, "ana");

        // An open chat window goes on, without starting again.
        using var open = api.CreateHttpsClient();
        open.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", old["visitor"]);
        AssertStatus(HttpStatusCode.Created, await open.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "still", body = "Still here" }, Ct));
        Assert.Contains("Where is my order?", await open.GetStringAsync("/api/v1/widget/visitor/conversation", Ct), StringComparison.Ordinal);

        // The customer's website signs with the secret it has had all along, and lands in the same conversation.
        var token = IdentityTokens.Sign(old["widgetSecret"], widget, "customer-1", "Dora", null, old.Now, TimeSpan.FromMinutes(5));
        await VisitAsync(api, widget, token, "Back again");
        var chat = await TextAsync(await ana.GetAsync($"/api/v1/support/conversations/{old["chat"]}/history"));
        Assert.All(["Where is my order?", "Still here", "Back again"], text => Assert.Contains(text, chat, StringComparison.Ordinal));
        using var anonymous = api.CreateHttpsClient();
        var policy = await anonymous.GetAsync(new Uri($"/api/v1/widget/{widget}/frame-policy", UriKind.Relative), Ct);
        Assert.Equal($"'self' {Shop}", policy.Headers.GetValues("X-ChatX-Frame-Ancestors").Single());

        // An answer to an email that was sent before the upgrade finds its case by the message id alone.
        var answered = await ReceiveAsync(api, Mail("Thanks", "<m2@example.org>", "Thank you!", $"In-Reply-To: {old["emailReply"]}\r\n"));
        Assert.Equal(("appended", old["emailCase"]), (answered.GetProperty("outcome").GetString(), answered.GetProperty("conversationId").GetString()));
    }

    [Fact]
    public async Task Webhooks_service_accounts_and_tickets_go_on()
    {
        await using var old = await Installation.UpgradeAsync("before-the-renaming");
        var sender = new Sender();
        using var zendesk = new TicketTests.FakeZendesk { Clock = old.Clock };
        foreach (var (number, reference) in JsonSerializer.Deserialize<Dictionary<long, string>>(old["tickets"])!)
        {
            zendesk.Tickets[number] = ("solved", reference);
        }

        await using var api = await old.StartAsync(services: services =>
        {
            foreach (var worker in services.Where(s => s.ImplementationType?.Name is "WebhookWorker" or "TicketWorker").ToList())
            {
                services.Remove(worker); // The test decides when.
            }

            services.RemoveAll<IWebhookSender>();
            services.AddSingleton<IWebhookSender>(sender);
            services.AddHttpClient("zendesk").ConfigurePrimaryHttpMessageHandler(() => new Outliving(zendesk));
        });

        // Signed with the secret the receiver has. This includes what was still waiting when the upgrade came.
        await VisitAsync(api, Guid.Parse(old["widget"]), null, "A new case");
        await using var scope = api.Services.CreateAsyncScope();
        var webhooks = scope.ServiceProvider.GetRequiredService<WebhookDispatcher>();
        while (await webhooks.DistributeAsync(Ct) > 0 || await webhooks.SendAsync(Ct))
        {
        }

        Assert.NotEmpty(sender.Sent);
        Assert.All(sender.Sent, s => Assert.Equal(("https://receiver.example/hook", old["webhookSecret"]), (s.Address.AbsoluteUri, Assert.Single(s.Secrets))));

        using var crm = api.CreateHttpsClient();
        crm.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", old["serviceKey"]);
        Assert.Contains(old["chat"], await crm.GetStringAsync("/api/v1/integration/cases", Ct), StringComparison.Ordinal);

        // The ticket whose answer got lost is found by its reference, not created a second time.
        var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
        while (await tickets.RetryDueAsync(Ct))
        {
        }

        while (await tickets.RefreshAsync(Ct))
        {
        }

        Assert.Empty(zendesk.Bodies);
        using var ana = old.SignedIn(api, "ana");
        var linked = new List<(string?, string?)>();
        foreach (var conversation in new[] { old["chat"], old["emailCase"] })
        {
            var ticket = (await JsonAsync(await ana.GetAsync($"/api/v1/support/conversations/{conversation}/ticket"))).GetProperty("ticket");
            linked.Add((ticket.GetProperty("number").GetString(), ticket.GetProperty("status").GetString()));
        }

        Assert.Equal([("1", "solved"), ("2", "solved")], linked);
    }

    [Fact]
    public async Task Company_drives_file_storage_and_AI_keys_go_on()
    {
        await using var old = await Installation.UpgradeAsync("before-the-renaming");
        var microsoft = new DriveTests.FakeMicrosoft();
        var drives = new FileStoreTests.FakeDrives();
        drives.Folders["F1"] = old["storedFolder"];
        drives.Files[old["storedName"]] = TestFiles.Pdf();
        using var ai = new AiTests.FakeAi();
        await using var api = await old.StartAsync(services: services =>
        {
            microsoft.Use(services);
            drives.Use(services);
            services.AddHttpClient("ai-organization").ConfigurePrimaryHttpMessageHandler(() => new Outliving(ai));
        });
        using var ana = old.SignedIn(api, "ana");

        // Ana's drive is still linked: no new sign-in at Microsoft.
        var items = await ana.GetAsync($"{old.Organization}/drives/microsoft/items");
        AssertStatus(HttpStatusCode.OK, items, await TextAsync(items));
        Assert.Contains("Budget.xlsx", await TextAsync(items), StringComparison.Ordinal);

        // Files in the organization's own library open, and new ones go to the same folder.
        var file = await ana.GetAsync($"/api/v1/attachments/{old["storedFile"]}/content");
        AssertStatus(HttpStatusCode.OK, file, await TextAsync(file));
        Assert.Equal(TestFiles.Pdf(), await file.Content.ReadAsByteArrayAsync(Ct));
        await IdAsync(await ana.UploadAsync($"/api/v1/conversations/{old["group"]}/attachments", "new.pdf", TestFiles.Pdf(), "application/pdf"));
        Assert.Equal((2, old["storedFolder"]), (drives.Files.Count, Assert.Single(drives.Folders).Value));

        // Saving again without typing the key: the stored one is used.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{old.Organization}/ai/translation", AiTests.Own(key: null)));
        Assert.Equal(("ai.example.org", "Bearer organization-ai-key", "own-model"), ai.Last);
    }

    [Fact]
    public async Task Exports_imports_and_accounts_from_Apple_go_on()
    {
        await using var old = await Installation.UpgradeAsync("before-the-renaming");
        using var idp = new AppSignInTests.FakeProvider();
        await using var api = await old.StartAsync(idp);
        using var ana = old.SignedIn(api, "ana");

        // The export made before is there, and a new one says the same format: readers of these files know it by that name.
        var exports = $"/api/v1/conversations/{old["group"]}/exports";
        var next = await IdAsync(await ana.PostAsync(exports, new { includeFiles = false }));
        await UntilAsync(async () => Status(await JsonAsync(await ana.GetAsync(exports)), next) == "ready");
        foreach (var export in new[] { old["export"], $"{next}" })
        {
            var content = await ana.GetAsync($"{exports}/{export}/content");
            AssertStatus(HttpStatusCode.OK, content);
            await using var zip = new ZipArchive(await content.Content.ReadAsStreamAsync(Ct));
            var texts = new List<string>();
            foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(".json", StringComparison.Ordinal)))
            {
                using var reader = new StreamReader(await entry.OpenAsync(Ct));
                texts.Add(await reader.ReadToEndAsync(Ct));
            }

            Assert.Contains(texts, t => t.Contains("knocktwice.conversation-export", StringComparison.Ordinal));
        }

        // What was imported stays when the finished import is removed, and is not imported twice. A new channel still is.
        var imports = $"{old.Organization}/imports";
        var workspace = (await JsonAsync(await ana.GetAsync($"{old.Organization}/workspaces")))[0].GetProperty("id").GetGuid();
        async Task<int> ImportedAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().ConversationEvents.CountAsync(e => e.ImportedFrom != null, Ct);
        }

        Assert.Equal(2, await ImportedAsync());
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{imports}/{old["import"]}"));
        foreach (var (channel, id, isNew) in new[] { ("general", "C1", false), ("random", "C2", true) })
        {
            var import = await IdAsync(await ana.UploadAsync(imports, "slack.zip", Slack(channel, id), "application/zip"));
            await UntilAsync(async () => (await JsonAsync(await ana.GetAsync($"{imports}/{import}"))).GetProperty("status").GetString() == "checked");
            var report = (await JsonAsync(await ana.GetAsync($"{imports}/{import}"))).GetProperty("report");
            Assert.Equal(isNew, report.GetProperty("channels")[0].GetProperty("state").GetString() == "new");
            if (isNew)
            {
                AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{imports}/{import}/start", new { workspaceId = workspace, channelIds = new[] { id } }));
                await UntilAsync(async () => await ImportedAsync() == 4);
            }
            else
            {
                AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{imports}/{import}"));
                Assert.Equal(2, await ImportedAsync());
            }
        }

        // Apple is told when the account ends, with the token stored before the upgrade.
        using var hedy = old.SignedIn(api, "hedy");
        AssertStatus(HttpStatusCode.NoContent, await hedy.PostAsync("/api/v1/users/me/deletion", new { confirmEmail = "hedy@example.org" }));
        Assert.StartsWith("refresh-", idp.Forms.Single(f => f.Path == "/auth/revoke").Values["token"], StringComparison.Ordinal);
    }

    private sealed class Sender : IWebhookSender
    {
        public List<(Uri Address, IReadOnlyList<string> Secrets)> Sent { get; } = [];

        public Task<WebhookResult> SendAsync(Uri address, Guid eventId, string payload, IReadOnlyList<string> secrets, CancellationToken cancellationToken)
        {
            Sent.Add((address, secrets));
            return Task.FromResult(new WebhookResult(200, null));
        }
    }

    /// <summary>An unpacked installation of an older version, upgraded by starting today's server on it.</summary>
    private sealed class Installation : IAsyncDisposable
    {
        private readonly SqliteTestDatabase _db = new();
        private Dictionary<string, string> _values = [];

        public string this[string name] => _values[name];

        public string Organization => $"/api/v1/organizations/{_values["org"]}";

        /// <summary>Three hours after the installation was written, whenever the test runs: its sessions are still valid.</summary>
        public AdjustableTime Clock { get; } = new();

        public DateTimeOffset Now => Clock.GetUtcNow();

        private string Folder => Path.GetDirectoryName(_db.FilePath)!;

        public static async Task<Installation> UpgradeAsync(string name)
        {
            var installation = new Installation();
            await using var packed = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Upgrade", "Installations", name + ".zip"));
            await using var zip = new ZipArchive(packed);
            await zip.ExtractToDirectoryAsync(installation.Folder, Ct);
            installation._values = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(Path.Combine(installation.Folder, "values.json"), Ct))!;
            var written = DateTimeOffset.Parse(installation._values["writtenAt"], System.Globalization.CultureInfo.InvariantCulture);
            installation.Clock.Offset = written.AddHours(3) - DateTimeOffset.UtcNow;
            return installation;
        }

        /// <summary>Starting migrates the database, as the upgrade does.</summary>
        public Task<RuentisApiFactory> StartAsync(AppSignInTests.FakeProvider? idp = null, Action<IServiceCollection>? services = null, bool today = false) =>
            AppSignInTests.StartAsync(_db, idp ?? new(), all =>
            {
                if (!today)
                {
                    all.RemoveAll<TimeProvider>();
                    all.AddSingleton<TimeProvider>(Clock);
                }

                services?.Invoke(all);
            }, Settings(Path.Combine(Folder, "storage")));

        /// <summary>A browser that was signed in before the upgrade.</summary>
        public ApiSession SignedIn(RuentisApiFactory api, string who)
        {
            var cookies = new CookieContainer();
            var cookie = _values[who + "Cookie"].Split('=', 2);
            cookies.Add(new Uri("https://localhost"), new Cookie(cookie[0], cookie[1]) { Secure = true, Path = "/" });
            return new ApiSession(Client(api, cookies));
        }

        public ValueTask DisposeAsync() => _db.DisposeAsync();
    }
}
