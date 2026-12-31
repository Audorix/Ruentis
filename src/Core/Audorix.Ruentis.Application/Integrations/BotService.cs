using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Integrations;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Integrations;

/// <summary>A message a bot has not confirmed yet.</summary>
/// <param name="AuthorName">Null when the account is gone.</param>
public sealed record BotMessage(
    ConversationEvent Entry, ConversationType Type, string? Title, string? AuthorName, bool AuthorDeleted, bool MentionsBot, IReadOnlyList<BotFile> Files);

/// <summary>A file is only described to a bot; its content is not given out.</summary>
public sealed record BotFile(string Name, string ContentType, long Size);

/// <param name="ConfirmedSequence">Everything up to this position was confirmed.</param>
/// <param name="Person">In a direct chat, who it is with.</param>
public sealed record BotConversation(Guid Id, ConversationType Type, string? Title, string? Person, long ConfirmedSequence);

/// <summary>Bots (Phase 170). "Usable" always means: active, and still allowed in that conversation.</summary>
public interface IBotStore
{
    /// <summary>The organization's bots that were not withdrawn, oldest first (tracked).</summary>
    Task<IReadOnlyList<Bot>> ListAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Not tracked.</summary>
    Task<Bot?> FindByKeyAsync(string keyHash, CancellationToken cancellationToken);

    /// <summary>As it is in the database now, not tracked; also a withdrawn one.</summary>
    Task<Bot?> FindByUserAsync(Guid botUserId, CancellationToken cancellationToken);

    /// <summary>Phase 176: the assistant of a website chat with this name. Not tracked.</summary>
    Task<Bot?> FindAssistantAsync(Guid widgetId, string name, CancellationToken cancellationToken);

    /// <summary>Whether the bot may read and write in the conversation at this moment, read from the database each time.</summary>
    Task<bool> MayUseAsync(Guid botUserId, Guid conversationId, CancellationToken cancellationToken);

    /// <summary>How many groups and channels each bot is in.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountRoomsAsync(IReadOnlyCollection<Guid> botUserIds, CancellationToken cancellationToken);

    /// <summary>Its groups and channels, without direct chats.</summary>
    Task<IReadOnlyList<Guid>> ListRoomsAsync(Guid botUserId, CancellationToken cancellationToken);

    Task<IReadOnlyList<BotConversation>> ListConversationsAsync(Guid botUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Messages after the confirmed position in each conversation it may use, without its own and
    /// other bots'. Within a conversation always the oldest ones, without a gap.
    /// </summary>
    Task<IReadOnlyList<BotMessage>> ListMessagesAsync(Guid botUserId, int take, CancellationToken cancellationToken);

    /// <summary>Notes the use, at most once a minute.</summary>
    Task TouchAsync(Guid botId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken);

    void Add(Bot bot);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);
}

/// <param name="Rooms">Groups and channels it is in.</param>
public sealed record BotView(Bot Bot, int Rooms);

/// <summary>
/// Bots of an organization (Phase 170, ADR-073). Its owners and administrators make, pause and
/// withdraw them; managers add them to groups and channels; the bot itself connects with its key.
/// </summary>
public sealed class BotService(
    IBotStore store, OrganizationService organizations, ConversationService conversations, MessagingService messaging, IVisitorAccounts accounts,
    AuditService audit, IRateCounter limiter, IOptions<IntegrationSettings> settings, TimeProvider time)
{
    public const string KeyPrefix = "rtbot_";
    public const int MaxPerOrganization = 20;
    public const int MaxMessagesPerRequest = 100;
    public const int MaxWaitSeconds = 25;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    // ---- Administrators ---

    public async Task<IReadOnlyList<BotView>> ListAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var bots = await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var rooms = await store.CountRoomsAsync(bots.Select(b => b.UserId).ToList(), cancellationToken).ConfigureAwait(false);
        return bots.Select(b => new BotView(b, rooms.GetValueOrDefault(b.UserId))).ToList();
    }

    public async Task<(Bot Bot, string Key)> CreateAsync(
        Guid userId, Guid organizationId, string? name, string? description, bool managersMayAdd, bool directChats, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var existing = await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false);
        if (existing.Count >= MaxPerOrganization)
        {
            throw new ConflictException("bots_limit");
        }

        var now = time.GetUtcNow();
        var bot = Bot.Create(Guid.CreateVersion7(now), organizationId, Guid.CreateVersion7(now), name, userId, now);
        if (existing.Any(b => string.Equals(b.Name, bot.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ConflictException("bot_name_taken"); // People choose a bot by its name.
        }

        bot.Change(description, managersMayAdd, directChats);
        var key = NewKey(bot);
        // Creating the account saves the bot with it, so neither is left without the other.
        store.Add(bot);
        await accounts.CreateAsync(bot.UserId, bot.Name, "en", cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.BotCreated, userId, bot, cancellationToken).ConfigureAwait(false);
        return (bot, key);
    }

    public async Task<BotView> ChangeAsync(
        Guid userId, Guid organizationId, Guid botId, string? description, bool managersMayAdd, bool directChats, bool paused, CancellationToken cancellationToken)
    {
        var bot = await RequireAsync(userId, organizationId, botId, cancellationToken).ConfigureAwait(false);
        var wasPaused = bot.State == BotState.Paused;
        bot.Change(description, managersMayAdd, directChats);
        bot.SetPaused(paused);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(paused == wasPaused ? AuditActions.BotChanged : paused ? AuditActions.BotPaused : AuditActions.BotResumed, userId, bot, cancellationToken)
            .ConfigureAwait(false);
        return new BotView(bot, (await store.CountRoomsAsync([bot.UserId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(bot.UserId));
    }

    public async Task<(Bot Bot, string Key)> ReplaceKeyAsync(Guid userId, Guid organizationId, Guid botId, CancellationToken cancellationToken)
    {
        var bot = await RequireAsync(userId, organizationId, botId, cancellationToken).ConfigureAwait(false);
        var key = NewKey(bot);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.BotKeyReplaced, userId, bot, cancellationToken).ConfigureAwait(false);
        return (bot, key);
    }

    /// <summary>
    /// For good: the key stops first, then the bot leaves its groups and channels. Direct chats stay
    /// readable for the person, but nothing can be sent there any more.
    /// </summary>
    public async Task WithdrawAsync(Guid userId, Guid organizationId, Guid botId, CancellationToken cancellationToken)
    {
        var bot = await RequireAsync(userId, organizationId, botId, cancellationToken).ConfigureAwait(false);
        var (botUserId, name) = (bot.UserId, bot.Name);
        bot.Withdraw();
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.BotWithdrawn, userId, bot, cancellationToken).ConfigureAwait(false);
        await conversations.RemoveBotAsync(userId, await store.ListRoomsAsync(botUserId, cancellationToken).ConfigureAwait(false), botUserId, cancellationToken)
            .ConfigureAwait(false);
    }

    // ---- Members ---

    /// <summary>The bots a member can meet: those for direct chats, and those they may add where they manage.</summary>
    public async Task<IReadOnlyList<(Bot Bot, bool MayAdd)>> ListForMembersAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var administers = await IsAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return (await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false))
            .Where(b => b.State == BotState.Active && (b.DirectChats || b.ManagersMayAdd || administers))
            .Select(b => (b, b.ManagersMayAdd || administers)).ToList();
    }

    /// <summary>Adds a bot to a group or channel the person manages. It reads from there on, nothing earlier.</summary>
    public async Task AddToConversationAsync(Guid userId, Guid conversationId, Guid botId, CancellationToken cancellationToken)
    {
        var organizationId = await conversations.RequireBotRoomAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var (bot, mayAdd) = (await ListForMembersAsync(userId, organizationId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(b => b.Bot.Id == botId);
        if (bot is null || !mayAdd)
        {
            throw new ResourceNotFoundException("bot_not_found");
        }

        await conversations.AddBotAsync(userId, conversationId, bot.UserId, cancellationToken).ConfigureAwait(false);
    }

    // ---- The bot itself ---

    /// <summary>The bot a key belongs to, also a paused one; null when the key is unknown.</summary>
    public async Task<Bot?> AuthenticateAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal) || key.Length > 100
            || await store.FindByKeyAsync(Hash(key), cancellationToken).ConfigureAwait(false) is not { } bot)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var before = (now - TimeSpan.FromMinutes(1)).UtcTicks;
        if (bot.LastUsedAtTicks is null || bot.LastUsedAtTicks < before)
        {
            await store.TouchAsync(bot.Id, now.UtcTicks, before, cancellationToken).ConfigureAwait(false);
        }

        return bot;
    }

    public Task<IReadOnlyList<BotConversation>> ListConversationsAsync(Bot bot, CancellationToken cancellationToken)
    {
        RequireActive(bot);
        return store.ListConversationsAsync(bot.UserId, cancellationToken);
    }

    /// <summary>
    /// Messages the bot has not confirmed. With <paramref name="waitSeconds"/>, answers as soon as
    /// there is one, or with nothing at the end. What it may read is decided anew at every look.
    /// </summary>
    public async Task<IReadOnlyList<BotMessage>> GetMessagesAsync(Bot bot, int take, int waitSeconds, CancellationToken cancellationToken)
    {
        RequireActive(bot);
        if (take is < 1 or > MaxMessagesPerRequest)
        {
            throw new RequestValidationException("limit", "limit_out_of_range");
        }

        if (waitSeconds is < 0 or > MaxWaitSeconds)
        {
            throw new RequestValidationException("wait", "value_invalid");
        }

        var until = time.GetUtcNow() + TimeSpan.FromSeconds(waitSeconds);
        while (true)
        {
            var messages = await store.ListMessagesAsync(bot.UserId, take, cancellationToken).ConfigureAwait(false);
            if (messages.Count > 0 || time.GetUtcNow() + PollInterval > until)
            {
                return messages;
            }

            await Task.Delay(PollInterval, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The bot is done with everything up to <paramref name="sequence"/>; people see it as read.</summary>
    public async Task ConfirmAsync(Bot bot, Guid conversationId, long sequence, CancellationToken cancellationToken)
    {
        RequireActive(bot);
        await conversations.MarkReadAsync(bot.UserId, conversationId, sequence, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(HistoryEntryView Message, bool Created)> SendAsync(
        Bot bot, Guid conversationId, string? text, string? clientMessageId, Guid? replyToId, Guid? threadId, IReadOnlyList<Guid>? mentionUserIds, CancellationToken cancellationToken)
    {
        RequireActive(bot);
        if (!limiter.TryAcquire($"bot:{bot.Id}", settings.Value.BotMessagesPerMinute, TimeSpan.FromMinutes(1)))
        {
            throw new TooManyRequestsException();
        }

        var key = string.IsNullOrWhiteSpace(clientMessageId) ? Guid.NewGuid().ToString("N") : clientMessageId;
        return await messaging.SendAsync(bot.UserId, conversationId, key, text, replyToId, cancellationToken, threadRootId: threadId, mentionUserIds: mentionUserIds)
            .ConfigureAwait(false);
    }

    // ---- Helpers ---

    private static void RequireActive(Bot bot)
    {
        if (bot.State != BotState.Active)
        {
            throw new ForbiddenException("bot_paused");
        }
    }

    private static string NewKey(Bot bot)
    {
        var key = KeyPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        bot.UseKey(Hash(key), key[^4..]);
        return key;
    }

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private async Task<Bot> RequireAsync(Guid userId, Guid organizationId, Guid botId, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return (await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(b => b.Id == botId)
            ?? throw new ResourceNotFoundException("bot_not_found");
    }

    private async Task RequireAdministratorAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> IsAdministratorAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ForbiddenException)
        {
            return false; // A member. Someone outside gets "not found" instead.
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private Task RecordAsync(string action, Guid userId, Bot bot, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, userId, "organization", bot.OrganizationId.ToString(), new Dictionary<string, object?>
        {
            ["name"] = bot.Name,
            ["managersMayAdd"] = bot.ManagersMayAdd,
            ["directChats"] = bot.DirectChats,
        }, cancellationToken: cancellationToken);
}
