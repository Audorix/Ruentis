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

    /// <summary>
    /// Phase 96: an AI answers behind it. It is labelled "AI" instead of "Bot", and works only in the places
    /// administrators chose (<see cref="BotPlace"/>). This stays for good, because its messages stay too.
    /// </summary>
    public bool IsAi { get; private set; }

    /// <summary>For an AI assistant: it may be added to groups of the organization.</summary>
    public bool Groups { get; private set; }

    /// <summary>For an AI assistant: it reads support cases and writes internal notes for the team, never to the customer.</summary>
    public bool Support { get; private set; }

    /// <summary>For an AI assistant: it reads the organization's approved knowledge (Phase 98).</summary>
    public bool Knowledge { get; private set; }

    public long? LastUsedAtTicks { get; private set; }

    public static Bot Create(Guid id, Guid organizationId, Guid userId, string? name, Guid createdByUserId, DateTimeOffset nowUtc) =>
        new(id, organizationId, userId, IntegrationName.Check(name, NameMaxLength), createdByUserId, nowUtc.UtcTicks);

    public static Bot CreateAssistant(Guid id, Guid organizationId, Guid widgetId, Guid userId, string? name, Guid createdByUserId, DateTimeOffset nowUtc, bool ai = false)
    {
        var bot = Create(id, organizationId, userId, name, createdByUserId, nowUtc);
        bot.WidgetId = widgetId;
        bot.IsAi = ai;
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

    /// <summary>Labels it as AI, if it is not yet, and sets where it may work besides its workspaces and channels, and what it may read.</summary>
    public void UseAi(bool groups, bool support, bool knowledge) => (IsAi, Groups, Support, Knowledge) = (true, groups, support, knowledge);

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

/// <summary>A workspace with all its channels, or one channel, where an AI assistant may be added (Phase 96, ADR-087).</summary>
public sealed class BotPlace
{
    private BotPlace(Guid id, Guid botId, Guid? workspaceId, Guid? channelId, Guid addedByUserId, long addedAtTicks) =>
        (Id, BotId, WorkspaceId, ChannelId, AddedByUserId, AddedAtTicks) = (id, botId, workspaceId, channelId, addedByUserId, addedAtTicks);

    public Guid Id { get; private set; }

    public Guid BotId { get; private set; }

    public Guid? WorkspaceId { get; private set; }

    public Guid? ChannelId { get; private set; }

    public Guid AddedByUserId { get; private set; }

    public long AddedAtTicks { get; private set; }

    public static BotPlace Workspace(Guid botId, Guid workspaceId, Guid userId, DateTimeOffset now) => new(Guid.CreateVersion7(now), botId, workspaceId, null, userId, now.UtcTicks);

    public static BotPlace Channel(Guid botId, Guid channelId, Guid userId, DateTimeOffset now) => new(Guid.CreateVersion7(now), botId, null, channelId, userId, now.UtcTicks);
}
