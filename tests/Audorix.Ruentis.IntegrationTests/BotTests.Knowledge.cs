using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Approved knowledge: chosen by administrators, kept up to date, and gone once it is withdrawn (Phase 98, ADR-089).</summary>
public sealed partial class BotTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_assistant_reads_approved_knowledge_until_it_is_withdrawn(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var website = new Website { ["/returns"] = "<title>Returns</title><main><p>Within 30 days.</p></main>" };
        await using var api = await StartAsync(db, null, website.Use);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var (knowledge, bots) = ($"/api/v1/organizations/{org}/knowledge", $"/api/v1/organizations/{org}/bots");

        var question = await JsonAsync(await ana.PostAsync($"{knowledge}/questions", new { question = "When are you open?", answer = "From 9 to 5." }));
        var page = await JsonAsync(await ana.PostAsync($"{knowledge}/pages", new { address = "https://help.example.org/returns#top" }));
        Assert.Equal(("page", "Returns", "https://help.example.org/returns", true, "Ana"), (page.GetProperty("kind").GetString(), page.GetProperty("title").GetString(),
            page.GetProperty("address").GetString(), page.GetProperty("inUse").GetBoolean(), page.GetProperty("approvedBy").GetString()));
        var file = await JsonAsync(await ana.UploadAsync($"{knowledge}/documents", "Warranty.md", "Two years."u8.ToArray()));
        Assert.Equal(("document", "Warranty", "Warranty.md"), (file.GetProperty("kind").GetString(), file.GetProperty("title").GetString(), file.GetProperty("fileName").GetString()));

        // Only administrators choose, and wrong things are refused with a reason.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(knowledge)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync($"{knowledge}/questions", new { question = "a", answer = "b" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await carl.GetAsync(knowledge)).StatusCode);
        Assert.Equal("knowledge_page_exists", await ErrorCodeAsync(await ana.PostAsync($"{knowledge}/pages", new { address = "https://help.example.org/returns" })));
        Assert.Equal("knowledge_text_required", await ErrorCodeAsync(await ana.PostAsync($"{knowledge}/questions", new { question = "a", answer = " " })));
        foreach (var (address, code) in new[]
        {
            ("http://help.example.org/returns", "knowledge_address_invalid"), ("https://me:secret@help.example.org/", "knowledge_address_invalid"), ("returns", "knowledge_address_invalid"),
            ("https://help.example.org/nothing", "knowledge_page_gone"),
        })
        {
            Assert.Equal(code, await FieldAsync(await ana.PostAsync($"{knowledge}/pages", new { address }), "address"));
        }

        Assert.Equal("knowledge_file_type", await FieldAsync(await ana.UploadAsync($"{knowledge}/documents", "a.pdf", "%PDF"u8.ToArray()), "file"));
        Assert.Equal("knowledge_file_too_large", await ErrorCodeAsync(await ana.UploadAsync($"{knowledge}/documents", "a.txt", new byte[(5 * 1024 * 1024) + 1])));

        // Every assistant needs the permission of its own.
        var (botId, key) = await CreateAsync(ana, bots, new { name = "Ada", ai = new { support = true } });
        using var bot = Client(api, key);
        Assert.Equal((HttpStatusCode.Forbidden, "bot_without_knowledge"), await GetRefusedAsync(bot, "/knowledge"));
        AssertStatus(HttpStatusCode.OK, await AllowAsync(true));
        Assert.True((await ReadAsync(bot, "")).GetProperty("knowledge").GetBoolean());
        Assert.Equal(["Returns", "Warranty", "When are you open?"], await TitlesAsync(bot));
        var read = await ReadAsync(bot, $"/knowledge/{Id(page)}");
        Assert.Equal(("Within 30 days.", "https://help.example.org/returns"), (read.GetProperty("text").GetString(), read.GetProperty("link").GetString()));
        Assert.Equal("From 9 to 5.", (await ReadAsync(bot, $"/knowledge/{Id(question)}")).GetProperty("text").GetString());

        // A change reaches the next answer.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{knowledge}/{Id(question)}", new { title = "When are you open?", answer = "From 8 to 5." }));
        AssertStatus(HttpStatusCode.OK, await ana.UploadAsync($"{knowledge}/{Id(file)}/file", "Warranty 2.txt", "Three years."u8.ToArray()));
        Assert.Equal("From 8 to 5.", (await ReadAsync(bot, $"/knowledge/{Id(question)}")).GetProperty("text").GetString());
        Assert.Equal("Three years.", (await ReadAsync(bot, $"/knowledge/{Id(file)}")).GetProperty("text").GetString());
        Assert.Equal("knowledge_not_a_document", await ErrorCodeAsync(await ana.UploadAsync($"{knowledge}/{Id(question)}/file", "a.txt", "x"u8.ToArray())));

        // An assistant of another organization finds none of it, not even by its id.
        var other = await CreateOrganizationAsync(carl);
        var (_, foreignKey) = await CreateAsync(carl, $"/api/v1/organizations/{other}/bots", new { name = "Other", ai = new { knowledge = true } });
        using var foreign = Client(api, foreignKey);
        Assert.Empty(await TitlesAsync(foreign));
        Assert.Equal((HttpStatusCode.NotFound, "knowledge_not_found"), await GetRefusedAsync(foreign, $"/knowledge/{Id(question)}"));
        Assert.Equal(HttpStatusCode.NotFound, (await carl.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{other}/knowledge/{Id(question)}")).StatusCode);

        // Withdrawn: gone at once, also from the database.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{knowledge}/{Id(question)}"));
        Assert.Equal(["Returns", "Warranty"], await TitlesAsync(bot));
        Assert.Equal((HttpStatusCode.NotFound, "knowledge_not_found"), await GetRefusedAsync(bot, $"/knowledge/{Id(question)}"));
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        Assert.Equal(2, await data.KnowledgeSources.CountAsync(Ct));
        var entries = await data.AuditEntries.AsNoTracking().Where(e => e.Action.StartsWith("organization.knowledge_")).Select(e => e.Action).ToListAsync(Ct);
        Assert.Equal((3, 2, 1), (entries.Count(a => a.EndsWith("_added", StringComparison.Ordinal)), entries.Count(a => a.EndsWith("_changed", StringComparison.Ordinal)),
            entries.Count(a => a.EndsWith("_withdrawn", StringComparison.Ordinal))));

        AssertStatus(HttpStatusCode.OK, await AllowAsync(false));
        Assert.Equal((HttpStatusCode.Forbidden, "bot_without_knowledge"), await GetRefusedAsync(bot, $"/knowledge/{Id(page)}"));

        Task<HttpResponseMessage> AllowAsync(bool allowed) =>
            ana.SendAsync(HttpMethod.Put, $"{bots}/{botId}", new { managersMayAdd = false, directChats = false, paused = false, ai = new { support = true, knowledge = allowed } });
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Approved_pages_are_read_again_and_dropped_when_they_are_gone(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new AdjustableTime();
        var website = new Website { ["/a"] = "<p>First</p>", ["/b"] = "<p>Other</p>" };
        await using var api = await StartAsync(db, new() { ["Identity:SessionLifetime"] = "90.00:00:00" }, services =>
        {
            website.Use(services);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var org = await CreateOrganizationAsync(ana);
        var knowledge = $"/api/v1/organizations/{org}/knowledge";
        var (a, b) = (await JsonAsync(await ana.PostAsync($"{knowledge}/pages", new { address = "https://help.example.org/a", title = "A" })), await JsonAsync(await ana.PostAsync($"{knowledge}/pages", new { address = "https://help.example.org/b", title = "B" })));

        // Not before a day has passed.
        website["/a"] = "<p>Second</p>";
        Assert.Equal(0, await CheckAsync());
        clock.Offset += TimeSpan.FromDays(1);
        Assert.Equal(2, await CheckAsync());
        Assert.Equal(("Second", "Other"), (await TextAsync(a), await TextAsync(b)));
        Assert.Equal(0, await CheckAsync());
        var (first, second) = (await FindAsync(a), await FindAsync(b));
        Assert.True(first.GetProperty("changedAtUtc").GetDateTimeOffset() > first.GetProperty("approvedAtUtc").GetDateTimeOffset());
        Assert.Equal(second.GetProperty("approvedAtUtc").GetDateTimeOffset(), second.GetProperty("changedAtUtc").GetDateTimeOffset());

        // A page that is gone is out of use at once. When the website is down, its text stays for a week.
        website.Remove("/a");
        website["/b"] = null!;
        clock.Offset += TimeSpan.FromDays(1);
        Assert.Equal(2, await CheckAsync());
        (first, second) = (await FindAsync(a), await FindAsync(b));
        Assert.Equal((false, "knowledge_page_gone", true, "knowledge_page_unreachable"), (first.GetProperty("inUse").GetBoolean(), first.GetProperty("problem").GetString(),
            second.GetProperty("inUse").GetBoolean(), second.GetProperty("problem").GetString()));
        Assert.Equal((string.Empty, "Other"), (await TextAsync(a), await TextAsync(b)));
        clock.Offset += TimeSpan.FromDays(7);
        Assert.Equal(2, await CheckAsync());
        Assert.False((await FindAsync(b)).GetProperty("inUse").GetBoolean());

        // Back again: an administrator need not wait.
        website["/b"] = "<p>Back</p>";
        var back = await JsonAsync(await ana.PostAsync($"{knowledge}/{Id(b)}/check"));
        Assert.Equal((true, JsonValueKind.Null), (back.GetProperty("inUse").GetBoolean(), back.GetProperty("problem").ValueKind));
        Assert.Equal("Back", await TextAsync(b));

        // Withdrawn while it is being read: it does not come back.
        clock.Offset += TimeSpan.FromDays(1);
        website.Remove("/a");
        website.WhileReading = async () => AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{knowledge}/{Id(b)}"));
        await CheckAsync();
        Assert.Equal("A", Assert.Single((await JsonAsync(await ana.GetAsync(knowledge))).EnumerateArray()).GetProperty("title").GetString());

        async Task<int> CheckAsync()
        {
            for (var count = 0; ; count++)
            {
                await using var scope = api.Services.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<KnowledgeService>().CheckNextAsync(Ct))
                {
                    return count;
                }
            }
        }

        async Task<JsonElement> FindAsync(JsonElement source) => (await JsonAsync(await ana.GetAsync(knowledge))).EnumerateArray().Single(s => Id(s) == Id(source));
        async Task<string?> TextAsync(JsonElement source) => (await JsonAsync(await ana.GetAsync($"{knowledge}/{Id(source)}"))).GetProperty("text").GetString();
    }

    private static Guid Id(JsonElement source) => source.GetProperty("id").GetGuid();

    private static async Task<List<string?>> TitlesAsync(HttpClient bot) =>
        (await ReadAsync(bot, "/knowledge")).GetProperty("items").EnumerateArray().Select(s => s.GetProperty("title").GetString()).ToList();

    private static async Task<(HttpStatusCode Status, string? Code)> GetRefusedAsync(HttpClient bot, string path)
    {
        using var response = await bot.GetAsync(Bot(path), Ct);
        return (response.StatusCode, await ErrorCodeAsync(response));
    }

    private static async Task<string?> FieldAsync(HttpResponseMessage response, string field) => (await JsonAsync(response)).GetProperty("errors").GetProperty(field)[0].GetString();

    /// <summary>The pages of help.example.org. Null: the website is down.</summary>
    private sealed class Website : Dictionary<string, string>
    {
        /// <summary>Happens once while the page /b is read.</summary>
        public Func<Task>? WhileReading { get; set; }

        public void Use(IServiceCollection services) => services.AddHttpClient("knowledge").ConfigurePrimaryHttpMessageHandler(() => new Handler(this));

        private sealed class Handler(Website pages) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.RequestUri!.AbsolutePath == "/b" && pages.WhileReading is { } act)
                {
                    pages.WhileReading = null;
                    await act();
                }

                return !pages.TryGetValue(request.RequestUri.AbsolutePath, out var html) ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : html is null ? throw new HttpRequestException("down")
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, new MediaTypeHeaderValue("text/html")) };
            }
        }
    }
}
