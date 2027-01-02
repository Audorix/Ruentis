using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Tickets;

namespace Audorix.Ruentis.Application.Tickets;

/// <summary>Something an agent approved that the ticketing system has not confirmed yet (Phase 103).</summary>
/// <param name="IsUpdate">Of a ticket that exists; otherwise the ticket is still to be created.</param>
/// <param name="ErrorCode">Null while an attempt is running.</param>
/// <param name="NextAttemptTicks">Null when there is none: a person has to decide.</param>
public sealed record TicketActionView(Guid ConversationId, long? CaseNumber, bool IsUpdate, string? ApprovedBy, long ApprovedAtTicks, string? ErrorCode, long? NextAttemptTicks);

/// <summary>Phase 103, ADR-093: drafts by AI, updates of an existing ticket, and what is still on its way.</summary>
public sealed partial class TicketService
{
    public const int CategoryMaxLength = 60;
    private const int MaxListedActions = 100;

    /// <summary>A draft for the case's ticket, or for an update when there is one. Nothing is saved or sent by asking for it.</summary>
    public async Task<SupportTicketDraft> SuggestAsync(Guid userId, Guid conversationId, string? language, CancellationToken cancellationToken)
    {
        var (supportCase, _) = await RequireUsableAsync(userId, conversationId, cancellationToken, ticketAllowed: true).ConfigureAwait(false);
        var ticket = await store.FindTicketAsync(conversationId, cancellationToken).ConfigureAwait(false);
        if (ticket is { CanBeUpdated: false })
        {
            throw new ConflictException(ticket.State == ExternalTicketState.Linked ? "ticket_closed" : "ticket_exists");
        }

        var since = ticket is null ? (DateTimeOffset?)null : new DateTimeOffset(ticket.UpdateSentAtTicks ?? ticket.CreatedAtTicks, TimeSpan.Zero);
        var draft = await help.DraftTicketAsync(supportCase, language, since, cancellationToken).ConfigureAwait(false);
        return draft with { Subject = Cut(OneLine(draft.Subject), ExternalTicket.SubjectMaxLength), Category = Cut(OneLine(draft.Category), CategoryMaxLength) };
    }

    /// <summary>
    /// Adds a text to the case's ticket, for the people who work on it. As with creating, a refusal leaves nothing behind, and
    /// while the ticketing system cannot be reached the update is kept and repeated.
    /// </summary>
    public async Task<CaseTicketView> UpdateAsync(Guid userId, Guid conversationId, string? entered, CancellationToken cancellationToken)
    {
        var (supportCase, connection) = await RequireUsableAsync(userId, conversationId, cancellationToken, ticketAllowed: true).ConfigureAwait(false);
        var ticket = await RequireUpdatableAsync(conversationId, connection, cancellationToken).ConfigureAwait(false);
        var text = ReadText(entered, "text");
        var access = Access(connection) ?? throw new ConflictException(TicketErrors.SignIn);
        var now = time.GetUtcNow();
        var requestId = Guid.CreateVersion7(now);
        var payload = Provider(connection.Provider).WriteUpdate(
            requestId, $"{text}\n\n{Source(supportCase, await NameAsync(userId, cancellationToken).ConfigureAwait(false))}");
        var update = TicketUpdate.Request(requestId, conversationId, payload, userId, now, AttemptTime);
        store.Add(update);
        await SaveAsync("ticket_update_exists", cancellationToken).ConfigureAwait(false);

        // From here on it does not end with the browser's request: the outcome has to be recorded.
        try
        {
            await SendUpdateAsync(access, ticket, update, repeated: false).ConfigureAwait(false);
        }
        catch (TicketException ex) when (!ex.IsTemporary)
        {
            await store.RemoveUpdateAsync(conversationId, requestId, CancellationToken.None).ConfigureAwait(false);
            throw Refused(ex);
        }
        catch (TicketException ex)
        {
            await store.FailUpdateAsync(update, ex.Code, (time.GetUtcNow() + RetryDelay(1)).UtcTicks, CancellationToken.None).ConfigureAwait(false);
        }

        await conversations.NotifyCaseChangedAsync(conversationId, CancellationToken.None).ConfigureAwait(false);
        return await GetAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Tries at once to send an update that is not confirmed.</summary>
    public async Task<CaseTicketView> RetryUpdateAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        await RequireUsableAsync(userId, conversationId, cancellationToken, ticketAllowed: true).ConfigureAwait(false);
        await AttemptUpdateAsync(conversationId, byHand: true).ConfigureAwait(false);
        return await GetAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Makes no more attempts. An update that arrived without an answer stays in the ticket.</summary>
    public async Task DiscardUpdateAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (supportCase, _) = await conversations.RequireCaseAsync(userId, conversationId, requireManage: true, cancellationToken).ConfigureAwait(false);
        var ticket = await store.FindTicketAsync(conversationId, cancellationToken).ConfigureAwait(false);
        if (await store.FindUpdateAsync(conversationId, cancellationToken).ConfigureAwait(false) is { } update
            && await store.RemoveUpdateAsync(conversationId, update.RequestId, cancellationToken).ConfigureAwait(false))
        {
            await RecordAsync(AuditActions.TicketUpdateDiscarded, userId, supportCase.OrganizationId!.Value, conversationId, ticket?.TicketId, cancellationToken).ConfigureAwait(false);
            await conversations.NotifyCaseChangedAsync(conversationId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>What was approved and has not arrived yet, in the cases the person may read.</summary>
    public async Task<IReadOnlyList<TicketActionView>> ListActionsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (tickets, updates) = await store.ListUnconfirmedAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var cases = await conversations.FindReadableCasesAsync(
            userId, organizationId, tickets.Select(t => t.ConversationId).Concat(updates.Select(u => u.ConversationId)).ToHashSet(), cancellationToken).ConfigureAwait(false);
        var found = tickets.Select(t => (Case: t.ConversationId, IsUpdate: false, t.CreatedByUserId, t.CreatedAtTicks, t.ErrorCode, t.NextAttemptTicks))
            .Concat(updates.Select(u => (Case: u.ConversationId, IsUpdate: true, u.CreatedByUserId, u.CreatedAtTicks, u.ErrorCode, u.NextAttemptTicks)))
            .Where(a => cases.ContainsKey(a.Case)).OrderBy(a => a.CreatedAtTicks).Take(MaxListedActions).ToList();
        var names = await directory.GetSummariesAsync(found.Select(a => a.CreatedByUserId).Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        return found.Select(a => new TicketActionView(a.Case, cases[a.Case], a.IsUpdate, names.GetValueOrDefault(a.CreatedByUserId)?.DisplayName, a.CreatedAtTicks,
            a.ErrorCode, a.NextAttemptTicks == long.MaxValue ? null : a.NextAttemptTicks)).ToList();
    }

    private async Task<ExternalTicket> RequireUpdatableAsync(Guid conversationId, TicketConnection connection, CancellationToken cancellationToken)
    {
        var ticket = await store.FindTicketAsync(conversationId, cancellationToken).ConfigureAwait(false);
        return ticket is not { State: ExternalTicketState.Linked } ? throw new ConflictException("ticket_missing")
            : !IsFor(connection, ticket) ? throw new ConflictException(TicketErrors.Changed)
            : !ticket.CanBeUpdated ? throw new ConflictException("ticket_closed")
            : await store.FindUpdateAsync(conversationId, cancellationToken).ConfigureAwait(false) is not null ? throw new ConflictException("ticket_update_exists")
            : ticket;
    }

    private async Task AttemptUpdateAsync(Guid conversationId, bool byHand)
    {
        var now = time.GetUtcNow();
        if (!await store.ClaimUpdateAsync(conversationId, byHand, now.UtcTicks, (now + AttemptTime).UtcTicks, CancellationToken.None).ConfigureAwait(false)
            || await store.FindUpdateAsync(conversationId, CancellationToken.None).ConfigureAwait(false) is not { } update
            || await store.FindTicketAsync(conversationId, CancellationToken.None).ConfigureAwait(false) is not { } ticket)
        {
            return;
        }

        try
        {
            var connection = await store.FindConnectionAsync(ticket.OrganizationId, CancellationToken.None).ConfigureAwait(false);
            if (!IsFor(connection, ticket))
            {
                throw new TicketException(TicketErrors.Changed);
            }

            await SendUpdateAsync(Access(connection!) ?? throw new TicketException(TicketErrors.SignIn), ticket, update, repeated: true).ConfigureAwait(false);
        }
        catch (TicketException ex)
        {
            now = time.GetUtcNow();
            var again = ex.IsTemporary && now.UtcTicks < update.CreatedAtTicks + GiveUpAfter.Ticks;
            await store.FailUpdateAsync(update, ex.Code, again ? (now + RetryDelay(update.Attempts)).UtcTicks : long.MaxValue, CancellationToken.None).ConfigureAwait(false);
        }

        await conversations.NotifyCaseChangedAsync(conversationId, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task SendUpdateAsync(TicketAccess access, ExternalTicket ticket, TicketUpdate update, bool repeated)
    {
        var provider = Provider(ticket.Provider);
        // Nobody recognizes a repeated update for us, so an earlier success is looked for first.
        var state = repeated && await provider.HasUpdateAsync(access, ticket.TicketId!, update.RequestId, CancellationToken.None).ConfigureAwait(false)
            ? await provider.GetAsync(access, ticket.TicketId!, CancellationToken.None).ConfigureAwait(false) ?? new TicketState(ticket.TicketId!, ExternalTicket.Missing)
            : await provider.UpdateAsync(access, ticket.TicketId!, update.Payload, CancellationToken.None).ConfigureAwait(false) ?? throw new TicketException(TicketErrors.Rejected);
        await store.ConfirmUpdateAsync(update, state.Status, time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await RecordAsync(AuditActions.TicketUpdated, update.CreatedByUserId, ticket.OrganizationId, update.ConversationId, ticket.TicketId, CancellationToken.None).ConfigureAwait(false);
    }
}
