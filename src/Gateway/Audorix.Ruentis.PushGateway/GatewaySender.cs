using Audorix.Ruentis.Application.Notifications;
using Audorix.Ruentis.PhonePush;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.PushGateway;

/// <summary>What became of a notification. The words are part of the interface.</summary>
internal static class GatewayOutcomes
{
    public const string Delivered = "delivered";

    /// <summary>The app is gone from the phone, or the token was replaced: forget it.</summary>
    public const string Gone = "gone";

    /// <summary>Google or Apple did not take it now.</summary>
    public const string Failed = "failed";

    /// <summary>The gateway has no credentials for this kind of phone.</summary>
    public const string NotAvailable = "not_available";
    public const string Invalid = "invalid";
    public const string PhoneLimit = "phone_limit";
    public const string TooMany = "too_many";
}

/// <summary>
/// Writes what Google and Apple get: the number of the server and the id of the notification. The phone asks its own server
/// for the rest.
/// </summary>
internal sealed class GatewaySender(FcmClient fcm, ApnsClient apns, IOptionsMonitor<NotificationSettings> settings)
{
    public bool Supports(bool apple) => apple ? settings.CurrentValue.Apns.IsConfigured : settings.CurrentValue.Fcm.IsConfigured;

    public async Task<string> SendAsync(bool apple, string token, Guid serverId, string id, TimeSpan? lifetime, CancellationToken cancellationToken)
    {
        var server = serverId.ToString("N");
        var outcome = apple
            ? await apns.SendAsync(settings.CurrentValue.Apns, token, ForApple(server, id), null, lifetime, cancellationToken).ConfigureAwait(false)
            : await fcm.SendAsync(settings.CurrentValue.Fcm, token, new Dictionary<string, string> { ["server"] = server, ["id"] = id }, null, lifetime, cancellationToken)
                .ConfigureAwait(false);
        return outcome switch
        {
            PushOutcome.Delivered => GatewayOutcomes.Delivered,
            PushOutcome.Gone => GatewayOutcomes.Gone,
            _ => GatewayOutcomes.Failed,
        };
    }

    /// <summary>An iPhone shows this text when the app cannot replace it in time, so it must stand on its own.</summary>
    private static Dictionary<string, object> ForApple(string server, string id) => new()
    {
        ["aps"] = new Dictionary<string, object>
        {
            ["alert"] = new { title = "Ruentis", body = "New message" },
            ["sound"] = "default",
            ["mutable-content"] = 1,
        },
        ["body"] = new { server, id },
    };
}
