namespace Audorix.Ruentis.Domain.Recurring;

/// <summary>
/// Work that repeats (Phase 174, ADR-075): a message to a conversation, or a task of an installed module. One server at a time
/// runs it, with a lease; what happened is kept as <see cref="RecurringRun"/>.
/// </summary>
public sealed class RecurringTask
{
    /// <summary>The kind of a recurring message. Tasks of modules are <c>module.{id}.{name}</c>.</summary>
    public const string Message = "message";

    public const int KindMaxLength = 80;
    public const int CodeMaxLength = 64;
    public const int MaxMessagesPerUser = 20;
    public const int FailuresUntilPause = 3;

    private RecurringTask(Guid id, string kind, Guid groupKey)
    {
        Id = id;
        Kind = kind;
        GroupKey = groupKey;
        Data = string.Empty;
        MentionUserIds = string.Empty;
        Rule = null!;
    }

    public Guid Id { get; private set; }

    public string Kind { get; private set; }

    /// <summary>One task of a group runs at a time, so nobody holds up the others: the organization, or else the person or the task.</summary>
    public Guid GroupKey { get; private set; }

    /// <summary>Whose message it is. Null for tasks of modules.</summary>
    public Guid? UserId { get; private set; }

    public Guid? OrganizationId { get; private set; }

    public Guid? ConversationId { get; private set; }

    /// <summary>The text of the message, or what the module stored.</summary>
    public string Data { get; private set; }

    /// <summary>Comma-separated user ids mentioned by name.</summary>
    public string MentionUserIds { get; private set; }

    public RecurrenceRule Rule { get; private set; }

    /// <summary>Whether it still runs, once, when its time passed while the server was off. Otherwise only within an hour.</summary>
    public bool RunWhenMissed { get; private set; }

    public bool IsPaused { get; private set; }

    /// <summary>Why the server paused it. Null when a person did.</summary>
    public string? PauseCode { get; private set; }

    public long NextRunTicks { get; private set; }

    /// <summary>Failed runs since the last good one.</summary>
    public int Failures { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public long LeaseUntilTicks { get; private set; }

    public long CreatedTicks { get; private set; }

    public DateTimeOffset NextRunAtUtc => new(NextRunTicks, TimeSpan.Zero);

    public IReadOnlyList<Guid> MentionedUserIds => MentionUserIds.Length == 0 ? [] : MentionUserIds.Split(',').Select(Guid.Parse).ToList();

    public static RecurringTask ForMessage(Guid id, Guid userId, Guid conversationId, Guid? organizationId, string body, IEnumerable<Guid> mentionUserIds, RecurrenceRule rule, DateTimeOffset nowUtc)
    {
        var task = new RecurringTask(id, Message, organizationId ?? userId) { UserId = userId, ConversationId = conversationId, OrganizationId = organizationId, CreatedTicks = nowUtc.UtcTicks };
        task.Change(body, mentionUserIds, rule, nowUtc);
        return task;
    }

    public static RecurringTask ForModule(Guid id, string kind, Guid? organizationId, string data, bool runWhenMissed, RecurrenceRule rule, DateTimeOffset nowUtc)
    {
        var task = new RecurringTask(id, kind, organizationId ?? id) { OrganizationId = organizationId, RunWhenMissed = runWhenMissed, CreatedTicks = nowUtc.UtcTicks };
        task.Change(data, [], rule, nowUtc);
        return task;
    }

    /// <summary>What it does and when. A paused task stays paused.</summary>
    public void Change(string data, IEnumerable<Guid> mentionUserIds, RecurrenceRule rule, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(rule);
        Data = data;
        MentionUserIds = string.Join(',', mentionUserIds.Distinct().Take(100));
        Rule = rule;
        SetNext(nowUtc);
    }

    public void Pause()
    {
        IsPaused = true;
        PauseCode = null;
    }

    /// <summary>Goes on with the next time from now; nothing is made up for.</summary>
    public void Resume(DateTimeOffset nowUtc)
    {
        IsPaused = false;
        PauseCode = null;
        Failures = 0;
        SetNext(nowUtc);
    }

    private void SetNext(DateTimeOffset nowUtc) =>
        NextRunTicks = (Rule.NextAfter(nowUtc) ?? throw new DomainRuleException("time_zone_invalid", "This server does not know the time zone.")).UtcTicks;
}

public enum RecurringOutcome
{
    Done = 1,
    Failed = 2,

    /// <summary>Its time had passed too long ago, because the server was off.</summary>
    Skipped = 3,
}

/// <summary>One time that a task was due, and what happened. The newest <see cref="KeptPerTask"/> are kept.</summary>
public sealed class RecurringRun
{
    public const int KeptPerTask = 20;

    public RecurringRun(Guid id, Guid taskId, long dueTicks, long finishedTicks, RecurringOutcome outcome, string? code)
    {
        Id = id;
        TaskId = taskId;
        DueTicks = dueTicks;
        FinishedTicks = finishedTicks;
        Outcome = outcome;
        Code = code is { Length: > RecurringTask.CodeMaxLength } ? code[..RecurringTask.CodeMaxLength] : code;
    }

    public Guid Id { get; private set; }

    public Guid TaskId { get; private set; }

    public long DueTicks { get; private set; }

    public long FinishedTicks { get; private set; }

    public RecurringOutcome Outcome { get; private set; }

    public string? Code { get; private set; }
}
