using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Application.Realtime;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Widgets;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Widgets;

/// <param name="Id">The module that brings it.</param>
/// <param name="Description">What it answers from and what is sent where, in the language of the request.</param>
public sealed record WebsiteAssistantInfo(string Id, string Name, string Description);

/// <param name="ExternalSubject">Who the visitor is for the website; null for an anonymous one.</param>
public sealed record WebsiteAssistantQuestion(
    Guid OrganizationId, Guid WidgetId, Guid ConversationId, string Language, bool IsTest, string? ExternalSubject, IReadOnlyList<VisitorDetail> Details,
    IReadOnlyList<WebsiteAssistantLine> Messages);

public sealed record WebsiteAssistantLine(bool FromVisitor, string Text);

/// <param name="Text">What to tell the visitor, or null.</param>
/// <param name="ToPeople">From now on people answer.</param>
public sealed record WebsiteAssistantReply(string? Text, bool ToPeople);

/// <summary>Assistants for the website chat (Phase 176, ADR-077). Ruentis has none of its own: optional modules bring them.</summary>
public interface IWebsiteAssistants
{
    /// <summary>Those that work on this server now.</summary>
    IReadOnlyList<WebsiteAssistantInfo> List();

    Task<WebsiteAssistantReply> AskAsync(string id, WebsiteAssistantQuestion question, CancellationToken cancellationToken);

    /// <summary>For the operator's log. <paramref name="problem"/> never contains what the visitor or the assistant wrote.</summary>
    void ReportFailure(string id, Guid conversationId, string problem, string? stack);
}

/// <summary>Messages that wait for an answer. A server claims one, answers, and finishes it.</summary>
public interface IAssistantTurnStore
{
    Task<AssistantTurn?> ClaimAsync(long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken);

    /// <summary>Done up to this message. If the visitor has written since, the rest waits for its turn.</summary>
    Task FinishAsync(Guid conversationId, Guid leaseToken, long sequence, CancellationToken cancellationToken);

    /// <summary>Not done: another server may take it at once.</summary>
    Task ReleaseAsync(Guid conversationId, Guid leaseToken, CancellationToken cancellationToken);
}

/// <summary>
/// Has the assistant answer a visitor. Whatever goes wrong, the visitor ends up with people: an error,
/// no answer in time, too many answers, a module that is gone or an assistant that was switched off.
/// </summary>
public sealed class WebsiteAssistantService(
    IConversationStore store, IWidgetStore widgets, IVisitorAccounts accounts, IWebsiteAssistants assistants, ConversationService conversations, MessagingService messaging,
    Ai.WebsiteAgentService agent, IRealtimePublisher publisher, IOptionsSnapshot<WidgetSettings> settings, IOptionsSnapshot<MessagingSettings> messages, TimeProvider time)
{
    /// <summary>So much of the conversation an assistant gets, newest messages last.</summary>
    public const int MaxMessages = 30;

    private static readonly TimeSpan TypingRefresh = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan TypingLifetime = TimeSpan.FromSeconds(6);

    public async Task AnswerAsync(AssistantTurn turn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(turn);
        if (await store.FindAsync(turn.ConversationId, cancellationToken).ConfigureAwait(false) is not
            { OrganizationId: { } organizationId, WidgetId: { } widgetId } conversation)
        {
            return;
        }

        // Phase 101: the organization's own AI assistant.
        if (conversation.SupervisedAssistantId is { } supervised)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var typing = conversation.AssistantUserId is null ? Task.CompletedTask : ShowTypingAsync(conversation.Id, supervised, limit.Token);
            try
            {
                await agent.RunAsync(conversation, turn, limit.CancelAsync, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await limit.CancelAsync().ConfigureAwait(false);
                await typing.ConfigureAwait(false);
            }

            return;
        }

        if (conversation.AssistantUserId is not { } assistant)
        {
            return; // People answer already.
        }

        var reply = new WebsiteAssistantReply(null, ToPeople: true);
        if (await widgets.FindAsync(widgetId, cancellationToken).ConfigureAwait(false) is { Enabled: true, AssistantModule: { } module }
            && assistants.List().Any(a => a.Id == module)
            && await store.CountMessagesOfAsync(conversation.Id, assistant, cancellationToken).ConfigureAwait(false) < settings.Value.AssistantAnswersPerConversation)
        {
            var visitor = await widgets.FindVisitorByUserAsync(conversation.CreatedByUserId, cancellationToken).ConfigureAwait(false);
            var history = (await conversations.GetHistoryAsync(assistant, conversation.Id, null, ConversationService.MaxPageSize, cancellationToken).ConfigureAwait(false)).Items
                .Select(i => i.Entry).Where(e => e is { IsMessage: true, IsDeleted: false } && e.Sequence <= turn.Sequence).TakeLast(MaxMessages).ToList();
            // A file or picture alone is nothing an assistant could answer.
            if (history.LastOrDefault(e => e.ActorUserId == conversation.CreatedByUserId) is { } newest && !string.IsNullOrWhiteSpace(newest.Body))
            {
                reply = await AskAsync(module, assistant, new WebsiteAssistantQuestion(
                    organizationId, widgetId, conversation.Id, await accounts.GetLanguageAsync(conversation.CreatedByUserId, cancellationToken).ConfigureAwait(false), conversation.IsTest,
                    visitor?.ExternalSubject, visitor?.Details ?? [],
                    history.Where(e => !string.IsNullOrWhiteSpace(e.Body)).Select(e => new WebsiteAssistantLine(e.ActorUserId == conversation.CreatedByUserId, e.Body!)).ToList()),
                    cancellationToken).ConfigureAwait(false);
            }
        }

        if (reply.Text is { } text)
        {
            try
            {
                // The same key when another server repeats the turn, so the visitor never gets two answers.
                await messaging.SendAsync(assistant, conversation.Id, $"assistant:{turn.Sequence}", text, null, cancellationToken).ConfigureAwait(false);
            }
            catch (ResourceNotFoundException)
            {
                return; // A person took over while it was thinking.
            }
            catch (ConflictException ex) when (ex.Code == "idempotency_conflict")
            {
                // It was answered before the other server stopped.
            }
        }

        if (reply.ToPeople)
        {
            await conversations.HandOverToPeopleAsync(conversation.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<WebsiteAssistantReply> AskAsync(string module, Guid assistant, WebsiteAssistantQuestion question, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var typing = ShowTypingAsync(question.ConversationId, assistant, limit.Token);
        try
        {
            // Also when the module does not listen to the token.
            var reply = await assistants.AskAsync(module, question, limit.Token).WaitAsync(settings.Value.AssistantTimeLimit, time, cancellationToken).ConfigureAwait(false);
            var text = reply.Text?.Trim();
            if (text?.Length > messages.Value.MaxLength)
            {
                assistants.ReportFailure(module, question.ConversationId, $"the answer has {text.Length} characters, {messages.Value.MaxLength} are allowed", null);
                return new WebsiteAssistantReply(null, ToPeople: true);
            }

            return string.IsNullOrEmpty(text) ? new WebsiteAssistantReply(null, ToPeople: true) : reply with { Text = text };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            // Without the message of the exception: it could repeat what the visitor wrote.
            assistants.ReportFailure(module, question.ConversationId, ex is TimeoutException ? "no answer in time" : ex.GetType().Name, ex.StackTrace);
            return new WebsiteAssistantReply(null, ToPeople: true);
        }
        finally
        {
            await limit.CancelAsync().ConfigureAwait(false);
            await typing.ConfigureAwait(false);
        }
    }

    private async Task ShowTypingAsync(Guid conversationId, Guid assistant, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await publisher.PublishToConversationAsync(conversationId, new TypingStatusChanged(conversationId, assistant, true, time.GetUtcNow() + TypingLifetime), cancellationToken).ConfigureAwait(false);
                await Task.Delay(TypingRefresh, time, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Only a sign that something happens; without it the answer comes all the same.
        }

        try
        {
            await publisher.PublishToConversationAsync(conversationId, new TypingStatusChanged(conversationId, assistant, false, null), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // As above.
        }
    }
}
