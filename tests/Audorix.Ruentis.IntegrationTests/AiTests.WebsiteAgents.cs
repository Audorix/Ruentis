using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 101: the AI assistant in website chats asks what administrators wrote, and proposes answers a person releases. The provider is simulated.</summary>
public sealed partial class AiTests
{
    private const string OrderQuestion = "What is your order number?";
    private const string EmailQuestion = "Which email address did you order with?";

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_website_agent_collects_details_and_says_only_what_a_person_released(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Script = (_, body) => AgentReplies(body) };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var (ana, ben) = (team.Ana, team.Ben);
        var widgets = $"/api/v1/organizations/{team.Organization}/widgets";
        var shop = await SupportWidgetAsync(team);
        var second = await SupportWidgetAsync(team);
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, Assistants(team), Own(limit: 1_000_000)));

        // An owner has to allow it. It is one for the organization, with the same name and questions everywhere.
        Assert.Empty((await JsonAsync(await ana.GetAsync(widgets + "/assistants"))).EnumerateArray());
        Assert.Equal("widget_assistant_not_available", await ErrorCodeAsync(await ChooseAsync(shop, "Nora", OrderQuestion)));
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, Assistants(team) + "/website-agent", new { allowed = true })).StatusCode);
        await AllowAgentAsync(true);
        Assert.Equal("website_agent_questions_limit", await ErrorCodeAsync(await ChooseAsync(shop, "Nora", "1", "2", "3", "4", "5", "6")));
        Assert.Equal("website_agent_question_too_long", await ErrorCodeAsync(await ChooseAsync(shop, "Nora", new string('a', 301))));
        AssertStatus(HttpStatusCode.OK, await ChooseAsync(second, "Otto", "?"));
        AssertStatus(HttpStatusCode.OK, await ChooseAsync(shop, "Nora", OrderQuestion, " ", EmailQuestion));
        var option = Assert.Single((await JsonAsync(await ana.GetAsync(widgets + "/assistants"))).EnumerateArray());
        Assert.Equal(("ruentis:agent", "Nora"), (option.GetProperty("id").GetString(), option.GetProperty("name").GetString()));
        Assert.Equal([OrderQuestion, EmailQuestion], option.GetProperty("questions").EnumerateArray().Select(q => q.GetString()));
        Assert.Equal("Nora", (await JsonAsync(await ana.GetAsync($"{widgets}/{second}"))).GetProperty("assistant").GetProperty("name").GetString());
        using var config = api.CreateHttpsClient();
        Assert.True((await JsonAsync(await config.GetAsync($"/api/v1/widget/{shop}/config", Ct))).GetProperty("assistantSupervised").GetBoolean());

        var knowledge = $"/api/v1/organizations/{team.Organization}/knowledge";
        var source = (await JsonAsync(await ana.PostAsync($"{knowledge}/questions", new { question = "How long is delivery?", answer = "Parcels arrive within three days." }))).GetProperty("id").GetGuid();

        // It asks word for word what was written, and leaves out what it knows.
        using var visitor = await VisitorAsync(api, shop);
        var chat = await WriteAsync(visitor, "Where is my parcel? My address is dora@shop.example");
        var thread = await SaidAsync(visitor, OrderQuestion);
        Assert.Equal((true, true), Assisted(thread));
        var asked = thread.GetProperty("items").EnumerateArray().Last().GetProperty("actor");
        Assert.Equal(("Nora", true), (asked.GetProperty("displayName").GetString(), asked.GetProperty("ai").GetBoolean()));
        Assert.Equal(0, (await InboxAsync()).GetProperty("counts").GetProperty("unassignedOpen").GetInt32());

        // Then the team has the case, with a summary only the team sees, and an answer that waits.
        await WriteAsync(visitor, "1234");
        var proposal = await ProposedAsync(chat);
        Assert.Equal("Three days.", proposal.GetProperty("text").GetString());
        Assert.Equal("Parcels arrive within three days.", Assert.Single(proposal.GetProperty("sources").EnumerateArray()).GetProperty("quote").GetString());
        thread = await JsonAsync(await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct));
        Assert.Equal((false, true), Assisted(thread));
        Assert.Equal(1, thread.GetProperty("case").GetProperty("queuePosition").GetInt32());
        Assert.DoesNotContain("Three days", thread.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(EmailQuestion, thread.GetRawText(), StringComparison.Ordinal);
        var note = Assert.Single((await JsonAsync(await ana.GetAsync($"/api/v1/support/conversations/{chat}/notes"))).EnumerateArray());
        Assert.Equal(("Short summary", "Nora"), (note.GetProperty("body").GetString(), note.GetProperty("author").GetProperty("displayName").GetString()));
        var item = Assert.Single((await InboxAsync()).GetProperty("items").EnumerateArray()).GetProperty("conversation");
        Assert.Equal((false, true, JsonValueKind.Null), (item.GetProperty("assistantAnswers").GetBoolean(), item.GetProperty("assistantProposes").GetBoolean(), item.GetProperty("firstResponseAtUtc").ValueKind));

        // Somebody takes the case; the assistant still proposes. Who does not answer cases cannot release anything.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/support/conversations/{chat}/claim"));
        var id = proposal.GetProperty("id").GetGuid();
        var url = $"/api/v1/support/conversations/{chat}/proposal";
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.PostAsync($"{url}/{id}/approve", new { text = "Hacked" })).StatusCode);
        Assert.Equal("website_agent_answer_gone", await ErrorCodeAsync(await ana.PostAsync($"{url}/{Guid.NewGuid()}/approve", new { })));
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"{url}/{id}/approve", new { text = "About three days." }));
        Assert.Equal("website_agent_answer_gone", await ErrorCodeAsync(await ana.PostAsync($"{url}/{id}/approve", new { text = "About three days." })));
        thread = await SaidAsync(visitor, "About three days.");
        Assert.True(thread.GetProperty("items").EnumerateArray().Last().GetProperty("actor").GetProperty("ai").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, Assert.Single((await InboxAsync()).GetProperty("items").EnumerateArray()).GetProperty("conversation").GetProperty("firstResponseAtUtc").ValueKind);

        // The next message brings the next answer. Withdrawn knowledge takes it away.
        await WriteAsync(visitor, "And by express?");
        await ProposedAsync(chat);
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{knowledge}/{source}"));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await ana.GetAsync(url))).GetProperty("answer").ValueKind);
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{knowledge}/questions", new { question = "How long is delivery?", answer = "Parcels arrive within three days." }));
        await WriteAsync(visitor, "Hello?");
        id = (await ProposedAsync(chat)).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{url}/{id}"));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await ana.GetAsync(url))).GetProperty("answer").ValueKind);
        await WriteAsync(visitor, "Anybody?");
        await ProposedAsync(chat);

        // Whoever writes to the customer takes over for good.
        await SayAsync(ana, chat, "I am here.");
        var view = await JsonAsync(await ana.GetAsync(url));
        Assert.Equal((false, JsonValueKind.Null), (view.GetProperty("proposes").GetBoolean(), view.GetProperty("answer").ValueKind));
        Assert.Equal((false, false), Assisted(await JsonAsync(await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct))));
        ai.Requests.Clear();
        await WriteAsync(visitor, "Thank you");
        await QuietAsync();
        Assert.Empty(ai.Requests);

        async Task<JsonElement> InboxAsync() => await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{team.Organization}/support/inbox"));

        async Task<JsonElement> ProposedAsync(Guid conversation)
        {
            while (true)
            {
                var answer = (await JsonAsync(await ana.GetAsync($"/api/v1/support/conversations/{conversation}/proposal"))).GetProperty("answer");
                if (answer.ValueKind != JsonValueKind.Null)
                {
                    return answer;
                }

                await Task.Delay(50, Ct);
            }
        }

        async Task QuietAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            while (await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().AssistantTurns.AnyAsync(Ct))
            {
                await Task.Delay(50, Ct);
            }
        }

        Task<HttpResponseMessage> ChooseAsync(Guid widget, string name, params string[] questions) => ChooseAgentAsync(team, widget, name, questions);

        async Task AllowAgentAsync(bool allowed) => await AiTests.AllowAgentAsync(team, allowed);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_visitor_gets_people_when_the_website_agent_is_not_wanted_or_cannot_help(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Script = (_, body) => AgentReplies(body) };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Assistants(team), Own(limit: 1_000_000)));
        await AllowAgentAsync(team, true);
        var shop = await SupportWidgetAsync(team);
        AssertStatus(HttpStatusCode.OK, await ChooseAgentAsync(team, shop, "Nora", OrderQuestion));
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync($"/api/v1/organizations/{team.Organization}/knowledge/questions", new { question = "How long is delivery?", answer = "Parcels arrive within three days." }));

        // Said in the chat, or with the button: no answer is proposed any more.
        using var said = await VisitorAsync(api, shop);
        await WriteAsync(said, "I want to talk to a person");
        await WaitAsync(said, (false, false));
        using var button = await VisitorAsync(api, shop);
        var chat = await WriteAsync(button, "Where is my parcel?");
        await SaidAsync(button, OrderQuestion);
        await WriteAsync(button, "1234");
        await WaitAsync(button, (false, true));
        AssertStatus(HttpStatusCode.OK, await button.PostAsync("/api/v1/widget/visitor/person", null, Ct));
        Assert.Equal((false, false), Assisted(await JsonAsync(await button.GetAsync("/api/v1/widget/visitor/conversation", Ct))));
        Assert.Equal(1, (await JsonAsync(await button.GetAsync("/api/v1/widget/visitor/conversation", Ct))).GetProperty("case").GetProperty("queuePosition").GetInt32() - 1);
        Assert.False((await JsonAsync(await team.Ana.GetAsync($"/api/v1/support/conversations/{chat}/proposal"))).GetProperty("proposes").GetBoolean());

        // Without the provider, the case waits for people all the same.
        ai.Failure = HttpStatusCode.ServiceUnavailable;
        using var fresh = await VisitorAsync(api, shop);
        await WriteAsync(fresh, "Where is my parcel?");
        await WaitAsync(fresh, (false, true));
        ai.Failure = null;

        // Somebody who takes the case while it still asks has it alone.
        using var taken = await VisitorAsync(api, shop);
        chat = await WriteAsync(taken, "Where is my parcel?");
        await SaidAsync(taken, OrderQuestion);
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync($"/api/v1/support/conversations/{chat}/claim"));
        await WaitAsync(taken, (false, false));

        // Switched off by an owner, also in chats that have begun.
        using var begun = await VisitorAsync(api, shop);
        await WriteAsync(begun, "Where is my parcel?");
        await SaidAsync(begun, OrderQuestion);
        await AllowAgentAsync(team, false);
        await WriteAsync(begun, "1234");
        await WaitAsync(begun, (false, false));
        using var config = api.CreateHttpsClient();
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await config.GetAsync($"/api/v1/widget/{shop}/config", Ct))).GetProperty("assistantName").ValueKind);

        async Task WaitAsync(HttpClient visitor, (bool, bool) roles)
        {
            while (Assisted(await JsonAsync(await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct))) != roles)
            {
                await Task.Delay(50, Ct);
            }
        }
    }

    private static async Task AllowAgentAsync(Team team, bool allowed) =>
        Assert.Equal(allowed, (await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, Assistants(team) + "/website-agent", new { allowed }))).GetProperty("websiteAgent").GetBoolean());

    private static Task<HttpResponseMessage> ChooseAgentAsync(Team team, Guid widget, string name, params string[] questions) =>
        team.Ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{team.Organization}/widgets/{widget}", new { assistant = new { id = "ruentis:agent", name, questions } });

    /// <summary>Whether the assistant answers now, and whether it takes part at all.</summary>
    private static (bool Answers, bool Supervised) Assisted(JsonElement thread) =>
        thread.GetProperty("case") is var c ? (c.GetProperty("assistantAnswers").GetBoolean(), c.GetProperty("assistantSupervised").GetBoolean()) : default;

    private static async Task<JsonElement> SaidAsync(HttpClient visitor, string text)
    {
        while (true)
        {
            var thread = await JsonAsync(await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct));
            if (thread.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("body").GetString() == text))
            {
                return thread;
            }

            await Task.Delay(50, Ct);
        }
    }

    private static object AgentReplies(JsonElement body)
    {
        if (Asks(body, "You decide what it still has to ask"))
        {
            var lines = body.GetProperty("messages")[1].GetProperty("content").GetString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonElement.Parse(l)).ToList();
            var customer = string.Join(' ', lines.Where(l => l.TryGetProperty("from", out var from) && from.GetString() == "customer").Select(l => l.GetProperty("text").GetString()));
            var answered = lines.Where(l => l.TryGetProperty("question", out _)).Where(l => l.GetProperty("text").GetString() == EmailQuestion && customer.Contains('@', StringComparison.Ordinal))
                .Select(l => l.GetProperty("question").GetInt32());
            return Replied(JsonSerializer.Serialize(new { answered, person = customer.Contains("a person", StringComparison.Ordinal) }));
        }

        return body.GetRawText().Contains("three days", StringComparison.Ordinal)
            ? Replied("""{"found":true,"text":"Three days.","sources":[{"source":1,"quote":"Parcels arrive within three days."}],"missing":null}""")
            : Drafted(body, "Short summary");
    }
}
