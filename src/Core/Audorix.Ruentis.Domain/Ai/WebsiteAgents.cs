using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Domain.Ai;

/// <summary>
/// The AI assistant an organization has for its website chats (Phase 101, ADR-092): one, for as many of them as it likes. It asks
/// questions administrators wrote, and proposes answers that a person checks.
/// </summary>
public sealed class WebsiteAgent
{
    /// <summary>In place of a module's id (<see cref="Widgets.Widget.AssistantModule"/>). No module can have a colon in its id.</summary>
    public const string AssistantId = "ruentis:agent";

    public const int MaxQuestions = 5;
    public const int QuestionMaxLength = 300;

    private WebsiteAgent(Guid organizationId) => OrganizationId = organizationId;

    public Guid OrganizationId { get; private set; }

    /// <summary>As visitors see it.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>What it asks a visitor, in this order, word for word. It leaves out what was said already.</summary>
    public IReadOnlyList<string> Questions { get; private set; } = [];

    /// <summary>Of whoever changed it last, for what it writes to the team.</summary>
    public string Language { get; private set; } = "en";

    public static WebsiteAgent Create(Guid organizationId) => new(Require.Id(organizationId));

    /// <param name="questions">Null: they stay.</param>
    public void Change(string name, IEnumerable<string>? questions, string language)
    {
        var clean = questions?.Select(KnowledgeSource.Clean).Where(q => q.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (clean?.Count > MaxQuestions)
        {
            throw new DomainRuleException("website_agent_questions_limit", $"There are at most {MaxQuestions} questions.");
        }

        if (clean?.Any(q => q.Length > QuestionMaxLength) == true)
        {
            throw new DomainRuleException("website_agent_question_too_long", $"A question has at most {QuestionMaxLength} characters.");
        }

        (Name, Questions, Language) = (name, clean ?? Questions, language);
    }
}

/// <summary>An answer that waits for a person in the team. The visitor knows nothing of it. A case has only the newest.</summary>
public sealed class ProposedAnswer
{
    public const int MissingMaxLength = 500;

    private ProposedAnswer(Guid id, Guid conversationId, long sequence, string? text, string? missing, string sources, string sourceIds, long createdAtTicks)
    {
        Id = id;
        ConversationId = conversationId;
        Sequence = sequence;
        Text = text;
        Missing = missing;
        Sources = sources;
        SourceIds = sourceIds;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid ConversationId { get; private set; }

    /// <summary>Of the visitor's message it answers.</summary>
    public long Sequence { get; private set; }

    /// <summary>Null: the approved knowledge has no answer.</summary>
    public string? Text { get; private set; }

    /// <summary>What the visitor wants to know that the knowledge does not say.</summary>
    public string? Missing { get; private set; }

    /// <summary>What it is based on, as JSON.</summary>
    public string Sources { get; private set; }

    /// <summary>Separated by spaces. When one of them is withdrawn, the answer is deleted.</summary>
    public string SourceIds { get; private set; }

    public long CreatedAtTicks { get; private set; }

    public static ProposedAnswer Create(Guid id, Guid conversationId, long sequence, string? text, string? missing, string sources, IEnumerable<Guid> sourceIds, DateTimeOffset now) =>
        new(Require.Id(id), Require.Id(conversationId), sequence, text, missing?.Length > MissingMaxLength ? missing[..MissingMaxLength] : missing, sources,
            string.Join(' ', sourceIds), now.UtcTicks);
}
