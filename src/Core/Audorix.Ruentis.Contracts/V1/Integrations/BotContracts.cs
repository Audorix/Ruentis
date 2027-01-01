namespace Audorix.Ruentis.Contracts.V1.Integrations;

// ---- For the organization's administrators and members (Phase 170) ---

/// <param name="Name">Shown with a "Bot" label; at most 80 characters. It cannot be changed later.</param>
/// <param name="Description">What it does and who runs it; at most 300 characters.</param>
/// <param name="ManagersMayAdd">Whoever manages a group or channel may add it there; otherwise only administrators of the organization.</param>
/// <param name="DirectChats">Members may have a direct chat with it.</param>
/// <param name="Ai">For an AI assistant: where it may work. Null for any other bot.</param>
public sealed record CreateBotRequest(string? Name, string? Description, bool ManagersMayAdd = false, bool DirectChats = false, AiLimitsContract? Ai = null);

/// <summary>An AI assistant is labelled "AI" and can be added only to these places (Phase 96).</summary>
/// <param name="Groups">Groups of the organization.</param>
/// <param name="Support">It reads support cases and writes internal notes for the team, never to the customer.</param>
/// <param name="WorkspaceIds">All channels of these workspaces, also later ones. It still has to be added to each.</param>
/// <param name="ChannelIds">Single channels. You must manage each one you add.</param>
/// <param name="Knowledge">It reads the organization's approved knowledge.</param>
public sealed record AiLimitsContract(bool Groups = false, bool Support = false, IReadOnlyList<Guid>? WorkspaceIds = null, IReadOnlyList<Guid>? ChannelIds = null,
    bool Knowledge = false);

/// <param name="Paused">Reads and sends nothing until it is resumed; messages wait for it.</param>
/// <param name="Ai">Where an AI assistant may work. It leaves groups and channels that are no longer among them. A bot becomes an AI
/// assistant with this, and stays one: null is then refused.</param>
public sealed record ChangeBotRequest(string? Description, bool ManagersMayAdd, bool DirectChats, bool Paused, AiLimitsContract? Ai = null);

/// <param name="KeyEnding">The key's last characters, to tell keys apart.</param>
/// <param name="Rooms">In how many groups and channels it is.</param>
public sealed record BotResponse(
    Guid Id, Guid UserId, string Name, string? Description, bool ManagersMayAdd, bool DirectChats, bool Paused, string KeyEnding, int Rooms,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? LastUsedAtUtc, BotAiResponse? Ai = null);

/// <summary>Where an AI assistant may work; null for any other bot.</summary>
public sealed record BotAiResponse(
    bool Groups, bool Support, IReadOnlyList<BotPlaceResponse> Workspaces, IReadOnlyList<BotPlaceResponse> Channels, bool Knowledge = false);

/// <param name="Name">Null when you may not see it.</param>
public sealed record BotPlaceResponse(Guid Id, string? Name);

public sealed record ChoosableBotPlacesResponse(IReadOnlyList<BotPlaceResponse> Workspaces, IReadOnlyList<ChoosableChannelResponse> Channels);

/// <param name="Key">The whole key. It is shown only this once.</param>
public sealed record BotKeyResponse(Guid Id, string Name, string Key);

/// <param name="UserId">For opening a direct chat with it.</param>
/// <param name="MayAdd">The caller may add it to groups and channels they manage.</param>
public sealed record AvailableBotResponse(Guid Id, Guid UserId, string Name, string? Description, bool DirectChats, bool MayAdd, bool Ai = false);

public sealed record AddBotRequest(Guid BotId);

// ---- For the bot itself ---

public sealed record BotSelfResponse(Guid Id, Guid UserId, string Name, Guid OrganizationId, bool Paused, bool Ai = false, bool Support = false, bool Knowledge = false);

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

/// <param name="ClientNoteId">Chosen by the assistant. Sending the same one again returns the first note instead of writing two.</param>
public sealed record AddCaseNoteRequest(string? Text, string? ClientNoteId = null);

public sealed record AddedCaseNoteResponse(Guid Id, Guid CaseId, DateTimeOffset CreatedAtUtc);
