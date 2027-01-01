using System.Diagnostics;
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

/// <summary>Bots in chosen conversations (Phase 170, ADR-073).</summary>
public sealed partial class BotTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_bot_reads_and_answers_only_where_it_was_added(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var bots = $"/api/v1/organizations/{org}/bots";

        // Only administrators make bots; people outside do not learn anything.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync(bots, new { name = "Helper" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(bots)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await carl.GetAsync($"{bots}/available")).StatusCode);
        Assert.Equal("integration_name_invalid", await ErrorCodeAsync(await ana.PostAsync(bots, new { name = " " })));
        var (botId, key) = await CreateAsync(ana, bots, new { name = "Helper", description = "Answers questions" });
        Assert.Equal("bot_name_taken", await ErrorCodeAsync(await ana.PostAsync(bots, new { name = "helper" })));
        var listed = (await JsonAsync(await ana.GetAsync(bots)))[0];
        Assert.DoesNotContain(key, listed.GetRawText(), StringComparison.Ordinal);
        Assert.Equal((key[^4..], 0), (listed.GetProperty("keyEnding").GetString(), listed.GetProperty("rooms").GetInt32()));
        var botUser = listed.GetProperty("userId").GetGuid();

        // Ben manages a group. Until the administrator allows it, he cannot see or add the bot.
        var group = await GroupAsync(ben, org, "Project");
        await SendAsync(ben, group, "Before the bot");
        Assert.Equal(0, (await JsonAsync(await ben.GetAsync($"{bots}/available"))).GetArrayLength());
        Assert.Equal("bot_not_found", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/conversations/{group}/bots", new { botId })));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{bots}/{botId}", new { description = "Answers questions", managersMayAdd = true, directChats = false, paused = false }));
        Assert.Equal(botId, (await JsonAsync(await ben.GetAsync($"{bots}/available")))[0].GetProperty("id").GetGuid());
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync($"/api/v1/conversations/{group}/bots", new { botId }));
        Assert.Equal("already_participant", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/conversations/{group}/bots", new { botId })));

        // The key opens the bot's own endpoints and nothing else; a wrong one opens nothing.
        using var bot = Client(api, key);
        using var stranger = Client(api, key[..^1] + "!");
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(Bot(""), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bot.GetAsync(Bot("/../conversations"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bot.GetAsync(new Uri("/api/v1/integration/cases", UriKind.Relative), Ct)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await ana.GetAsync("/api/v1/bot")).StatusCode);
        Assert.Equal("Helper", (await ReadAsync(bot, "")).GetProperty("name").GetString());
        Assert.Equal(["Project"], (await ReadAsync(bot, "/conversations")).EnumerateArray().Select(c => c.GetProperty("title").GetString()));

        // It reads from the moment it was added, and nothing of other conversations.
        var other = await GroupAsync(ben, org, "Without the bot");
        await SendAsync(ben, other, "Not for bots");
        Assert.Empty(await MessagesAsync(bot));
        await SendAsync(ben, group, "@Helper what is new?", botUser);
        await SendAsync(ben, group, "And tomorrow?");
        var waiting = await MessagesAsync(bot);
        Assert.Equal(["@Helper what is new?", "And tomorrow?"], waiting.Select(m => m.GetProperty("text").GetString()));
        Assert.Equal([true, false], waiting.Select(m => m.GetProperty("mentionsBot").GetBoolean()));
        Assert.All(waiting, m => Assert.Equal(("Ben", "group"), (m.GetProperty("author").GetProperty("name").GetString(), m.GetProperty("conversationType").GetString())));

        // Answering confirms nothing: what it has not confirmed is delivered again, also after a restart.
        var answer = new { text = "Nothing yet, @everyone", clientMessageId = "a1", replyToId = waiting[0].GetProperty("id").GetGuid() };
        var sent = await PostAsync(bot, $"/conversations/{group}/messages", answer);
        Assert.Equal(sent.GetProperty("id").GetGuid(), (await PostAsync(bot, $"/conversations/{group}/messages", answer)).GetProperty("id").GetGuid());
        Assert.Equal(2, (await MessagesAsync(bot)).Count);
        await ConfirmAsync(bot, group, waiting[0].GetProperty("sequence").GetInt64());
        Assert.Equal(["And tomorrow?"], (await MessagesAsync(bot)).Select(m => m.GetProperty("text").GetString()));
        await ConfirmAsync(bot, group, waiting[1].GetProperty("sequence").GetInt64());
        Assert.Empty(await MessagesAsync(bot));

        // People see who it is: labelled in the message and among the members, never as a manager.
        var seen = (await HistoryAsync(ben, group)).Single(m => m.GetProperty("id").GetGuid() == sent.GetProperty("id").GetGuid());
        Assert.Equal(("Helper", true), (seen.GetProperty("actor").GetProperty("displayName").GetString(), seen.GetProperty("actor").GetProperty("bot").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("mentions").ValueKind); // @everyone stays text
        var members = (await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{group}"))).GetProperty("participants").EnumerateArray().ToList();
        Assert.Equal([false, true], members.Select(m => m.GetProperty("user").GetProperty("bot").GetBoolean()).Order());
        Assert.Equal("bot_role_fixed", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/participants/{botUser}", new { role = "administrator" })));

        // It is found nowhere among people, and has no way into conversations the usual way.
        Assert.Equal(0, (await JsonAsync(await ben.GetAsync("/api/v1/users/search?q=Helper"))).GetArrayLength());
        Assert.Equal("user_not_found", await ErrorCodeAsync(await ben.PostAsync("/api/v1/conversations/direct", new { userId = botUser })));
        Assert.Equal("user_not_found", await ErrorCodeAsync(await ben.PostAsync("/api/v1/conversations/direct", new { userId = botUser, organizationId = org })));
        Assert.Equal("validation_failed", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/conversations/{other}/participants", new { userIds = new[] { botUser } })));
        var personal = await GroupAsync(ben, null, "Family");
        Assert.Equal("bots_need_organization", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/conversations/{personal}/bots", new { botId })));

        // Removed: at once, also for a message it was about to send.
        await SendAsync(ben, group, "Read by nobody");
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{group}/participants/{botUser}"));
        Assert.Empty(await MessagesAsync(bot));
        Assert.Equal((HttpStatusCode.NotFound, "conversation_not_found"), await RefusedAsync(bot, $"/conversations/{group}/messages", new { text = "Still here?" }));
        Assert.Equal((HttpStatusCode.NotFound, "conversation_not_found"), await RefusedAsync(bot, $"/conversations/{group}/confirm", new { sequence = 99 }));
        Assert.Contains(await HistoryAsync(ben, group), m => m.GetProperty("actor").GetProperty("bot").GetBoolean());

        // Added again it starts anew: nothing from the time in between.
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync($"/api/v1/conversations/{group}/bots", new { botId }));
        Assert.Empty(await MessagesAsync(bot));
        await SendAsync(ben, group, "Welcome back");
        Assert.Equal(["Welcome back"], (await MessagesAsync(bot)).Select(m => m.GetProperty("text").GetString()));

        // When the only person leaves, the bot does not become the owner.
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync($"/api/v1/conversations/{group}/leave"));
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        Assert.Equal(Domain.Conversations.ParticipantRole.Member, (await data.ConversationParticipants.AsNoTracking().SingleAsync(p => p.ConversationId == group && p.UserId == botUser, Ct)).Role);
        Assert.NotEqual(Guid.Empty, benId);

        // Everything goes with the organization.
        var name = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}"))).GetProperty("name").GetString();
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{org}/delete", new { confirmName = name }));
        Assert.False(await data.Users.AnyAsync(u => u.Id == botUser, Ct));
        Assert.False(await data.Bots.AnyAsync(Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await bot.GetAsync(Bot(""), Ct)).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Administrators_pause_and_withdraw_bots_and_allow_direct_chats(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var bots = $"/api/v1/organizations/{org}/bots";
        var (botId, key) = await CreateAsync(ana, bots, new { name = "Helper", directChats = true });
        var (_, secondKey) = await CreateAsync(ana, bots, new { name = "Second", directChats = true });
        var botUser = (await JsonAsync(await ana.GetAsync(bots)))[0].GetProperty("userId").GetGuid();
        using var bot = Client(api, key);
        using var second = Client(api, secondKey);

        // A channel, added by the administrator; only she may, as long as managers may not.
        var ws = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/workspaces")))[0].GetProperty("id").GetGuid();
        var channel = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/workspaces/{ws}/channels", new { name = "help", visibility = "public" })))
            .GetProperty("channel").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/conversations/{channel}/bots", new { botId }));
        var secondId = (await JsonAsync(await ana.GetAsync(bots)))[1].GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/conversations/{channel}/bots", new { botId = secondId }));

        // A direct chat with a member.
        var available = await JsonAsync(await ben.GetAsync($"{bots}/available"));
        Assert.Equal((true, false), (available[0].GetProperty("directChats").GetBoolean(), available[0].GetProperty("mayAdd").GetBoolean()));
        var opened = await ben.PostAsync("/api/v1/conversations/direct", new { userId = botUser, organizationId = org });
        AssertStatus(HttpStatusCode.Created, opened);
        var direct = await JsonAsync(opened);
        var chat = direct.GetProperty("id").GetGuid();
        Assert.True(direct.GetProperty("counterpart").GetProperty("bot").GetBoolean());
        await SendAsync(ben, chat, "Hello");
        var hello = Assert.Single(await MessagesAsync(bot));
        Assert.Equal(("direct", "Hello"), (hello.GetProperty("conversationType").GetString(), hello.GetProperty("text").GetString()));
        Assert.Contains((await ReadAsync(bot, "/conversations")).EnumerateArray(), c => c.GetProperty("person").GetString() == "Ben");

        // A question in a thread, answered there. Bots do not get each other's messages, so they cannot go round in circles.
        var question = await SendAsync(ana, channel, "Who is on call?");
        var threaded = await PostAsync(bot, $"/conversations/{channel}/messages", new { text = "Ben is", threadId = question });
        Assert.DoesNotContain(await MessagesAsync(second), m => m.GetProperty("id").GetGuid() == threaded.GetProperty("id").GetGuid());
        Assert.Contains(await MessagesAsync(second), m => m.GetProperty("id").GetGuid() == question);

        // Waiting ends as soon as there is a message.
        foreach (var m in await MessagesAsync(bot))
        {
            await ConfirmAsync(bot, m.GetProperty("conversationId").GetGuid(), m.GetProperty("sequence").GetInt64());
        }

        var watch = Stopwatch.StartNew();
        var next = bot.GetAsync(Bot("/messages?wait=20"), Ct);
        await SendAsync(ben, chat, "Are you there?");
        using (var answer = await next)
        {
            Assert.Equal("Are you there?", (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("messages")[0].GetProperty("text").GetString());
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"Waited {watch.Elapsed}.");

        // Paused: nothing in or out, but nothing is lost either.
        await SetAsync(ana, bots, botId, directChats: true, paused: true);
        Assert.True((await ReadAsync(bot, "")).GetProperty("paused").GetBoolean());
        Assert.Equal((HttpStatusCode.Forbidden, "bot_paused"), await RefusedAsync(bot, $"/conversations/{chat}/messages", new { text = "x" }));
        using (var refused = await bot.GetAsync(Bot("/messages"), Ct))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "bot_paused"), (refused.StatusCode, await ErrorCodeAsync(refused)));
        }

        await SendAsync(ben, chat, "While it was paused");
        await SetAsync(ana, bots, botId, directChats: true, paused: false);
        Assert.Equal(["Are you there?", "While it was paused"], (await MessagesAsync(bot)).Select(m => m.GetProperty("text").GetString()));

        // Direct chats switched off again: closed on both sides, the history stays.
        await SetAsync(ana, bots, botId, directChats: false, paused: false);
        Assert.Empty(await MessagesAsync(bot));
        Assert.Equal((HttpStatusCode.NotFound, "conversation_not_found"), await RefusedAsync(bot, $"/conversations/{chat}/messages", new { text = "x" }));
        Assert.Equal("bot_unavailable", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/conversations/{chat}/messages", new { clientMessageId = "n1", body = "Hello?" })));
        Assert.Contains(await HistoryAsync(ben, chat), m => m.GetProperty("body").GetString() == "Hello");

        // A new key stops the old one at once.
        var replaced = (await JsonAsync(await ana.PostAsync($"{bots}/{botId}/key"))).GetProperty("key").GetString()!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await bot.GetAsync(Bot(""), Ct)).StatusCode);
        using var again = Client(api, replaced);
        Assert.Equal("Helper", (await ReadAsync(again, "")).GetProperty("name").GetString());

        // Withdrawn for good: out of the channel, its messages stay and keep the label.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Delete, $"{bots}/{botId}")).StatusCode);
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{bots}/{botId}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await again.GetAsync(Bot(""), Ct)).StatusCode);
        Assert.Equal("bot_not_found", await ErrorCodeAsync(await ana.PostAsync($"{bots}/{botId}/key")));
        Assert.DoesNotContain((await JsonAsync(await ana.GetAsync($"/api/v1/channels/{channel}"))).GetProperty("members").EnumerateArray(),
            m => m.GetProperty("user").GetProperty("id").GetGuid() == botUser);
        var replies = await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{channel}/messages/{question}/thread"));
        Assert.Contains("\"bot\":true", replies.GetRawText(), StringComparison.Ordinal);

        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        var entries = await data.AuditEntries.AsNoTracking().Where(e => e.Action.StartsWith("organization.bot_")).Select(e => new { e.Action, e.Details }).ToListAsync(Ct);
        Assert.Equal(["organization.bot_added", "organization.bot_changed", "organization.bot_created", "organization.bot_key_replaced", "organization.bot_paused", "organization.bot_resumed", "organization.bot_withdrawn"],
            entries.Select(e => e.Action).Distinct().Order(StringComparer.Ordinal));
        Assert.All(entries, e => Assert.DoesNotContain("rtbot_", e.Details ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Messages_per_minute_and_what_one_request_returns_are_limited()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db, new Dictionary<string, string?> { ["Integrations:BotMessagesPerMinute"] = "2" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var org = await CreateOrganizationAsync(ana);
        var (botId, key) = await CreateAsync(ana, $"/api/v1/organizations/{org}/bots", new { name = "Helper" });
        using var bot = Client(api, key);
        var busy = await GroupAsync(ana, org, "Busy");
        var quiet = await GroupAsync(ana, org, "Quiet");
        foreach (var group in new[] { busy, quiet })
        {
            AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/conversations/{group}/bots", new { botId }));
        }

        for (var i = 0; i < 6; i++)
        {
            await SendAsync(ana, busy, $"Busy {i}");
        }

        await SendAsync(ana, quiet, "Quiet 0");

        // A busy conversation does not hold up a quiet one, and its messages come in order without a gap.
        var page = (await ReadAsync(bot, "/messages?limit=4")).GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("text").GetString()).ToList();
        Assert.Contains("Quiet 0", page);
        Assert.Equal(["Busy 0", "Busy 1"], page.Where(t => t!.StartsWith("Busy", StringComparison.Ordinal)));
        foreach (var query in new[] { "?limit=0", "?limit=101", "?wait=-1", "?wait=26" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await bot.GetAsync(Bot("/messages" + query), Ct)).StatusCode);
        }

        await PostAsync(bot, $"/conversations/{busy}/messages", new { text = "1" });
        await PostAsync(bot, $"/conversations/{quiet}/messages", new { text = "2" });
        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_requests"), await RefusedAsync(bot, $"/conversations/{busy}/messages", new { text = "3" }));
    }

    private static HttpClient Client(RuentisApiFactory api, string key)
    {
        var client = api.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static Uri Bot(string path) => new("/api/v1/bot" + path, UriKind.Relative);

    private static async Task<(Guid Id, string Key)> CreateAsync(ApiSession administrator, string bots, object bot)
    {
        var made = await administrator.PostAsync(bots, bot);
        AssertStatus(HttpStatusCode.OK, made, await made.Content.ReadAsStringAsync(Ct));
        var json = await JsonAsync(made);
        return (json.GetProperty("id").GetGuid(), json.GetProperty("key").GetString()!);
    }

    private static async Task SetAsync(ApiSession administrator, string bots, Guid botId, bool directChats, bool paused) =>
        AssertStatus(HttpStatusCode.OK, await administrator.SendAsync(HttpMethod.Put, $"{bots}/{botId}", new { description = "", managersMayAdd = false, directChats, paused }));

    private static async Task<Guid> GroupAsync(ApiSession owner, Guid? org, string title)
    {
        var made = await owner.PostAsync("/api/v1/conversations/groups", new { title, organizationId = org, userIds = Array.Empty<Guid>() });
        AssertStatus(HttpStatusCode.Created, made, await made.Content.ReadAsStringAsync(Ct));
        return (await JsonAsync(made)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> SendAsync(ApiSession session, Guid conversation, string body, params Guid[] mentionUserIds)
    {
        var sent = await session.PostAsync($"/api/v1/conversations/{conversation}/messages", new { clientMessageId = Guid.NewGuid().ToString("N"), body, mentionUserIds });
        AssertStatus(HttpStatusCode.Created, sent, await sent.Content.ReadAsStringAsync(Ct));
        return (await JsonAsync(sent)).GetProperty("id").GetGuid();
    }

    private static async Task<List<JsonElement>> HistoryAsync(ApiSession session, Guid conversation) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/conversations/{conversation}/history"))).GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("kind").GetString() == "message").ToList();

    private static async Task<JsonElement> ReadAsync(HttpClient bot, string path)
    {
        using var response = await bot.GetAsync(Bot(path), Ct);
        AssertStatus(HttpStatusCode.OK, response, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<List<JsonElement>> MessagesAsync(HttpClient bot) => (await ReadAsync(bot, "/messages")).GetProperty("messages").EnumerateArray().ToList();

    private static async Task<JsonElement> PostAsync(HttpClient bot, string path, object body)
    {
        using var response = await bot.PostAsJsonAsync(Bot(path), body, Ct);
        AssertStatus(HttpStatusCode.OK, response, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task ConfirmAsync(HttpClient bot, Guid conversation, long sequence)
    {
        using var response = await bot.PostAsJsonAsync(Bot($"/conversations/{conversation}/confirm"), new { sequence }, Ct);
        AssertStatus(HttpStatusCode.NoContent, response, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<(HttpStatusCode Status, string? Code)> RefusedAsync(HttpClient bot, string path, object body)
    {
        using var response = await bot.PostAsJsonAsync(Bot(path), body, Ct);
        return (response.StatusCode, await ErrorCodeAsync(response));
    }
}
