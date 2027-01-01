namespace Audorix.Ruentis.Contracts.V1.Notifications;

/// <param name="Enabled">Whether the installation sends Web Push.</param>
/// <param name="PublicKey">The VAPID public key (base64url) to pass to <c>PushManager.subscribe</c> as <c>applicationServerKey</c>; null when disabled.</param>
public sealed record PushConfigurationResponse(bool Enabled, string? PublicKey);

/// <summary>A browser's push subscription, as <c>PushSubscription.toJSON()</c> returns it.</summary>
public sealed record PushSubscriptionRequest(string? Endpoint, PushSubscriptionKeys? Keys);

public sealed record PushSubscriptionKeys(string? P256dh, string? Auth);

public sealed record PushUnsubscribeRequest(string? Endpoint);

/// <summary>Phase 74: what the server can push to phones.</summary>
/// <param name="Platforms"><c>android</c> and/or <c>ios</c>: the platforms this server has push credentials for (empty when push is off).</param>
/// <param name="GatewayServer">Phase 128: this server's number at the push gateway, which stands in its notifications. An app with several servers knows by it which one to ask.</param>
public sealed record NativePushConfigurationResponse(IReadOnlyList<string> Platforms, string? GatewayServer);

/// <summary>Phase 74: a phone running the Ruentis app.</summary>
/// <param name="Platform"><c>android</c> (Firebase Cloud Messaging) or <c>ios</c> (Apple Push Notification service).</param>
/// <param name="Token">The registration token FCM gave the app, or the APNs device token (hex).</param>
/// <param name="Key">Phase 126: a random secret of the phone (32 to 100 letters, digits, <c>-</c> and <c>_</c>) with which it fetches what a notification says.</param>
public sealed record NativePushDeviceRequest(string? Platform, string? Token, string? Key = null);

/// <summary>Phase 126: what a notification from the push gateway says, for the phone it was sent to.</summary>
/// <param name="Url">The web app's path it leads to.</param>
/// <param name="Tag">Notifications with the same tag replace each other.</param>
/// <param name="ConversationId">For a new message, like the values after it.</param>
/// <param name="Unread">Unread messages of the conversation.</param>
/// <param name="UnreadTotal">Unread messages in all conversations that are not muted or archived.</param>
public sealed record PhoneNotificationResponse(
    string Title, string Body, string Url, string Tag, Guid? ConversationId, long? Sequence, Guid? ThreadRootId, int? Unread, int? UnreadTotal);

/// <summary>Phase 126: how phones get notifications, for administrators.</summary>
/// <param name="Delivery"><c>gateway</c>, <c>own</c> or <c>off</c>.</param>
/// <param name="OwnPlatforms">Platforms this server has credentials of its own for.</param>
/// <param name="ServerId">This server's number at the gateway, once it is registered.</param>
/// <param name="Problem">Why the gateway does not work at the moment, for example <c>gateway_unreachable</c> or <c>server_blocked</c>.</param>
/// <param name="OldApps">Phones whose app is too old to get notifications through the gateway.</param>
public sealed record AdminPhoneNotificationsResponse(
    string Delivery, bool PushEnabled, IReadOnlyList<string> OwnPlatforms, string GatewayUrl, string? ServerId, DateTimeOffset? RegisteredAtUtc,
    DateTimeOffset? LastSentAtUtc, string? Problem, int AndroidPhones, int IosPhones, int OldApps);
