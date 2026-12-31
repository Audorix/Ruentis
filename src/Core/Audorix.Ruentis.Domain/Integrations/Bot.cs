namespace Audorix.Ruentis.Domain.Integrations;

public enum BotState
{
    Active = 1,

    /// <summary>Reads and sends nothing until it is resumed; messages wait for it.</summary>
    Paused = 2,

    /// <summary>For good. The row stays, so that the bot's messages keep their name and label.</summary>
    Withdrawn = 3,
}

/// <summary>
/// A program that takes part in chosen conversations of an organization (Phase 170, ADR-073). An
/// administrator makes it. Its account is no person's: nobody can sign in with it, and it is always
/// shown as a bot. It connects with a key, of which only a hash is stored.
/// </summary>
public sealed class Bot
{
    public const int NameMaxLength = 80;
    public const int DescriptionMaxLength = 300;

    private Bot(Guid id, Guid organizationId, Guid userId, string name, Guid createdByUserId, long createdAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        Name = name;
        CreatedByUserId = createdByUserId;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>The stand-in account it takes part and writes with.</summary>
    public Guid UserId { get; private set; }

    /// <summary>It cannot be changed, because older messages would change with it.</summary>
    public string Name { get; private set; }

    /// <summary>What it does and who runs it, for the people who meet it.</summary>
    public string? Description { get; private set; }

    public BotState State { get; private set; } = BotState.Active;

    /// <summary>Whoever manages a group or channel may add it there; otherwise only the organization's administrators.</summary>
    public bool ManagersMayAdd { get; private set; }

    /// <summary>Members of the organization may have a direct chat with it.</summary>
    public bool DirectChats { get; private set; }

    /// <summary>SHA-256 of the key, in hexadecimal; null once it was withdrawn. The key is random, so it needs no salt.</summary>
    public string? KeyHash { get; private set; }

    /// <summary>The key's last characters, to tell keys apart.</summary>
    public string KeyEnding { get; private set; } = string.Empty;

    public Guid CreatedByUserId { get; private set; }

    public long CreatedAtTicks { get; private set; }

    /// <summary>
    /// Phase 176: the assistant of this website chat. It has no key, is in no list, and only writes in
    /// the conversations it answers at that moment.
    /// </summary>
    public Guid? WidgetId { get; private set; }

    public long? LastUsedAtTicks { get; private set; }

    public static Bot Create(Guid id, Guid organizationId, Guid userId, string? name, Guid createdByUserId, DateTimeOffset nowUtc) =>
        new(id, organizationId, userId, IntegrationName.Check(name, NameMaxLength), createdByUserId, nowUtc.UtcTicks);

    public static Bot CreateAssistant(Guid id, Guid organizationId, Guid widgetId, Guid userId, string? name, Guid createdByUserId, DateTimeOffset nowUtc)
    {
        var bot = Create(id, organizationId, userId, name, createdByUserId, nowUtc);
        bot.WidgetId = widgetId;
        return bot;
    }

    public void Change(string? description, bool managersMayAdd, bool directChats)
    {
        var text = description?.Trim();
        if (text?.Length > DescriptionMaxLength)
        {
            throw new DomainRuleException("bot_description_too_long", $"A description has at most {DescriptionMaxLength} characters.");
        }

        (Description, ManagersMayAdd, DirectChats) = (string.IsNullOrEmpty(text) ? null : text, managersMayAdd, directChats);
    }

    /// <summary>The previous key stops working at once.</summary>
    public void UseKey(string hash, string ending) => (KeyHash, KeyEnding) = (hash, ending);

    public void SetPaused(bool paused)
    {
        if (State != BotState.Withdrawn)
        {
            State = paused ? BotState.Paused : BotState.Active;
        }
    }

    public void Withdraw() => (State, KeyHash) = (BotState.Withdrawn, null);
}
