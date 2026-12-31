using System.Globalization;
using System.Text.Json;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Infrastructure.AI;

namespace Audorix.Ruentis.UnitTests;

/// <summary>What the server checks before a conversation goes to a provider, and in what comes back (Phase 175).</summary>
public sealed class AiConversationTests
{
    [Theory]
    [InlineData("""{"type":"object","properties":{},"additionalProperties":false}""", true, true)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"additionalProperties":false}""", true, false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"required":["a","b"],"additionalProperties":false}""", false, false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"required":["a","a"],"additionalProperties":false}""", true, true)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}}}""", false, false)]
    [InlineData("""{"type":"object","properties":{},"additionalProperties":true}""", false, false)]
    [InlineData("""{"type":"string"}""", false, false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string","nullable":true}},"required":["a"],"additionalProperties":false}""", false, false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"text"}},"required":["a"],"additionalProperties":false}""", false, false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"array"}},"required":["a"],"additionalProperties":false}""", false, false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":["array","null"],"items":{"type":"object"}}},"required":["a"],"additionalProperties":false}""", false, false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string","enum":[]}},"required":["a"],"additionalProperties":false}""", false, false)]
    [InlineData("""{"type":"object","properties":{"a":true},"required":["a"],"additionalProperties":false}""", false, false)]
    [InlineData("[]", false, false)]
    public void Schemas_use_only_what_providers_have_in_common(string schema, bool forAnswer, bool valid)
    {
        var json = JsonElement.Parse(schema);
        Assert.Equal(valid && forAnswer, AiSchema.FindMistake(json, allRequired: true) is null);
        if (valid)
        {
            Assert.Null(AiSchema.FindMistake(json, allRequired: false));
        }
        else if (!forAnswer)
        {
            Assert.NotNull(AiSchema.FindMistake(json, allRequired: false));
        }
    }

    [Theory]
    [InlineData("""{"kind":"a","count":1}""", true)]
    [InlineData("""{"kind":null,"count":1.0,"tags":["x"]}""", true)]
    [InlineData("""{"kind":"a","count":1.5}""", false)]
    [InlineData("""{"kind":"c","count":1}""", false)]
    [InlineData("""{"count":1}""", false)]
    [InlineData("""{"kind":"a","count":1,"more":2}""", false)]
    [InlineData("""{"kind":"a","count":1,"tags":["x",2]}""", false)]
    [InlineData("""{"kind":"a","count":"1"}""", false)]
    [InlineData("[]", false)]
    public void Values_are_checked_against_the_schema(string value, bool matches)
    {
        var schema = JsonElement.Parse("""
            {"type":"object","properties":{"kind":{"type":["string","null"],"enum":["a","b",null]},"count":{"type":"integer"},"tags":{"type":"array","items":{"type":"string"}}},
             "required":["kind","count"],"additionalProperties":false}
            """);
        Assert.Null(AiSchema.FindMistake(schema, allRequired: false));
        Assert.Equal(matches, AiSchema.Matches(schema, JsonElement.Parse(value)));
    }

    [Fact]
    public void A_conversation_has_an_order_and_a_result_for_each_call()
    {
        var call = new AiMessage(AiRole.Assistant, "", [new("1", "find", JsonElement.Parse("{}"), null), new("2", "find", JsonElement.Parse("{}"), null)], [], null);
        AiMessage Results(params string[] ids) => new(AiRole.ToolResults, "", [], ids.Select(id => new AiToolResult(id, "", false)).ToList(), null);
        var (hello, answer) = (AiMessage.User("Hello"), new AiMessage(AiRole.Assistant, "Hi", [], [], null));
        string? Mistake(params AiMessage[] messages) => new AiConversation("Be brief.", messages, [], null).FindMistake();

        Assert.Null(AiConversation.Probe.FindMistake());
        Assert.Null(Mistake(hello));
        Assert.Null(Mistake(hello, hello, answer, hello)); // Several people can write.
        Assert.Null(Mistake(hello, call, Results("2", "1"), hello));
        foreach (var wrong in new AiMessage[][]
        {
            [], [answer], [hello, answer], [answer, hello], [AiMessage.User(" ")], [hello, call, hello], [hello, call, Results("1")], [hello, call, Results("1", "2", "3")],
            [hello, call, Results("1", "1")], [hello, Results("1")], [Results()], [hello, answer, Results()], [hello with { Text = new string('x', AiConversation.MaxLength) }],
        })
        {
            Assert.NotNull(Mistake(wrong));
        }

        var tool = new AiTool("find", "Finds.", JsonElement.Parse("""{"type":"object","properties":{},"additionalProperties":false}"""));
        string? With(params AiTool[] tools) => new AiConversation("Be brief.", [hello], tools, null).FindMistake();
        Assert.Null(With(tool, tool with { Name = "find-2" }));
        Assert.NotNull(With(tool, tool));
        Assert.NotNull(With(tool with { Name = "find it" }));
        Assert.NotNull(With(tool with { Description = "" }));
        Assert.NotNull(With(tool with { InputSchema = JsonElement.Parse("{}") }));
        Assert.NotNull(new AiConversation(" ", [hello], [], null).FindMistake());
    }

    [Theory]
    [InlineData("None", "", "", "", true, true)]
    [InlineData("Anthropic", "", "claude-opus-5-6", "key", true, false)]
    [InlineData("Anthropic", "", "claude-opus-5-6", "", false, false)]
    [InlineData("Ollama", "http://ollama:11434/v1", "small", "", true, true)]
    [InlineData("OpenAICompatible", "https://ai.example.org/v1", "", "key", false, false)]
    [InlineData("OpenAICompatible", "ai.example.org", "small", "key", false, false)]
    [InlineData("Other", "https://ai.example.org/v1", "small", "key", false, false)]
    public void The_installations_providers_are_checked(string provider, string endpoint, string model, string key, bool assistants, bool embeddings)
    {
        Assert.Equal(assistants, new AiProviderOptionsValidator<AiAssistantOptions>().Validate(null, new() { Provider = provider, Endpoint = endpoint, Model = model, ApiKey = key }).Succeeded);
        Assert.Equal(embeddings, new AiProviderOptionsValidator<AiEmbeddingOptions>().Validate(null, new() { Provider = provider, Endpoint = endpoint, Model = model, ApiKey = key }).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("es")]
    public void Limit_emails_have_a_text_for_everything_ai_is_used_for(string language)
    {
        var texts = new System.Resources.ResourceManager("Audorix.Ruentis.Application.Resources.Email.AccountEmails", typeof(AiService).Assembly)
            .GetResourceSet(CultureInfo.GetCultureInfo(language), createIfNotExists: true, tryParents: false)!;
        foreach (var capability in Enum.GetValues<AiCapability>())
        {
            var name = capability == AiCapability.Translation ? "Ai" : "Ai" + capability;
            Assert.Contains("{0}", texts.GetString(name + "NearBody"), StringComparison.Ordinal);
            Assert.Contains("{0}", texts.GetString(name + "ReachedBody"), StringComparison.Ordinal);
        }
    }
}
