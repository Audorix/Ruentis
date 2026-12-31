namespace Audorix.Ruentis.Contracts.V1.Recurring;

/// <summary>When it repeats, always in the named time zone.</summary>
/// <param name="Frequency"><c>daily</c>, <c>weekly</c> or <c>monthly</c>.</param>
/// <param name="Weekdays">For <c>weekly</c>: <c>monday</c> to <c>sunday</c>.</param>
/// <param name="DayOfMonth">For <c>monthly</c>: 1 to 31. Shorter months use their last day.</param>
/// <param name="Time">Hours and minutes, for example <c>09:00</c>.</param>
/// <param name="TimeZone">For example <c>Europe/Madrid</c>.</param>
public sealed record RecurrenceSchedule(string Frequency, IReadOnlyList<string>? Weekdays, int? DayOfMonth, string Time, string TimeZone);

public sealed record CreateRecurringMessageRequest(string? Body, RecurrenceSchedule Schedule, IReadOnlyList<Guid>? MentionUserIds = null);

public sealed record UpdateRecurringMessageRequest(string? Body, RecurrenceSchedule Schedule);

/// <param name="Status"><c>active</c> or <c>paused</c>.</param>
/// <param name="PauseCode">The error for which the server paused it; null when you did.</param>
/// <param name="NextRunAtUtc">Null while it is paused.</param>
public sealed record RecurringMessageResponse(
    Guid Id, Guid ConversationId, string? ConversationType, string? ConversationTitle, string Body, RecurrenceSchedule Schedule,
    string Status, string? PauseCode, DateTimeOffset? NextRunAtUtc, RecurringRunResponse? LastRun);

/// <param name="Outcome"><c>done</c>, <c>failed</c>, or <c>skipped</c> when the server was off at that time.</param>
public sealed record RecurringRunResponse(DateTimeOffset DueAtUtc, DateTimeOffset FinishedAtUtc, string Outcome, string? Code);
