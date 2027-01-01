using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Domain.Ai;

public enum KnowledgeKind
{
    /// <summary>A question and its answer, written here.</summary>
    Question = 1,

    /// <summary>A public web page, for example a help article. It is read again every day.</summary>
    Page = 2,

    /// <summary>The text of an uploaded file.</summary>
    Document = 3,
}

/// <summary>
/// Something an administrator approved as a basis for AI answers (Phase 98, ADR-089). A source that is withdrawn is
/// deleted with its text, so there is no state in which an answer could still find it.
/// </summary>
public sealed class KnowledgeSource
{
    public const int TitleMaxLength = 300;
    public const int AddressMaxLength = 500;
    public const int FileNameMaxLength = 200;
    public const int TextMaxLength = 100_000;
    public const int MaxPerOrganization = 200;

    private KnowledgeSource(Guid id, Guid organizationId, KnowledgeKind kind, string title, string text, Guid approvedByUserId, long approvedAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        Kind = kind;
        Title = title;
        Text = text;
        ApprovedByUserId = approvedByUserId;
        ApprovedAtTicks = approvedAtTicks;
        ChangedAtTicks = approvedAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public KnowledgeKind Kind { get; private set; }

    /// <summary>For a question, the question.</summary>
    public string Title { get; private set; }

    /// <summary>What answers may be based on. Empty when a page is gone: then no answer uses it.</summary>
    public string Text { get; private set; }

    public string? Address { get; private set; }

    public string? FileName { get; private set; }

    /// <summary>Who added it, or last changed it by hand.</summary>
    public Guid ApprovedByUserId { get; private set; }

    public long ApprovedAtTicks { get; private set; }

    /// <summary>When the text last changed, also when a page changed by itself.</summary>
    public long ChangedAtTicks { get; private set; }

    /// <summary>When a page was last read successfully.</summary>
    public long? CheckedAtTicks { get; private set; }

    /// <summary>When a page is read next.</summary>
    public long? NextCheckTicks { get; private set; }

    /// <summary>Why a page could not be read the last time.</summary>
    public string? ErrorCode { get; private set; }

    public static KnowledgeSource Question(Guid id, Guid organizationId, string? question, string? answer, Guid userId, DateTimeOffset now) =>
        new(Require.Id(id), Require.Id(organizationId), KnowledgeKind.Question, RequireTitle(question), RequireText(answer), Require.Id(userId), now.UtcTicks);

    public static KnowledgeSource Page(
        Guid id, Guid organizationId, string? title, string address, string text, Guid userId, DateTimeOffset now, DateTimeOffset nextCheck) =>
        new(Require.Id(id), Require.Id(organizationId), KnowledgeKind.Page, RequireTitle(title), RequireText(text), Require.Id(userId), now.UtcTicks)
        {
            Address = address,
            CheckedAtTicks = now.UtcTicks,
            NextCheckTicks = nextCheck.UtcTicks,
        };

    public static KnowledgeSource Document(Guid id, Guid organizationId, string? title, string fileName, string text, Guid userId, DateTimeOffset now) =>
        new(Require.Id(id), Require.Id(organizationId), KnowledgeKind.Document, RequireTitle(title), RequireText(text), Require.Id(userId), now.UtcTicks) { FileName = fileName };

    /// <param name="answer">Only for a question: the text of pages and documents comes from there.</param>
    public void Change(string? title, string? answer, Guid userId, DateTimeOffset now)
    {
        Title = RequireTitle(title);
        if (Kind == KnowledgeKind.Question)
        {
            UseText(RequireText(answer), now);
        }

        Approve(userId, now);
    }

    public void ReplaceFile(string fileName, string text, Guid userId, DateTimeOffset now)
    {
        if (Kind != KnowledgeKind.Document)
        {
            throw new DomainRuleException("knowledge_not_a_document", "Only a document has a file.");
        }

        UseText(RequireText(text), now);
        FileName = fileName;
        Approve(userId, now);
    }

    /// <summary>One line break each, without control characters, which a database may refuse.</summary>
    public static string Clean(string? text) =>
        new string((text ?? string.Empty).ReplaceLineEndings("\n").Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray()).Trim();

    private void Approve(Guid userId, DateTimeOffset now) => (ApprovedByUserId, ApprovedAtTicks) = (Require.Id(userId), now.UtcTicks);

    private void UseText(string text, DateTimeOffset now)
    {
        if (text != Text)
        {
            (Text, ChangedAtTicks) = (text, now.UtcTicks);
        }
    }

    private static string RequireTitle(string? title) => Require.Name(title ?? string.Empty, TitleMaxLength, "knowledge_title");

    private static string RequireText(string? text)
    {
        var clean = Clean(text);
        return clean.Length switch
        {
            0 => throw new DomainRuleException("knowledge_text_required", "There is no text."),
            > TextMaxLength => throw new DomainRuleException("knowledge_too_long", $"The text may contain at most {TextMaxLength} characters."),
            _ => clean,
        };
    }
}
