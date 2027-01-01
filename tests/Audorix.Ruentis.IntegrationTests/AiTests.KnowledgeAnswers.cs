using System.Net;
using System.Text.Json;
using Audorix.Ruentis.IntegrationTests.Support;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 99: answers with sources from the approved knowledge, and test questions for them. The provider is simulated.</summary>
public sealed partial class AiTests
{
    private const string Returns = "Send it back within 30 days. Refunds take a week.";

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_answer_names_its_sources_or_there_is_none(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Script = (_, body) => Drafted(body, Draft) };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var ana = team.Ana;
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, Assistants(team), Own()));
        await AllowHelpAsync(team, true);
        using var visitor = await VisitorAsync(api, await SupportWidgetAsync(team));
        var chat = await WriteAsync(visitor, "Can I return my lamp?");
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/support/conversations/{chat}/notes", new { body = "Supplier is bankrupt" }));
        var help = $"/api/v1/support/conversations/{chat}/help";
        var knowledge = $"/api/v1/organizations/{team.Organization}/knowledge";

        // Without approved knowledge there is nothing to ask.
        ai.Requests.Clear();
        Assert.False((await JsonAsync(await ana.GetAsync(help))).GetProperty("answers").GetBoolean());
        Assert.Equal("knowledge_none", await ErrorCodeAsync(await ana.PostAsync(help, new { kind = "answer" })));
        Assert.Empty(ai.Requests);
        var returns = (await JsonAsync(await ana.PostAsync($"{knowledge}/questions", new { question = "How do returns work?", answer = Returns }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{knowledge}/questions", new { question = "When are you open?", answer = "From 9 to 5. See https://shop.example.org/hours" }));
        Assert.True((await JsonAsync(await ana.GetAsync(help))).GetProperty("answers").GetBoolean());

        // The quote is in the source: an answer. A made-up quote of another source is left out.
        ai.Script = (_, body) => Answered(body, true, "You have 30 days.", "Whether the lamp was used.", ("How do returns work?", "send it back within 30 days"), ("When are you open?", "open on Sundays"));
        var answer = await JsonAsync(await ana.PostAsync(help, new { kind = "answer", language = "es" }));
        Assert.Equal(("You have 30 days.", "Whether the lamp was used."), (answer.GetProperty("text").GetString(), answer.GetProperty("missing").GetString()));
        var source = Assert.Single(answer.GetProperty("sources").EnumerateArray());
        Assert.Equal(("question", "How do returns work?", "send it back within 30 days"), (source.GetProperty("kind").GetString(), source.GetProperty("title").GetString(), source.GetProperty("quote").GetString()));
        var (instructions, text) = LastAsked(ai);
        Assert.Contains("Spanish", instructions, StringComparison.Ordinal);
        Assert.Contains(Returns, text, StringComparison.Ordinal);
        Assert.Contains("Can I return my lamp?", text, StringComparison.Ordinal);
        Assert.DoesNotContain("bankrupt", text, StringComparison.Ordinal);

        // Nothing found, nothing quoted, a wrong quote, or an invented link: no answer.
        foreach (var script in new Func<JsonElement, object>[]
        {
            body => Answered(body, false, "", "Returns of lamps."),
            body => Answered(body, true, "You have 30 days."),
            body => Answered(body, true, "You have 60 days.", null, ("How do returns work?", "send it back within 60 days")),
            body => Answered(body, true, "See https://evil.example.org/", null, ("How do returns work?", "send it back within 30 days")),
        })
        {
            ai.Script = (_, body) => script(body);
            answer = await JsonAsync(await ana.PostAsync(help, new { kind = "answer" }));
            Assert.Equal((string.Empty, 0), (answer.GetProperty("text").GetString(), answer.GetProperty("sources").GetArrayLength()));
        }

        ai.Script = (_, body) => Answered(body, true, "See https://shop.example.org/hours.", null, ("When are you open?", "from 9 to 5"));
        Assert.Equal("See https://shop.example.org/hours.", (await JsonAsync(await ana.PostAsync(help, new { kind = "answer" }))).GetProperty("text").GetString());

        // Withdrawn while the answer is written: nobody gets it. The next one is made without it.
        ai.Delay = TimeSpan.FromSeconds(1);
        ai.Requests.Clear();
        ai.Script = (_, body) => Answered(body, true, "You have 30 days.", null, ("How do returns work?", "send it back within 30 days"));
        var asked = ana.PostAsync(help, new { kind = "answer" });
        await ai.ReceivedAsync("return my lamp");
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{knowledge}/{returns}"));
        Assert.Equal("knowledge_changed", await ErrorCodeAsync(await asked));
        ai.Delay = TimeSpan.Zero;
        ai.Script = (_, body) => Answered(body, false, "", "Returns.");
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(help, new { kind = "answer" }));
        Assert.DoesNotContain("30 days", LastAsked(ai).Text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_large_knowledge_is_searched_first(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Script = (_, body) => Drafted(body, Draft) };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Assistants(team), Own(limit: 1_000_000)));
        await AllowHelpAsync(team, true);
        using var visitor = await VisitorAsync(api, await SupportWidgetAsync(team));
        var chat = await WriteAsync(visitor, "¿Puedo devolver mi lámpara?");
        var help = $"/api/v1/support/conversations/{chat}/help";
        var questions = $"/api/v1/organizations/{team.Organization}/knowledge/questions";
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync(questions, new { question = "How do returns work?", answer = Returns }));
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync(questions, new { question = "History", answer = string.Join('\n', Enumerable.Range(0, 1500).Select(i => $"In year {i} something happened in our town.")) }));

        // The AI says what to look for, in the language of the knowledge. Only what fits is sent.
        ai.Script = (_, body) => Asks(body, "\"words\"") ? Replied("""{"words":["returns","refund"],"sources":[1,99]}""")
            : Answered(body, true, "Tiene 30 días.", null, ("How do returns work?", "send it back within 30 days"));
        ai.Requests.Clear();
        Assert.Equal("Tiene 30 días.", (await JsonAsync(await team.Ana.PostAsync(help, new { kind = "answer" }))).GetProperty("text").GetString());
        Assert.Equal(2, ai.Requests.Count);
        Assert.DoesNotContain("something happened", ai.Requests.First().Body, StringComparison.Ordinal);
        Assert.Contains(Returns, LastAsked(ai).Text, StringComparison.Ordinal);
        Assert.True(LastAsked(ai).Text.Length < 70_000);

        // Nothing fits: no answer, and no second request.
        ai.Script = (_, _) => Replied("""{"words":["spaceship"],"sources":[]}""");
        ai.Requests.Clear();
        Assert.Equal(string.Empty, (await JsonAsync(await team.Ana.PostAsync(help, new { kind = "answer" }))).GetProperty("text").GetString());
        Assert.Single(ai.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Test_questions_show_what_a_change_did_to_the_answers(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Script = (_, body) => Drafted(body, Draft) };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime(), new() { ["AI:JobPollInterval"] = "00:00:00.05" });
        using var team = await Team.OpenAsync(api);
        var ana = team.Ana;
        var knowledge = $"/api/v1/organizations/{team.Organization}/knowledge";
        var tests = $"{knowledge}/tests";

        // Only administrators, and only when it can work.
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.GetAsync(tests)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.PostAsync($"{tests}/runs", new { })).StatusCode);
        Assert.Equal("ai_off", await ErrorCodeAsync(await ana.PostAsync($"{tests}/runs", new { })));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, Assistants(team), Own(limit: 1_000_000)));
        Assert.Equal("knowledge_none", await ErrorCodeAsync(await ana.PostAsync($"{tests}/runs", new { })));
        var returns = (await JsonAsync(await ana.PostAsync($"{knowledge}/questions", new { question = "How do returns work?", answer = Returns }))).GetProperty("id").GetGuid();
        Assert.Equal("knowledge_test_empty", await ErrorCodeAsync(await ana.PostAsync($"{tests}/runs", new { })));
        Assert.Equal("knowledge_question_required", await ErrorCodeAsync(await ana.PostAsync(tests, new { question = " " })));
        foreach (var (question, expected) in new[] { ("Returns?", "30 days"), ("Refunds?", "A week"), ("Weather?", null), ("President?", null), ("Warranty?", "Two years"), ("Broken?", "x") })
        {
            AssertStatus(HttpStatusCode.OK, await ana.PostAsync(tests, new { question, expected }));
        }

        ai.Script = (_, body) => Judged(body) ?? (Asks(body, "Broken?") ? Replied("no json")
            : Asks(body, "Weather?") || Asks(body, "Warranty?") ? Answered(body, false, "", "All of it.")
            : Answered(body, true, "You have 30 days.", null, ("How do returns work?", "send it back within 30 days")));
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{tests}/runs", new { language = "es" }));
        var run = await FinishedAsync();
        Assert.Equal(("done", 6, 6, 2, 1, "own-model", 1), (run.GetProperty("state").GetString(), run.GetProperty("total").GetInt32(), run.GetProperty("asked").GetInt32(),
            run.GetProperty("right").GetInt32(), run.GetProperty("failed").GetInt32(), run.GetProperty("model").GetString(), run.GetProperty("sources").GetInt32()));
        Assert.Equal([("right", null), ("wrong", null), ("right", null), ("unexpected", null), ("notFound", null), ("failed", null)], await VerdictsAsync(run));
        Assert.Contains(ai.Requests, r => r.Body.Contains("expected", StringComparison.Ordinal) && r.Body.Contains("Spanish", StringComparison.Ordinal));

        // A better answer shows next to the one before. Deleted questions are no longer asked.
        var broken = (await JsonAsync(await ana.GetAsync(tests))).GetProperty("questions").EnumerateArray().Single(q => q.GetProperty("question").GetString() == "Broken?");
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{tests}/{broken.GetProperty("id").GetGuid()}"));
        ai.Script = (_, body) => Judged(body) ?? (Asks(body, "Returns?") || Asks(body, "Refunds?")
            ? Answered(body, true, Asks(body, "Returns?") ? "You have 30 days." : "A week.", null, ("How do returns work?", "send it back within 30 days")) : Answered(body, false, "", null));
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{tests}/runs", new { }));
        run = await FinishedAsync();
        Assert.Equal([("right", "right"), ("right", "wrong"), ("right", "right"), ("right", "unexpected"), ("notFound", "notFound")], await VerdictsAsync(run));

        // Without its source, an old answer is deleted too.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{knowledge}/{returns}"));
        var results = (await JsonAsync(await ana.GetAsync($"{tests}/runs/{run.GetProperty("id").GetGuid()}"))).EnumerateArray().ToList();
        Assert.Equal([true, true, false, false, false], results.Select(r => r.GetProperty("erased").GetBoolean()));
        Assert.All(results, r => Assert.Equal(JsonValueKind.Null, r.GetProperty("answer").ValueKind));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.GetAsync($"{tests}/runs/{run.GetProperty("id").GetGuid()}")).StatusCode);

        // Stopped in the middle, and given up when the key is refused. What was asked stays.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{knowledge}/questions", new { question = "How do returns work?", answer = Returns }));
        ai.Requests.Clear();
        ai.Script = (_, body) =>
        {
            ai.Delay = TimeSpan.FromMinutes(1);
            return Judged(body) ?? Answered(body, false, "", null);
        };
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{tests}/runs", new { }));
        await ai.ReceivedAsync("Refunds?");
        Assert.Equal("knowledge_test_running", await ErrorCodeAsync(await ana.PostAsync($"{tests}/runs", new { })));
        run = (await JsonAsync(await ana.GetAsync(tests))).GetProperty("runs")[0];
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{tests}/runs/{run.GetProperty("id").GetGuid()}/cancel"));
        run = await FinishedAsync();
        Assert.Equal(("stopped", 1), (run.GetProperty("state").GetString(), run.GetProperty("asked").GetInt32()));
        ai.Delay = TimeSpan.Zero;
        ai.Failure = HttpStatusCode.Unauthorized;
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{tests}/runs", new { }));
        run = await FinishedAsync();
        Assert.Equal(("stopped", 0, "ai_key_rejected"), (run.GetProperty("state").GetString(), run.GetProperty("asked").GetInt32(), run.GetProperty("error").GetString()));

        async Task<JsonElement> FinishedAsync()
        {
            while (true)
            {
                var newest = (await JsonAsync(await ana.GetAsync(tests))).GetProperty("runs")[0];
                if (newest.GetProperty("state").GetString() != "running")
                {
                    return newest;
                }

                await Task.Delay(50, Ct);
            }
        }

        async Task<List<(string?, string?)>> VerdictsAsync(JsonElement of) => (await JsonAsync(await ana.GetAsync($"{tests}/runs/{of.GetProperty("id").GetGuid()}"))).EnumerateArray()
            .Select(r => (r.GetProperty("verdict").GetString(), r.GetProperty("before").GetString())).ToList();
    }

    private static object Replied(string content) =>
        new { choices = new[] { new { finish_reason = "stop", message = new { content } } }, usage = new { prompt_tokens = 50, completion_tokens = 20 } };

    private static bool Asks(JsonElement body, string text) => body.GetProperty("messages").EnumerateArray().Any(m => m.GetProperty("content").GetString()!.Contains(text, StringComparison.Ordinal))
        || (text == "\"words\"" && body.GetProperty("messages")[0].GetProperty("content").GetString()!.Contains("prepare a search", StringComparison.Ordinal));

    /// <summary>Right when the expected words are in the answer.</summary>
    private static object? Judged(JsonElement body)
    {
        if (!Asks(body, "You check the answer"))
        {
            return null;
        }

        using var given = JsonDocument.Parse(body.GetProperty("messages")[1].GetProperty("content").GetString()!);
        var correct = given.RootElement.GetProperty("answer").GetString()!.Contains(given.RootElement.GetProperty("expected").GetString()!, StringComparison.Ordinal);
        return Replied(JsonSerializer.Serialize(new { reason = correct ? "It says so." : "Something else.", correct }));
    }

    /// <summary>An answer whose sources are named by title, as they were numbered in the request.</summary>
    private static object Answered(JsonElement body, bool found, string text, string? missing = null, params (string Title, string Quote)[] quotes)
    {
        var lines = body.GetProperty("messages")[1].GetProperty("content").GetString()!.Split('\n').Select(l => JsonElement.Parse(l)).Where(l => l.TryGetProperty("source", out _)).ToList();
        var sources = quotes.Select(q => new { source = lines.First(l => l.GetProperty("title").GetString() == q.Title).GetProperty("source").GetInt32(), quote = q.Quote });
        return Replied(JsonSerializer.Serialize(new { sources, found, text, missing }));
    }
}
