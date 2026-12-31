using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 175: conversations with tools, answers of a fixed form and search by meaning, for optional modules.</summary>
public sealed partial class AiTests
{
    private const string Form = """{"type":"object","properties":{"found":{"type":"boolean"},"text":{"type":"string"}},"required":["found","text"],"additionalProperties":false}""";

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_assistant_of_a_module_uses_its_tools_with_the_organizations_provider(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var folder = new ModuleTests.ModuleFolder();
        folder.Install("SampleModule", "notes");
        var ai = new FakeAi();
        ai.Script = Notes;
        await using var api = await StartAiAsync(db, ai, new AdjustableTime(), new() { ["Modules:Folder"] = folder.Path, ["Database:MigrateOnStartup"] = "true" });
        using var team = await Team.OpenAsync(api);
        var (assistants, embeddings) = ($"/api/v1/organizations/{team.Organization}/ai/assistants", $"/api/v1/organizations/{team.Organization}/ai/embeddings");
        var notes = $"/api/v1/modules/notes/organizations/{team.Organization}";
        foreach (var text in new[] { "The door code is on the board", "Water the plants", "Lunch is at one" })
        {
            AssertStatus(HttpStatusCode.Created, await team.Ana.PostAsync(notes, new { text }));
        }

        // Owners see which module uses it, and nothing is sent before they switch it on.
        var off = await JsonAsync(await team.Ana.GetAsync(assistants));
        Assert.Equal(("assistants", "off"), (off.GetProperty("capability").GetString(), off.GetProperty("source").GetString()));
        var use = Assert.Single(off.GetProperty("usedBy").EnumerateArray());
        Assert.Equal(("notes", "Answers questions about notes. The question and matching notes are sent."), (use.GetProperty("name").GetString(), use.GetProperty("purpose").GetString()));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await team.Ana.GetAsync(team.Ai))).GetProperty("usedBy").ValueKind);
        var question = new { text = "How do I water?" };
        var refused = await team.Ana.PostAsync(notes + "/questions", question);
        Assert.Equal((HttpStatusCode.Conflict, "ai_off"), (refused.StatusCode, await ErrorCodeAsync(refused)));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, assistants, Own())).StatusCode);
        await AssertFieldAsync("ai_provider_invalid", await team.Ana.SendAsync(HttpMethod.Put, embeddings, Own(kind: "Anthropic")));
        await AssertFieldAsync("ai_limit_invalid", await team.Ana.SendAsync(HttpMethod.Put, embeddings, Own(limit: 10)));
        Assert.Empty(ai.Requests);

        // Each is tried first. Claude for the answers, another provider for the search.
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, assistants, Own(endpoint: "", model: "claude-opus-5-6", kind: "Anthropic")));
        Assert.Contains("Set ready to true", Assert.Single(ai.Requests).Body, StringComparison.Ordinal);
        var half = await team.Ana.PostAsync(notes + "/questions", question);
        Assert.Equal((HttpStatusCode.Conflict, "ai_off"), (half.StatusCode, await ErrorCodeAsync(half)));
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, embeddings, Own(model: "own-embeddings")));

        ai.Requests.Clear();
        var answer = await JsonAsync(await team.Ana.PostAsync(notes + "/questions", question));
        Assert.Equal((true, "Water the plants"), (answer.GetProperty("found").GetBoolean(), answer.GetProperty("text").GetString()));
        Assert.Equal(["api.anthropic.com", "ai.example.org", "api.anthropic.com"], ai.Requests.Select(r => r.Host));

        // The second request brings back Claude's own answer unchanged, with its thinking, and what the tool said.
        using (var second = JsonDocument.Parse(ai.Requests.Last().Body))
        {
            var messages = second.RootElement.GetProperty("messages").EnumerateArray().ToList();
            Assert.Equal(["user", "assistant", "user"], messages.Select(m => m.GetProperty("role").GetString()));
            var own = messages[1].GetProperty("content").EnumerateArray().ToList();
            Assert.Equal(["thinking", "tool_use"], own.Select(b => b.GetProperty("type").GetString()));
            Assert.Equal("signature-1", own[0].GetProperty("signature").GetString());
            var result = Assert.Single(messages[2].GetProperty("content").EnumerateArray());
            Assert.Equal(("toolu_1", false), (result.GetProperty("tool_use_id").GetString(), result.GetProperty("is_error").GetBoolean()));
            Assert.StartsWith("[\"Water the plants\"", result.GetProperty("content").GetString(), StringComparison.Ordinal);
            Assert.Equal("object", second.RootElement.GetProperty("tools")[0].GetProperty("input_schema").GetProperty("type").GetString());
            Assert.Equal("json_schema", second.RootElement.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
            Assert.False(second.RootElement.TryGetProperty("tool_choice", out _));
        }

        // Counted apart, and stopped at the limit: the try, the question that got no further than the tool, and two requests for the last one.
        Assert.Equal((80, 20, 4), await UsageAsync(team.Ana, assistants));
        Assert.Equal((27, 0, 2), await UsageAsync(team.Ana, embeddings));
        Assert.Equal((0, 0, 0), await UsageAsync(team.Ana, team.Ai));
        ai.Tokens = (99_000, 1000);
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync(notes + "/questions", new { text = "Answer at once" }));
        Assert.Equal("ai_limit_reached", await ErrorCodeAsync(await team.Ana.PostAsync(notes + "/questions", question)));
        Assert.Equal(1, await WarnAsync(api));
        var warning = api.Emails.Sent[^1];
        Assert.Contains("has reached its monthly limit for AI assistants", warning.TextBody, StringComparison.Ordinal);
        Assert.Contains($"/organization?id={team.Organization}&tab=settings", warning.TextBody, StringComparison.Ordinal);

        // Without the module's permission there is nothing, and switched off is off.
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ben.PostAsync(notes + "/questions", question)).StatusCode);
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, assistants));
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ana.PostAsync(notes + "/questions", question)));

        object? Notes(string path, JsonElement body)
        {
            if (path.EndsWith("/embeddings", StringComparison.Ordinal))
            {
                // Two directions: about water, or not. The order in the answer does not matter.
                var data = body.GetProperty("input").EnumerateArray().Select((t, index) => new { index, embedding = t.GetString()!.Contains("ater", StringComparison.Ordinal) ? new[] { 3, 0.5 } : [0, 2] });
                return new { data = data.Reverse(), usage = new { prompt_tokens = body.GetProperty("input").GetArrayLength() == 1 ? 7 : 20 } };
            }

            var last = body.GetProperty("messages").EnumerateArray().Last().GetProperty("content");
            var text = last.ValueKind == JsonValueKind.String ? last.GetString()! : last[0].TryGetProperty("text", out var t) ? t.GetString()! : string.Empty;
            return text.StartsWith("Set ready", StringComparison.Ordinal) ? Claude(ai.Tokens, "end_turn", new { type = "text", text = """{"ready":true}""" })
                : text.StartsWith("Answer at once", StringComparison.Ordinal) ? Claude(ai.Tokens, "end_turn", new { type = "text", text = """{"found":false,"text":""}""" })
                : text.Length > 0 ? Claude(ai.Tokens, "tool_use", new { type = "thinking", thinking = "", signature = "signature-1" }, new { type = "tool_use", id = "toolu_1", name = "find_notes", input = new { text = "water" } })
                : Claude(ai.Tokens, "end_turn", new { type = "text", text = """{"found":true,"text":"Water the plants"}""" });
        }
    }

    [Fact]
    public async Task Answers_that_cannot_be_trusted_are_refused_and_wrong_calls_are_marked()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        object? next = null;
        var ai = new FakeAi { Script = (_, _) => next };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        var client = api.Services.GetRequiredService<IAiConversationClient>();
        var claude = AiService.Create(AiCapability.Assistants, AiProviderKinds.Anthropic, new Uri("https://api.anthropic.com"), "claude-opus-5-6", Key, true);
        var other = AiService.Create(AiCapability.Assistants, AiProviderKinds.OpenAiCompatible, new Uri("https://ai.example.org/v1"), "own-model", Key, true);
        var tool = new AiTool("find", "Finds something.", JsonElement.Parse("""{"type":"object","properties":{"text":{"type":"string"},"most":{"type":["integer","null"]}},"required":["text"],"additionalProperties":false}"""));
        var plain = new AiConversation("Be brief.", [AiMessage.User("Hello")], [tool], null);
        var formed = plain with { AnswerSchema = JsonElement.Parse(Form) };
        async Task<string?> CodeAsync(AiTextProvider provider, AiConversation conversation, object answer)
        {
            next = answer;
            return (await Record.ExceptionAsync(() => client.AskAsync(provider, conversation, Ct)) as AiException)?.Code;
        }

        // Cut off, refused, empty, or not of the form that was asked for. Calls of an answer that was cut off are never handed on.
        object Call(object input) => new { type = "tool_use", id = "toolu_1", name = "find", input };
        Assert.Equal("ai_response_invalid", await CodeAsync(claude, plain, Claude((1, 1), "max_tokens", Call(new { text = "x" }))));
        Assert.Equal("ai_response_invalid", await CodeAsync(claude, formed, Claude((1, 1), "schema_enforcement_failed", Call(new { text = "x" }))));
        Assert.Equal("ai_response_invalid", await CodeAsync(claude, plain, Claude((1, 1), "end_turn")));
        Assert.Equal("ai_declined", await CodeAsync(claude, plain, Claude((1, 1), "refusal", Call(new { text = "x" }))));
        Assert.Equal("ai_response_invalid", await CodeAsync(claude, formed, Claude((1, 1), "end_turn", new { type = "text", text = """{"found":"yes","text":""}""" })));
        Assert.Equal("ai_response_invalid", await CodeAsync(other, formed, OpenAi("stop", "Certainly! Here it is.")));
        Assert.Equal("ai_response_invalid", await CodeAsync(other, plain, OpenAi("length", "Hel")));
        Assert.Equal("ai_declined", await CodeAsync(other, plain, OpenAi("content_filter", "")));
        Assert.Equal("ai_response_invalid", await CodeAsync(other, plain, new { choices = Array.Empty<object>() }));

        next = OpenAi("stop", "```json\n{\"found\":true,\"text\":\"Yes\"}\n```");
        Assert.Equal("Yes", (await client.AskAsync(other, formed, Ct)).Answer!.Value.GetProperty("text").GetString());

        // Calls: what does not match the schema comes with the reason, for the model.
        next = OpenAi("tool_calls", null, ("a:1", "find", """{"text":"x","most":3}"""), ("b", "find", """{"most":"three"}"""), ("c", "find", "{\"text"), ("d", "delete_all", "{}"));
        var asked = await client.AskAsync(other, plain, Ct);
        Assert.Equal([null, "The input does not match the schema of the tool.", "The input is not a JSON object.", "There is no tool with this name."], asked.Message.Calls.Select(c => c.Problem));
        Assert.Null(asked.Message.State);
        using (var sent = JsonDocument.Parse(ai.Requests.Last().Body))
        {
            Assert.Equal("find", sent.RootElement.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        }

        // The conversation goes on: with the same provider, and with Claude, which accepts fewer characters in ids.
        var results = new AiMessage(AiRole.ToolResults, string.Empty, [], asked.Message.Calls.Select(c => new AiToolResult(c.Id, c.Problem ?? "Nothing", c.Problem is not null)).ToList(), null);
        var longer = plain with { Messages = [.. plain.Messages, asked.Message, results] };
        next = OpenAi("stop", "Nothing was found.");
        Assert.Equal("Nothing was found.", (await client.AskAsync(other, longer, Ct)).Message.Text);
        using (var sent = JsonDocument.Parse(ai.Requests.Last().Body))
        {
            var messages = sent.RootElement.GetProperty("messages").EnumerateArray().ToList();
            Assert.Equal(["system", "user", "assistant", "tool", "tool", "tool", "tool"], messages.Select(m => m.GetProperty("role").GetString()));
            Assert.Equal(("a:1", "Nothing"), (messages[3].GetProperty("tool_call_id").GetString(), messages[3].GetProperty("content").GetString()));
            Assert.StartsWith("Error: ", messages[4].GetProperty("content").GetString(), StringComparison.Ordinal);
        }

        next = Claude((1, 1), "end_turn", new { type = "thinking", thinking = "", signature = "s1" }, new { type = "text", text = "Nothing." });
        var reply = await client.AskAsync(claude, longer, Ct);
        Assert.Equal(["a_1", "b", "c", "d"], Content(2).Select(b => b.GetProperty("tool_use_id").GetString()));
        Assert.Equal(["a_1", "b", "c", "d"], Content(1).Select(b => b.GetProperty("id").GetString()));

        // Claude's thinking goes back only to the same model with the same key and beginning; Claude refuses it elsewhere.
        var more = longer with { Messages = [.. longer.Messages, reply.Message, AiMessage.User("Sure?")] };
        await client.AskAsync(claude, more, Ct);
        Assert.Equal(["thinking", "text"], Content(3).Select(b => b.GetProperty("type").GetString()));
        foreach (var (changedProvider, changed) in new[]
        {
            (claude with { Model = "claude-sonnet-5-6" }, more), (claude with { Key = "another-key" }, more), (claude, more with { Instructions = "Be long." }),
            (claude, more with { Tools = [] }), (claude, more with { Messages = [AiMessage.User("Hi"), .. more.Messages.Skip(1)] }),
        })
        {
            await client.AskAsync(changedProvider, changed, Ct);
            Assert.Equal(["text"], Content(3).Select(b => b.GetProperty("type").GetString()));
        }

        next = OpenAi("stop", "Yes.");
        await client.AskAsync(other, more, Ct);
        Assert.DoesNotContain("s1", ai.Requests.Last().Body, StringComparison.Ordinal);

        List<JsonElement> Content(int message)
        {
            using var sent = JsonDocument.Parse(ai.Requests.Last().Body);
            return sent.RootElement.GetProperty("messages")[message].GetProperty("content").Clone().EnumerateArray().ToList();
        }
    }

    [Fact]
    public async Task Search_by_meaning_gives_one_vector_for_each_text_or_none()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        object? next = null;
        var ai = new FakeAi { Script = (_, _) => next };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime(), new()
        {
            ["AI:OfferToOrganizations"] = "true", ["AI:Embeddings:Provider"] = "Ollama", ["AI:Embeddings:Endpoint"] = "http://ollama:11434/v1", ["AI:Embeddings:Model"] = "small",
        });
        using var team = await Team.OpenAsync(api);
        var embeddings = $"/api/v1/organizations/{team.Organization}/ai/embeddings";
        var on = await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, embeddings, new { source = "shared", monthlyTokenLimit = 5000 }));
        Assert.Equal(("shared", true), (on.GetProperty("source").GetString(), on.GetProperty("receiver").GetProperty("local").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await team.Ana.GetAsync($"/api/v1/organizations/{team.Organization}/ai/assistants"))).GetProperty("offered").ValueKind);

        await using var scope = api.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<AiService>();
        next = new { data = new[] { new { index = 1, embedding = new[] { 0, 2.0 } }, new { index = 0, embedding = new[] { 3.0, 4 } } } };
        var found = await service.EmbedAsync(team.Organization, ["one", "two"], Ct);
        Assert.Equal([0.6f, 0.8f], found.Vectors[0], (a, b) => Math.Abs(a - b) < 1e-6);
        Assert.Equal([0f, 1f], found.Vectors[1]);
        Assert.Equal((2, 0, 1), await UsageAsync(team.Ana, embeddings)); // Estimated: this server does not count.

        // Another number of dimensions is another space.
        next = new { data = new[] { new { index = 0, embedding = new[] { 1, 1, 1 } } } };
        Assert.NotEqual(found.Space, (await service.EmbedAsync(team.Organization, ["one"], Ct)).Space);

        foreach (var wrong in new object[]
        {
            new { data = new[] { new { index = 0, embedding = new[] { 1, 1 } } } }, // One for two texts.
            new { data = new[] { new { index = 0, embedding = new[] { 1, 1 } }, new { index = 0, embedding = new[] { 1, 1 } } } },
            new { data = new[] { new { index = 0, embedding = new[] { 1, 1 } }, new { index = 1, embedding = new[] { 1, 1, 1 } } } },
            new { data = new[] { new { index = 0, embedding = new[] { 1, 1 } }, new { index = 1, embedding = new[] { 0, 0 } } } },
            new { data = new[] { new { index = 0, embedding = new[] { 1, 1 } }, new { index = 2, embedding = new[] { 1, 1 } } } },
            new { error = "no" },
        })
        {
            next = wrong;
            Assert.Equal("ai_response_invalid", (await Assert.ThrowsAsync<DependencyUnavailableException>(() => service.EmbedAsync(team.Organization, ["one", "two"], Ct))).Code);
        }

        var requests = ai.Requests.Count;
        foreach (var texts in new[] { [], [" "], [new string('x', 8001)], Enumerable.Repeat("x", 65).ToArray() })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => service.EmbedAsync(team.Organization, texts, Ct));
        }

        Assert.Equal(requests, ai.Requests.Count);
    }

    private static async Task<(long, long, long)> UsageAsync(ApiSession owner, string address)
    {
        var month = (await JsonAsync(await owner.GetAsync(address))).GetProperty("usage")[0];
        return (month.GetProperty("inputTokens").GetInt64(), month.GetProperty("outputTokens").GetInt64(), month.GetProperty("requests").GetInt64());
    }

    private static object Claude((int Input, int Output) tokens, string reason, params object[] content) => new
    {
        id = "msg_1", type = "message", role = "assistant", model = "claude-opus-5-6", content, stop_reason = reason, usage = new { input_tokens = tokens.Input, output_tokens = tokens.Output },
    };

    private static object OpenAi(string reason, string? content, params (string Id, string Name, string Arguments)[] calls) => new
    {
        choices = new[]
        {
            new { finish_reason = reason, message = new { content, tool_calls = calls.Select(c => new { id = c.Id, type = "function", function = new { name = c.Name, arguments = c.Arguments } }) } },
        },
    };
}
