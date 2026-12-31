namespace Audorix.Ruentis.Contracts.V1.Integrations;

// ---- For the organization's administrators and members (Phase 170) ---

/// <param name="Name">Shown with a "Bot" label; at most 80 characters. It cannot be changed later.</param>
/// <param name="Description">What it does and who runs it; at most 300 characters.</param>
/// <param name="ManagersMayAdd">Whoever manages a group or channel may add it there; otherwise only administrators of the organization.</param>
/// <param name="DirectChats">Members may have a direct chat with it.</param>
public sealed record CreateBotRequest(string? Name, string? Description, bool ManagersMayAdd = false, bool DirectChats = false);

/// <param name="Paused">Reads and sends nothing until it is resumed; messages wait for it.</param>
public sealed record ChangeBotRequest(string? Description, bool ManagersMayAdd, bool DirectChats, bool Paused);

/// <param name="KeyEnding">The key's last characters, to tell keys apart.</param>
/// <param name="Rooms">In how many groups and channels it is.</param>
public sealed record BotResponse(
    Guid Id, Guid UserId, string Name, string? Description, bool ManagersMayAdd, bool DirectChats, bool Paused, string KeyEnding, int Rooms,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? LastUsedAtUtc);

/// <param name="Key">The whole key. It is shown only this once.</param>
public sealed record BotKeyResponse(Guid Id, string Name, string Key);

/// <param name="UserId">For opening a direct chat with it.</param>
/// <param name="MayAdd">The caller may add it to groups and channels they manage.</param>
public sealed record AvailableBotResponse(Guid Id, Guid UserId, string Name, string? Description, bool DirectChats, bool MayAdd);

public sealed record AddBotRequest(Guid BotId);

// ---- For the bot itself ---

public sealed record BotSelfResponse(Guid Id, Guid UserId, string Name, Guid OrganizationId, bool Paused);

/// <param name="Type"><c>direct</c>, <c>group</c> or <c>channel</c>.</param>
/// <param name="Person">In a direct chat, who it is with.</param>
/// <param name="ConfirmedSequence">Messages up to this position were confirmed as read.</param>
public sealed record BotConversationResponse(Guid Id, string Type, string? Title, string? Person, long ConfirmedSequence);

public sealed record BotMessagesResponse(IReadOnlyList<BotMessageResponse> Messages);

/// <param name="Sequence">The position in its conversation; confirm it when the message was handled.</param>
/// <param name="ThreadId">The first message of the thread it was written in; null in the main conversation.</param>
/// <param name="MentionsBot">The bot was mentioned by name.</param>
/// <param name="Automated">Posted by another system through a secret address.</param>
public sealed record BotMessageResponse(
    Guid Id, Guid ConversationId, string ConversationType, string? ConversationTitle, long Sequence, BotAuthorResponse Author, string Text, DateTimeOffset SentAtUtc,
    bool MentionsBot, Guid? ReplyToId, Guid? ThreadId, bool Automated, IReadOnlyList<IntegrationFileResponse> Files);

/// <param name="Name">Null when the account was deleted.</param>
public sealed record BotAuthorResponse(Guid Id, string? Name);

public sealed record ConfirmBotMessagesRequest(long Sequence);

/// <param name="ClientMessageId">Chosen by the bot. Sending the same one again returns the first message instead of posting twice.</param>
/// <param name="ThreadId">Answers in the thread that starts with this message.</param>
/// <param name="MentionUserIds">People in the conversation whose names are written in the text with an @.</param>
public sealed record SendBotMessageRequest(string? Text, string? ClientMessageId = null, Guid? ReplyToId = null, Guid? ThreadId = null, IReadOnlyList<Guid>? MentionUserIds = null);

public sealed record SentBotMessageResponse(Guid Id, Guid ConversationId, long Sequence, DateTimeOffset SentAtUtc);
