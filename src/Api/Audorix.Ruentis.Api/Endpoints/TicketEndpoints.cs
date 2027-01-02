using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Tickets;
using Audorix.Ruentis.Contracts.V1.Tickets;
using Audorix.Ruentis.Domain.Tickets;

namespace Audorix.Ruentis.Api.Endpoints;

/// <summary>Phase 86: the organization's ticketing system, and the ticket of a support case.</summary>
internal static class TicketEndpoints
{
    private static readonly (string Name, TicketFields Field)[] FieldNames =
        [("priority", TicketFields.Priority), ("tags", TicketFields.Tags), ("customerName", TicketFields.CustomerName), ("customerEmail", TicketFields.CustomerEmail)];

    public static RouteGroupBuilder MapTicketEndpoints(this RouteGroupBuilder v1)
    {
        var system = v1.MapGroup("/organizations/{organizationId:guid}/ticket-system").RequireAuthorization().WithTags("Tickets");
        system.MapGet("", async (Guid organizationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToSystem(await service.GetConnectionAsync(http.User.RequireUserId(), organizationId, ct))))
            .WithSummary("The connection to the ticketing system, without the client secret (owners and administrators).");
        system.MapPut("", async (Guid organizationId, SetTicketSystemRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToSystem(await service.SetConnectionAsync(
                http.User.RequireUserId(), organizationId, request.Account, request.ClientId, request.ClientSecret, ReadFields(request.Fields), ct))))
            .WithSummary("Checks and saves the connection, and what may be sent (owners and administrators).");
        system.MapDelete("", async (Guid organizationId, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            await service.RemoveConnectionAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes the connection. Links to tickets stay, with the status read last.");

        var ticket = v1.MapGroup("/support/conversations/{conversationId:guid}/ticket").RequireAuthorization().WithTags("Tickets");
        ticket.MapGet("", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.GetAsync(http.User.RequireUserId(), conversationId, ct))))
            .WithSummary("The case's ticket, and whether the caller can create or link one.");
        ticket.MapGet("/draft", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            var draft = await service.DraftAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new TicketDraftResponse(draft.Subject, draft.Summary, draft.Fields.Select(f => new TicketFieldResponse(f.Key, f.Value)).ToList()));
        }).WithSummary("What a new ticket would contain, to check and edit. Notes and the conversation are never included.");
        ticket.MapPost("", async (Guid conversationId, CreateTicketRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.CreateAsync(http.User.RequireUserId(), conversationId, request.Subject, request.Category, request.Summary, ct))))
            .WithSummary("Creates the case's ticket. While the ticketing system cannot be reached it stays in the state creating and is tried again. 409 ticket_exists when there is one.");
        ticket.MapPost("/suggestion", async (Guid conversationId, SuggestTicketRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            var draft = await service.SuggestAsync(http.User.RequireUserId(), conversationId, request.Language, ct);
            return TypedResults.Ok(new TicketSuggestionResponse(draft.Subject.Length > 0 ? draft.Subject : null, draft.Category.Length > 0 ? draft.Category : null, draft.Text, draft.Partial));
        }).WithSummary("Lets AI draft the case's ticket, or an update when it has one. Nothing is saved, and the ticketing system gets nothing. 409 ai_off when no owner allowed it.");
        ticket.MapPost("/update", async (Guid conversationId, UpdateTicketRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.UpdateAsync(http.User.RequireUserId(), conversationId, request.Text, ct))))
            .WithSummary("Adds an internal comment to the ticket. While the ticketing system cannot be reached it is kept and tried again. 409 ticket_update_exists when one is on its way.");
        ticket.MapPost("/update/retry", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.RetryUpdateAsync(http.User.RequireUserId(), conversationId, ct))))
            .WithSummary("Tries at once to send an update that is not confirmed. It is not added twice.");
        ticket.MapDelete("/update", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            await service.DiscardUpdateAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Discards an update that is not confirmed.");
        v1.MapGet("/organizations/{organizationId:guid}/support/ticket-actions", async (Guid organizationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListActionsAsync(http.User.RequireUserId(), organizationId, ct)).Select(a => new TicketActionResponse(
                a.ConversationId, a.CaseNumber, a.IsUpdate ? "update" : "create", a.ApprovedBy, Time(a.ApprovedAtTicks)!.Value, a.ErrorCode, Time(a.NextAttemptTicks))).ToList()))
            .RequireAuthorization().WithTags("Tickets").WithSummary("Tickets and updates that were approved and have not arrived yet, in the cases the caller can read.");
        ticket.MapPut("", async (Guid conversationId, LinkTicketRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.LinkAsync(http.User.RequireUserId(), conversationId, request.Reference, ct))))
            .WithSummary("Links an existing ticket by its number or address.");
        ticket.MapPost("/retry", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.RetryAsync(http.User.RequireUserId(), conversationId, ct))))
            .WithSummary("Tries at once to create a ticket whose request got no answer. No second ticket is created.");
        ticket.MapDelete("", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            await service.UnlinkAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes the link. The ticket itself does not change.");
        return v1;
    }

    private static TicketFields ReadFields(IReadOnlyList<string>? names)
    {
        var fields = TicketFields.None;
        foreach (var name in names ?? [])
        {
            fields |= FieldNames.FirstOrDefault(f => f.Name == name) is { Field: not TicketFields.None } known
                ? known.Field : throw new RequestValidationException("fields", "value_invalid");
        }

        return fields;
    }

    private static TicketSystemResponse ToSystem(TicketConnection? c) => new(c?.Provider ?? TicketConnection.Zendesk, c?.Account, c?.ClientId,
        FieldNames.Where(f => c?.Fields.HasFlag(f.Field) == true).Select(f => f.Name).ToList(), c?.ErrorCode);

    private static CaseTicketResponse ToCase(CaseTicketView view) => new(view.Available, view.CanManage, view.Provider, view.Ticket is not { } t ? null
        : new ExternalTicketResponse(t.State == ExternalTicketState.Linked ? "linked" : "creating", t.TicketId, view.Address?.AbsoluteUri, t.Status, view.Current, Time(t.CheckedAtTicks), t.ErrorCode,
            t.State == ExternalTicketState.Creating ? Time(t.NextAttemptTicks) : null, view.ApprovedBy, Time(t.UpdateSentAtTicks)),
        view.CanUpdate, view.Update is not { } u ? null : new TicketUpdateResponse(view.UpdateApprovedBy, Time(u.CreatedAtTicks)!.Value, u.ErrorCode, Time(u.NextAttemptTicks)));

    /// <summary>Null also for "never".</summary>
    private static DateTimeOffset? Time(long? ticks) => ticks is { } t && t <= DateTimeOffset.MaxValue.UtcTicks ? new DateTimeOffset(t, TimeSpan.Zero) : null;
}
