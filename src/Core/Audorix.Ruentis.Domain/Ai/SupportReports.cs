namespace Audorix.Ruentis.Domain.Ai;

/// <summary>
/// What a person's support cases of a period are about, found by AI on request (Phase 100, ADR-091). Only whoever asked can read it.
/// It names a topic for each case and no numbers: those are counted from the cases the person may see when they read it.
/// </summary>
public sealed class SupportReport
{
    public const int MaxDays = 90;

    /// <summary>The newest, in both periods together.</summary>
    public const int MaxCases = 500;

    /// <summary>Like a tag, because it can become one.</summary>
    public const int TopicMaxLength = Conversations.Conversation.SupportTagMaxLength;

    public const int AboutMaxLength = 200;

    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);

    private SupportReport(Guid id, Guid organizationId, Guid userId, int days, string language, string model, int cases, bool partial, long startedAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        Days = days;
        Language = language;
        Model = model;
        Cases = cases;
        Partial = partial;
        StartedAtTicks = startedAtTicks;
    }

    /// <summary>Also of its job.</summary>
    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The length of the period. The one before it, of the same length, is there to compare.</summary>
    public int Days { get; private set; }

    public string Language { get; private set; }

    public string Model { get; private set; }

    /// <summary>At the start. When one of them is gone, what was written about them together is not shown any more.</summary>
    public int Cases { get; private set; }

    /// <summary>There were more than <see cref="MaxCases"/>: the numbers cannot be compared with the period before.</summary>
    public bool Partial { get; private set; }

    public long StartedAtTicks { get; private set; }

    /// <summary>0 until every case has been looked at.</summary>
    public long FinishedAtTicks { get; private set; }

    /// <summary>Why it was given up.</summary>
    public string? ErrorCode { get; private set; }

    public static SupportReport Start(Guid id, Guid organizationId, Guid userId, int days, string language, string model, int cases, bool partial, DateTimeOffset now) =>
        new(id, organizationId, userId, days, language, model, cases, partial, now.UtcTicks);
}

/// <summary>One case of a report. Goes with the case when that is deleted.</summary>
public sealed class SupportReportCase
{
    private SupportReportCase(Guid reportId, Guid conversationId, int position, bool earlier)
    {
        ReportId = reportId;
        ConversationId = conversationId;
        Position = position;
        Earlier = earlier;
    }

    public Guid ReportId { get; private set; }

    public Guid ConversationId { get; private set; }

    public int Position { get; private set; }

    /// <summary>From the period before.</summary>
    public bool Earlier { get; private set; }

    public bool Sorted { get; private set; }

    /// <summary>Null while it is not sorted, and when the case has no text or fits nowhere.</summary>
    public string? Topic { get; private set; }

    public static SupportReportCase Of(Guid reportId, Guid conversationId, int position, bool earlier) => new(reportId, conversationId, position, earlier);
}

/// <summary>What people with a topic want, in one sentence written by AI.</summary>
public sealed class SupportReportTopic
{
    private SupportReportTopic(Guid reportId, string topic, string about)
    {
        ReportId = reportId;
        Topic = topic;
        About = about;
    }

    public Guid ReportId { get; private set; }

    public string Topic { get; private set; }

    public string About { get; private set; }

    public static SupportReportTopic Of(Guid reportId, string topic, string about) => new(reportId, topic, about);
}
