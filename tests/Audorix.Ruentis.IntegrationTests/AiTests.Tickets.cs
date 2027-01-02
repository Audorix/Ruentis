using System.Net;
using System.Text.Json;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 103: AI drafts a ticket, and only an agent sends it. Both outside services are simulated.</summary>
public sealed partial class AiTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Ticket_drafts_are_sent_to_nobody_until_an_agent_approves(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Script = (_, body) => DraftedTicket(body, new { subject = "Parcel\r\nlate", category = "Shipping", text = " Parcel 12 is late. " }) };
        using var zendesk = new TicketTests.FakeZendesk();
        await using var api = await StartAiAsync(db, ai, new AdjustableTime(), also: services =>
        {
            services.Remove(services.Single(s => s.ImplementationType?.Name == "TicketWorker"));
            services.AddHttpClient("zendesk").ConfigurePrimaryHttpMessageHandler(() => new Unowned(zendesk));
        });
        using var team = await Team.OpenAsync(api);
        var ana = team.Ana;
        using var visitor = await VisitorAsync(api, await SupportWidgetAsync(team));
        var chat = await WriteAsync(visitor, "Where is parcel 12?");
        var ticket = $"/api/v1/support/conversations/{chat}/ticket";
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/support/conversations/{chat}/notes", new { body = "Supplier is bankrupt" }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{chat}/tags", new { tags = new[] { "shipping" } }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, Assistants(team), Own()));
        ai.Requests.Clear();

        // It needs the connection, the owner's decision, and the right to answer the case.
        Assert.Equal("ticket_system_missing", await ErrorCodeAsync(await SuggestAsync()));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{team.Organization}/ticket-system",
            new { account = "acme", clientId = "ruentis", clientSecret = "zendesk-client-secret", fields = Array.Empty<string>() }));
        Assert.Equal("ai_off", await ErrorCodeAsync(await SuggestAsync()));
        await AllowHelpAsync(team, true);
        ai.Requests.Clear();
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ben.PostAsync(ticket + "/suggestion", new { language = "en" })).StatusCode);
        Assert.Empty(ai.Requests);
        var writes = zendesk.Requests.Count;

        // The draft is made without internal notes, and Zendesk hears nothing of it.
        var draft = await JsonAsync(await SuggestAsync("es"));
        Assert.Equal(("Parcel late", "Shipping", "Parcel 12 is late."),
            (draft.GetProperty("subject").GetString(), draft.GetProperty("category").GetString(), draft.GetProperty("summary").GetString()));
        var (instructions, text) = LastAsked(ai);
        Assert.Contains("Spanish", instructions, StringComparison.Ordinal);
        Assert.Contains("Where is parcel 12?", text, StringComparison.Ordinal);
        Assert.Contains("shipping", text, StringComparison.Ordinal);
        Assert.DoesNotContain("bankrupt", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ticketKnowsUntil", text, StringComparison.Ordinal);
        Assert.Equal(writes, zendesk.Requests.Count);
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await ana.GetAsync(ticket))).GetProperty("ticket").ValueKind);

        // With a ticket, the draft is an update: only what is new.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(ticket, new { subject = "Parcel late", category = "Shipping", summary = "Parcel 12 is late." }));
        draft = await JsonAsync(await SuggestAsync());
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("subject").ValueKind);
        Assert.Contains("ticketKnowsUntil", LastAsked(ai).Text, StringComparison.Ordinal);
        Assert.Empty(zendesk.Comments);

        // Without AI, tickets still work by hand.
        ai.Failure = HttpStatusCode.ServiceUnavailable;
        Assert.NotEqual(HttpStatusCode.OK, (await SuggestAsync()).StatusCode);
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(ticket + "/update", new { text = "By hand" }));
        Assert.Single(zendesk.Comments);

        Task<HttpResponseMessage> SuggestAsync(string language = "en") => ana.PostAsync(ticket + "/suggestion", new { language });
    }

    private static object DraftedTicket(JsonElement body, object answer)
    {
        var content = body.GetRawText().Contains("Set ready", StringComparison.Ordinal) ? """{"ready":true}""" : JsonSerializer.Serialize(answer);
        return new { choices = new[] { new { finish_reason = "stop", message = new { content } } }, usage = new { prompt_tokens = 50, completion_tokens = 20 } };
    }
}
