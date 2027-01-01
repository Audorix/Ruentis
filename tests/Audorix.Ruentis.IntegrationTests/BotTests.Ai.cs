using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>AI assistants: labelled, and limited to the places administrators chose (Phase 96, ADR-087).</summary>
public sealed partial class BotTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_ai_assistant_works_only_in_the_places_chosen_for_it(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var bots = $"/api/v1/organizations/{org}/bots";
        var main = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/workspaces")))[0].GetProperty("id").GetGuid();
        var second = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/workspaces", new { name = "Second" }))).GetProperty("id").GetGuid();
        var (help, news) = (await ChannelAsync(ana, org, main, "help"), await ChannelAsync(ana, org, main, "news"));
        var far = await ChannelAsync(ana, org, second, "far");
        var group = await GroupAsync(ana, org, "Project");

        // Places of another organization cannot be chosen, and nobody but administrators sees what can be.
        var foreign = await CreateOrganizationAsync(carl);
        var foreignSpace = (await JsonAsync(await carl.GetAsync($"/api/v1/organizations/{foreign}/workspaces")))[0].GetProperty("id").GetGuid();
        var foreignChannel = await ChannelAsync(carl, foreign, foreignSpace, "secret");
        Assert.Equal("workspace_not_found", await ErrorCodeAsync(await ana.PostAsync(bots, new { name = "Ada", ai = new { workspaceIds = new[] { foreignSpace } } })));
        Assert.NotEqual(HttpStatusCode.OK, (await ana.PostAsync(bots, new { name = "Ada", ai = new { channelIds = new[] { foreignChannel } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync($"{bots}/places")).StatusCode);
        var choice = await JsonAsync(await ana.GetAsync($"{bots}/places"));
        Assert.Equal((2, 3), (choice.GetProperty("workspaces").GetArrayLength(), choice.GetProperty("channels").GetArrayLength()));
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync(bots))).GetArrayLength());

        var (botId, key) = await CreateAsync(ana, bots, new { name = "Ada", ai = new { channelIds = new[] { help }, workspaceIds = new[] { second } } });
        using var bot = Client(api, key);
        Assert.Equal((true, false), ((await ReadAsync(bot, "")).GetProperty("ai").GetBoolean(), (await ReadAsync(bot, "")).GetProperty("support").GetBoolean()));
        var listed = (await JsonAsync(await ana.GetAsync(bots)))[0].GetProperty("ai");
        Assert.Equal(("Second", "help"), (listed.GetProperty("workspaces")[0].GetProperty("name").GetString(), listed.GetProperty("channels")[0].GetProperty("name").GetString()));

        // It is offered and can be added there, and nowhere else.
        foreach (var room in new[] { help, far })
        {
            Assert.Equal(1, await AvailableAsync(room));
        }

        foreach (var room in new[] { news, group })
        {
            Assert.Equal(0, await AvailableAsync(room));
            Assert.Equal("bot_not_allowed_here", await ErrorCodeAsync(await ana.PostAsync($"/api/v1/conversations/{room}/bots", new { botId })));
        }

        foreach (var room in new[] { help, far })
        {
            AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/conversations/{room}/bots", new { botId }));
            await SendAsync(ana, room, "Hello");
        }

        Assert.Equal(2, (await MessagesAsync(bot)).Count);
        await PostAsync(bot, $"/conversations/{help}/messages", new { text = "I am an AI" });
        var author = (await HistoryAsync(ana, help)).Last().GetProperty("actor");
        Assert.Equal((true, true), (author.GetProperty("bot").GetBoolean(), author.GetProperty("ai").GetBoolean()));

        // A place is taken away: it stops and leaves at once. What it wrote stays, with its label.
        AssertStatus(HttpStatusCode.OK, await ChangeAsync(new { channelIds = new[] { help }, groups = true }));
        Assert.Equal((HttpStatusCode.NotFound, "conversation_not_found"), await RefusedAsync(bot, $"/conversations/{far}/messages", new { text = "Still here?" }));
        Assert.Equal(["help"], (await ReadAsync(bot, "/conversations")).EnumerateArray().Select(c => c.GetProperty("title").GetString()));
        Assert.Equal(1, (await JsonAsync(await ana.GetAsync(bots)))[0].GetProperty("rooms").GetInt32());
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/conversations/{group}/bots", new { botId }));

        // It stays an AI assistant. Another bot can become one, and then leaves where it may not be.
        Assert.Equal("bot_stays_ai", await ErrorCodeAsync(await ChangeAsync(null)));
        var (plainId, _) = await CreateAsync(ana, bots, new { name = "Plain" });
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/conversations/{news}/bots", new { botId = plainId }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{bots}/{plainId}", new { managersMayAdd = false, directChats = false, paused = false, ai = new { } }));
        Assert.Equal([2, 0], (await JsonAsync(await ana.GetAsync(bots))).EnumerateArray().Select(b => b.GetProperty("rooms").GetInt32()));

        // Support was not chosen.
        using (var refused = await bot.GetAsync(Bot("/cases"), Ct))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "bot_without_support"), (refused.StatusCode, await ErrorCodeAsync(refused)));
        }

        // Every change is in the audit log, with the places.
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        var entries = await data.AuditEntries.AsNoTracking().Where(e => e.Action.StartsWith("organization.bot_")).Select(e => new { e.Action, e.Details }).ToListAsync(Ct);
        Assert.Contains(entries, e => e.Action == "organization.bot_created" && e.Details!.Contains(second.ToString(), StringComparison.Ordinal));
        Assert.Contains(entries, e => e.Action == "organization.bot_changed" && e.Details!.Contains(help.ToString(), StringComparison.Ordinal) && !e.Details.Contains(second.ToString(), StringComparison.Ordinal));
        Assert.Equal(4, entries.Count(e => e.Action == "organization.bot_added"));

        async Task<int> AvailableAsync(Guid room) => (await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{room}/bots/available"))).GetArrayLength();
        Task<HttpResponseMessage> ChangeAsync(object? ai) => ana.SendAsync(HttpMethod.Put, $"{bots}/{botId}", new { managersMayAdd = false, directChats = false, paused = false, ai });
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_ai_assistant_in_support_writes_notes_for_the_team_and_never_to_the_customer(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = carl;
        var org = await CreateOrganizationAsync(ana);
        var bots = $"/api/v1/organizations/{org}/bots";
        using var visitor = api.CreateHttpsClient();
        var question = await AskAsync(api, ana, anaId, org, visitor, "My order is late");

        var (botId, key) = await CreateAsync(ana, bots, new { name = "Ada", ai = new { support = true } });
        using var bot = Client(api, key);
        var found = Assert.Single((await ReadAsync(bot, "/cases?status=open")).GetProperty("items").EnumerateArray());
        Assert.Equal(question, found.GetProperty("id").GetGuid());
        var message = Assert.Single((await ReadAsync(bot, $"/cases/{question}/messages")).GetProperty("items").EnumerateArray());
        Assert.Equal(("customer", "My order is late"), (message.GetProperty("from").GetString(), message.GetProperty("text").GetString()));

        // A note, once, for the team only.
        var note = await PostAsync(bot, $"/cases/{question}/notes", new { text = "Summary: late order", clientNoteId = "n1" });
        Assert.Equal(note.GetProperty("id").GetGuid(), (await PostAsync(bot, $"/cases/{question}/notes", new { text = "Summary: late order", clientNoteId = "n1" })).GetProperty("id").GetGuid());
        var seen = Assert.Single((await JsonAsync(await ana.GetAsync($"/api/v1/support/conversations/{question}/notes"))).EnumerateArray());
        Assert.Equal(("Summary: late order", "Ada", true), (seen.GetProperty("body").GetString(), seen.GetProperty("author").GetProperty("displayName").GetString(),
            seen.GetProperty("author").GetProperty("ai").GetBoolean()));
        Assert.DoesNotContain("Summary", await (await visitor.GetAsync(new Uri("/api/v1/widget/visitor/conversation", UriKind.Relative), Ct)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.NotFound, "conversation_not_found"), await RefusedAsync(bot, $"/conversations/{question}/messages", new { text = "To the customer" }));
        Assert.Empty(await MessagesAsync(bot));

        // Not for other organizations, and not any more once it is switched off or paused.
        var (_, foreignKey) = await CreateAsync(carl, $"/api/v1/organizations/{await CreateOrganizationAsync(carl)}/bots", new { name = "Other", ai = new { support = true } });
        using var foreign = Client(api, foreignKey);
        Assert.Equal(0, (await ReadAsync(foreign, "/cases")).GetProperty("items").GetArrayLength());
        Assert.Equal((HttpStatusCode.NotFound, "conversation_not_found"), await RefusedAsync(foreign, $"/cases/{question}/notes", new { text = "x" }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{bots}/{botId}", new { managersMayAdd = false, directChats = false, paused = false, ai = new { support = false } }));
        Assert.Equal((HttpStatusCode.Forbidden, "bot_without_support"), await RefusedAsync(bot, $"/cases/{question}/notes", new { text = "x" }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{bots}/{botId}", new { managersMayAdd = false, directChats = false, paused = true, ai = new { support = true } }));
        Assert.Equal((HttpStatusCode.Forbidden, "bot_paused"), await RefusedAsync(bot, $"/cases/{question}/notes", new { text = "x" }));
    }

    private static async Task<Guid> ChannelAsync(ApiSession owner, Guid org, Guid workspace, string name) =>
        (await JsonAsync(await owner.PostAsync($"/api/v1/organizations/{org}/workspaces/{workspace}/channels", new { name, visibility = "private" })))
            .GetProperty("channel").GetProperty("id").GetGuid();

    /// <summary>A visitor of a website writes; returns the case.</summary>
    private static async Task<Guid> AskAsync(RuentisApiFactory api, ApiSession owner, Guid ownerId, Guid org, HttpClient visitor, string text)
    {
        var widget = (await JsonAsync(await owner.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await owner.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { ownerId }, enabled = true }));
        var session = await (await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v1", body = text }, Ct));
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().Conversations.Where(c => c.OrganizationId == org && c.CaseNumber != null).Select(c => c.Id).SingleAsync(Ct);
    }
}
