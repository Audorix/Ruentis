using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>Replays a committed support case change to the staff inbox.</summary>
public interface ISupportRoutingNotifier
{
    /// <param name="startedWaiting">
    /// The change left the case open without an agent (Phase 141): when routing finds nobody
    /// connected, available agents who are not connected are alerted, once for each time it waits.
    /// </param>
    Task NotifySupportRoutingAsync(Guid conversationId, bool startedWaiting, CancellationToken cancellationToken);

    /// <summary>
    /// The case, while it still waits for an agent, and the available agents with room for it who
    /// are not connected and do not hear about its messages already; null when it no longer waits.
    /// </summary>
    Task<WaitingSupportCase?> FindWaitingSupportCaseAsync(Guid conversationId, CancellationToken cancellationToken);

    /// <summary>Routes every organization's waiting conversations (Phase 55 periodic sweep).</summary>
    Task RouteQueuedSupportAsync(CancellationToken cancellationToken);
}

/// <summary>A support case nobody has taken yet, and whom to tell about it (Phase 141).</summary>
public sealed record WaitingSupportCase(Conversation Conversation, IReadOnlyList<Guid> AgentIds);
