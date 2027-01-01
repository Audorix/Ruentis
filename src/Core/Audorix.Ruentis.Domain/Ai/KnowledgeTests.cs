using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Domain.Ai;

/// <summary>A question to measure answers from approved knowledge with, and what a good answer says (Phase 99, ADR-090).</summary>
public sealed class KnowledgeTestQuestion
{
    public const int QuestionMaxLength = 1000;
    public const int ExpectedMaxLength = 2000;
    public const int MaxPerOrganization = 50;

    private KnowledgeTestQuestion(Guid id, Guid organizationId, string question, string? expected, long addedAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        Question = question;
        Expected = expected;
        AddedAtTicks = addedAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>As a customer would ask it.</summary>
    public string Question { get; private set; }

    /// <summary>What the answer has to say. Null: the knowledge has no answer, and saying so is right.</summary>
    public string? Expected { get; private set; }

    public long AddedAtTicks { get; private set; }

    public static KnowledgeTestQuestion Create(Guid id, Guid organizationId, string? question, string? expected, DateTimeOffset now) =>
        new(Require.Id(id), Require.Id(organizationId), RequireQuestion(question), ReadExpected(expected), now.UtcTicks);

    public void Change(string? question, string? expected) => (Question, Expected) = (RequireQuestion(question), ReadExpected(expected));

    private static string RequireQuestion(string? question) => KnowledgeSource.Clean(question) switch
    {
        { Length: 0 } => throw new DomainRuleException("knowledge_question_required", "There is no question."),
        { Length: > QuestionMaxLength } => throw new DomainRuleException("knowledge_question_too_long", $"A question has at most {QuestionMaxLength} characters."),
        var clean => clean,
    };

    private static string? ReadExpected(string? expected) => KnowledgeSource.Clean(expected) switch
    {
        { Length: 0 } => null,
        { Length: > ExpectedMaxLength } => throw new DomainRuleException("knowledge_question_too_long", $"The expected answer has at most {ExpectedMaxLength} characters."),
        var clean => clean,
    };
}

public enum KnowledgeVerdict
{
    Waiting = 1,
    Right = 2,

    /// <summary>The answer says something else than expected, or leaves something out.</summary>
    Wrong = 3,

    /// <summary>No answer was found, but one was expected.</summary>
    NotFound = 4,

    /// <summary>There is an answer, but the knowledge should not have one.</summary>
    Unexpected = 5,

    /// <summary>The provider gave no usable answer.</summary>
    Failed = 6,
}

/// <summary>All test questions asked once, with the knowledge and the model of that moment. Its job has the same id.</summary>
public sealed class KnowledgeTestRun
{
    /// <summary>Older ones are deleted.</summary>
    public const int Kept = 10;

    private KnowledgeTestRun(Guid id, Guid organizationId, string language, string model, int sources, long startedAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        Language = language;
        Model = model;
        Sources = sources;
        StartedAtTicks = startedAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>Of whoever started it, for the reasons.</summary>
    public string Language { get; private set; }

    public string Model { get; private set; }

    /// <summary>How many sources were in use when it started.</summary>
    public int Sources { get; private set; }

    public long StartedAtTicks { get; private set; }

    /// <summary>0 until every question was asked, or it was given up.</summary>
    public long FinishedAtTicks { get; private set; }

    /// <summary>Why it was given up.</summary>
    public string? ErrorCode { get; private set; }

    public static KnowledgeTestRun Start(Guid id, Guid organizationId, string language, string model, int sources, DateTimeOffset now) =>
        new(Require.Id(id), Require.Id(organizationId), language, model, sources, now.UtcTicks);
}

/// <summary>One question of a run, as it was then.</summary>
public sealed class KnowledgeTestResult
{
    private KnowledgeTestResult(Guid runId, int position, Guid questionId, string question, string? expected)
    {
        RunId = runId;
        Position = position;
        QuestionId = questionId;
        Question = question;
        Expected = expected;
    }

    public Guid RunId { get; private set; }

    public int Position { get; private set; }

    /// <summary>To compare runs. The question may have been deleted since.</summary>
    public Guid QuestionId { get; private set; }

    public string Question { get; private set; }

    public string? Expected { get; private set; }

    public KnowledgeVerdict Verdict { get; private set; } = KnowledgeVerdict.Waiting;

    /// <summary>Null when none was found, and after one of its sources was withdrawn.</summary>
    public string? Answer { get; private set; }

    /// <summary>In words, or an error code when it failed.</summary>
    public string? Reason { get; private set; }

    /// <summary>Ids of the sources the answer names, separated by spaces.</summary>
    public string SourceIds { get; private set; } = string.Empty;

    /// <summary>The answer was deleted because one of its sources was withdrawn.</summary>
    public bool Erased { get; private set; }

    public static KnowledgeTestResult For(Guid runId, int position, KnowledgeTestQuestion question) => new(runId, position, question.Id, question.Question, question.Expected);

    public void Judge(KnowledgeVerdict verdict, string? answer, string? reason, IEnumerable<Guid> sources) =>
        (Verdict, Answer, Reason, SourceIds) = (verdict, answer, reason, string.Join(' ', sources));
}
