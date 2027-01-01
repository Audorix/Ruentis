using System.Globalization;
using Audorix.Ruentis.Application.Notifications;
using Audorix.Ruentis.Domain.Notifications;
using Audorix.Ruentis.PhonePush;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Infrastructure.Notifications;

/// <summary>
/// Push to the mobile app, as <see cref="NotificationSettings.Phones"/> says: with this server's own credentials for Firebase Cloud
/// Messaging and the Apple Push Notification service (Phase 74), or through the push gateway (Phase 126).
/// </summary>
internal sealed class NativePushSender(FcmClient fcm, ApnsClient apns, PhoneGateway gateway, IOptionsMonitor<NotificationSettings> settings) : INativePushSender
{
    public bool Supports(string platform) => (settings.CurrentValue.Phones, platform) switch
    {
        (PhoneDelivery.Gateway, NativePushDevice.Android or NativePushDevice.Ios) => true,
        (PhoneDelivery.Own, NativePushDevice.Android) => settings.CurrentValue.Fcm.IsConfigured,
        (PhoneDelivery.Own, NativePushDevice.Ios) => settings.CurrentValue.Apns.IsConfigured,
        _ => false,
    };

    public Task<PushOutcome> SendAsync(NativePushDevice device, PushPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(payload);
        if (settings.CurrentValue.Phones == PhoneDelivery.Gateway)
        {
            if (device.KeyHash is null)
            {
                return Task.FromResult(PushOutcome.Skipped);
            }

            gateway.Enqueue(device, payload);
            return Task.FromResult(PushOutcome.Queued);
        }

        return device.Platform == NativePushDevice.Ios
            ? apns.SendAsync(settings.CurrentValue.Apns, device.Token, ForApple(payload), payload.Tag, payload.Lifetime, cancellationToken)
            : fcm.SendAsync(settings.CurrentValue.Fcm, device.Token, ForGoogle(payload), payload.Tag, payload.Lifetime, cancellationToken);
    }

    private static Dictionary<string, string> ForGoogle(PushPayload payload)
    {
        // Phase 138: only data, so that the app draws the notification: Android shows no buttons on
        // those that Firebase draws itself. "message" is the text; "badge" counts for this
        // notification, and phones that show a number on the icon add them up.
        var data = Data(payload).ToDictionary(p => p.Key, p => Convert.ToString(p.Value, CultureInfo.InvariantCulture)!);
        data["title"] = payload.Title;
        data["message"] = payload.Body;
        data["channelId"] = "messages";
        if (payload.Message is { } pushed)
        {
            data["categoryId"] = MessageCategory;
            data["badge"] = Math.Max(1, pushed.Unread).ToString(CultureInfo.InvariantCulture);
        }

        return data;
    }

    private static Dictionary<string, object> ForApple(PushPayload payload)
    {
        var aps = new Dictionary<string, object>
        {
            ["alert"] = new { title = payload.Title, body = payload.Body },
            ["sound"] = "default",
            ["thread-id"] = payload.Tag,
        };
        if (payload.Message is { } message)
        {
            aps["category"] = MessageCategory;
            aps["badge"] = message.UnreadTotal;
        }

        // On iPhones the app's library hands over only what is inside "body".
        return new Dictionary<string, object> { ["aps"] = aps, ["body"] = Data(payload) };
    }

    /// <summary>The buttons the app defines for messages (Phase 138): answer, and mark as read.</summary>
    private const string MessageCategory = "message";

    /// <summary>What the app gets with a notification: where it leads and, for a message, which one it is about.</summary>
    private static Dictionary<string, object> Data(PushPayload payload)
    {
        var data = new Dictionary<string, object> { ["url"] = payload.Url, ["tag"] = payload.Tag };
        if (payload.Message is { } message)
        {
            data["conversationId"] = message.ConversationId.ToString();
            data["sequence"] = message.Sequence;
            if (message.ThreadRootId is { } root)
            {
                data["threadRootId"] = root.ToString();
            }
        }

        return data;
    }
}
