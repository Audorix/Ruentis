namespace Audorix.Ruentis.Contracts.V1.Integrations;

/// <summary>Another system's access: to support cases (Phase 85), and to post in chosen channels (Phase 177).</summary>
/// <param name="ReadMessages">It may read the messages of cases, not only the cases.</param>
/// <param name="ReadCases">It may read support cases.</param>
/// <param name="Channels">Where it may post.</param>
/// <param name="KeyEnding">The key's last four characters.</param>
/// <param name="ExpiresAtUtc">From then on the key is refused; null = never.</param>
public sealed record ServiceAccountResponse(
    Guid Id, string Name, bool ReadMessages, string KeyEnding, DateTimeOffset CreatedAtUtc, DateTimeOffset? ExpiresAtUtc, DateTimeOffset? LastUsedAtUtc,
    bool ReadCases, IReadOnlyList<ServiceAccountChannelResponse> Channels);

/// <param name="Name">Null when you may not see the channel.</param>
public sealed record ServiceAccountChannelResponse(Guid Id, string? Name, bool Archived);

/// <summary>A channel you manage and can choose.</summary>
public sealed record ChoosableChannelResponse(Guid Id, string Name, string Workspace);

/// <summary>A service account that may post in the channel, as its managers see it.</summary>
public sealed record ChannelServiceAccountResponse(Guid Id, string Name, DateTimeOffset? LastUsedAtUtc);

/// <param name="Key">Shown this once. Sent as <c>Authorization: Bearer</c>.</param>
public sealed record ServiceAccountKeyResponse(ServiceAccountResponse Account, string Key);

/// <param name="ExpiresInDays">1 to 3650; null = never.</param>
/// <param name="ReadCases">Left out = true, as before Phase 177.</param>
/// <param name="ChannelIds">Channels where it may post, at most 50. You must manage each.</param>
public sealed record CreateServiceAccountRequest(
    string? Name, bool ReadMessages = false, int? ExpiresInDays = null, bool ReadCases = true, IReadOnlyList<Guid>? ChannelIds = null);

/// <param name="ChannelIds">All channels where it may post, at most 50; an empty list stops it everywhere.</param>
public sealed record SetServiceAccountChannelsRequest(IReadOnlyList<Guid>? ChannelIds);

/// <summary>A channel where the service account may post.</summary>
public sealed record IntegrationChannelResponse(Guid Id, string Name);

/// <param name="ClientMessageId">Your own id for the message, up to 64 characters. The same one again returns the first message instead of posting twice.</param>
public sealed record PostChannelMessageRequest(string? Text, string? ClientMessageId = null);

public sealed record PostedChannelMessageResponse(Guid Id, Guid ChannelId, long Sequence, DateTimeOffset SentAtUtc);

public sealed record ReplaceServiceAccountKeyRequest(int? ExpiresInDays = null);

/// <param name="Failures">Failed attempts in a row.</param>
/// <param name="Pending">Deliveries waiting for their first or next attempt.</param>
/// <param name="Failed">Deliveries that were given up.</param>
public sealed record WebhookResponse(
    Guid Id, string Name, string Url, IReadOnlyList<string> Events, bool Active, int Failures, int Pending, int Failed,
    DateTimeOffset? LastDeliveredAtUtc, DateTimeOffset CreatedAtUtc);

/// <param name="Events">At least one of <c>case.created</c>, <c>case.assigned</c>, <c>case.status_changed</c>, <c>case.priority_changed</c>, <c>case.tags_changed</c>, <c>case.message_added</c>.</param>
public sealed record SaveWebhookRequest(string? Name, string? Url, IReadOnlyList<string>? Events, bool? Active = null);

/// <param name="Secret">Shown this once. Deliveries are signed with it (Standard Webhooks).</param>
public sealed record WebhookSecretResponse(Guid Id, string Secret);

/// <param name="State"><c>pending</c>, <c>delivered</c> or <c>failed</c>.</param>
/// <param name="Attempts">Since it was created or last sent again by hand.</param>
/// <param name="Status">The HTTP status of the last answer; null when there was none.</param>
/// <param name="Payload">The JSON body, exactly as sent.</param>
public sealed record WebhookDeliveryResponse(
    Guid Id, Guid EventId, string Type, string State, int Attempts, int? Status, string? Error, string Payload,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? LastAttemptAtUtc, DateTimeOffset? NextAttemptAtUtc);

public sealed record WebhookDeliveriesResponse(IReadOnlyList<WebhookDeliveryResponse> Items, int Total);

public sealed record WebhookReplayResponse(int Count);

// ---- For service accounts ---

public sealed record IntegrationPersonResponse(Guid Id, string Name);

/// <param name="CustomerEmail">Only if the customer left an address for replies.</param>
/// <param name="Test">Started from the installation check of a widget.</param>
public sealed record IntegrationCaseResponse(
    Guid Id, long Number, string Status, string Priority, IReadOnlyList<string> Tags, string? Subject, string? CustomerName, string? CustomerEmail,
    IntegrationPersonResponse? Assignee, Guid? WidgetId, bool Test, DateTimeOffset CreatedAtUtc, DateTimeOffset LastActivityAtUtc, DateTimeOffset? FirstResponseAtUtc);

/// <param name="NextBefore">Pass as <c>before</c> for the next page; null on the last one.</param>
public sealed record IntegrationCasesResponse(IReadOnlyList<IntegrationCaseResponse> Items, long? NextBefore);

public sealed record IntegrationFileResponse(string Name, string ContentType, long Size);

/// <param name="From"><c>customer</c> or <c>team</c>.</param>
/// <param name="Text">Null when the message was deleted.</param>
public sealed record IntegrationMessageResponse(
    Guid Id, long Sequence, string From, string? AuthorName, string? Text, bool Deleted, DateTimeOffset SentAtUtc, DateTimeOffset? EditedAtUtc, IReadOnlyList<IntegrationFileResponse> Files);

public sealed record IntegrationMessagesResponse(IReadOnlyList<IntegrationMessageResponse> Items, long? NextBefore);
