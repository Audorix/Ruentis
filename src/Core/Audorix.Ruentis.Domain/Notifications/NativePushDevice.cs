using System.Security.Cryptography;
using System.Text;

namespace Audorix.Ruentis.Domain.Notifications;

/// <summary>
/// A phone running the Ruentis app that receives push notifications (Phase 74): the token
/// Firebase Cloud Messaging (Android) or the Apple Push Notification service (iOS) gave the app.
/// One row per token; the token is unique. Removed when the person switches notifications off on
/// the phone, the sign-in that registered it ends, or the push service reports the token gone.
/// </summary>
public sealed class NativePushDevice
{
    public const string Android = "android";
    public const string Ios = "ios";
    public const int TokenMaxLength = 4096;

    /// <summary>After this many failed deliveries in a row the device is dropped.</summary>
    public const int MaxFailures = 5;

    private NativePushDevice(Guid id, Guid userId, Guid sessionId, string platform, string token, DateTimeOffset createdAtUtc)
    {
        Id = id;
        UserId = userId;
        SessionId = sessionId;
        Platform = platform;
        Token = token;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The sign-in session of the app. Push stops when it ends (signed out, revoked or expired).</summary>
    public Guid SessionId { get; private set; }

    /// <summary><see cref="Android"/> (FCM) or <see cref="Ios"/> (APNs).</summary>
    public string Platform { get; private set; }

    /// <summary>The FCM registration token or the APNs device token (hex).</summary>
    public string Token { get; private set; }

    /// <summary>
    /// Phase 126: SHA-256 (hex) of the secret with which the phone fetches what a notification from the push gateway says. Null for
    /// apps that cannot.
    /// </summary>
    public string? KeyHash { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset? LastSuccessAtUtc { get; private set; }

    public int Failures { get; private set; }

    public static NativePushDevice Create(Guid id, Guid userId, Guid sessionId, string? platform, string? token, DateTimeOffset nowUtc, string? keyHash = null)
    {
        var kind = NormalizePlatform(platform);
        return new(id, userId, sessionId, kind, ValidToken(kind, token), nowUtc) { KeyHash = keyHash };
    }

    /// <summary>The hash of a phone's secret (32 to 100 letters, digits, "-" and "_"), or null when it is none.</summary>
    public static string? HashKey(string? key) =>
        key is { Length: >= 32 and <= 100 } && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(key)))
            : null;

    /// <summary>The same phone registered again, for example after signing in again.</summary>
    public void Renew(Guid userId, Guid sessionId, string? keyHash = null)
    {
        KeyHash = keyHash;
        UserId = userId;
        SessionId = sessionId;
        Failures = 0;
    }

    public void Delivered(DateTimeOffset nowUtc)
    {
        LastSuccessAtUtc = nowUtc;
        Failures = 0;
    }

    /// <summary>Counts a failed delivery; true when the device should be dropped.</summary>
    public bool Failed() => ++Failures >= MaxFailures;

    public static string NormalizePlatform(string? platform) => platform?.Trim().ToLowerInvariant() switch
    {
        Android => Android,
        Ios => Ios,
        _ => throw new DomainRuleException("push_platform_invalid", "The platform must be android or ios."),
    };

    /// <summary>
    /// FCM tokens are opaque printable text; APNs device tokens are hex (32 bytes today, longer
    /// allowed). Spaces and angle brackets some tools add around APNs tokens are removed.
    /// </summary>
    public static string ValidToken(string platform, string? token)
    {
        var value = platform == Ios ? new string((token ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c is not '<' and not '>').ToArray()).ToLowerInvariant() : token?.Trim() ?? string.Empty;
        var valid = platform == Ios
            ? value.Length is >= 64 and <= 200 && value.Length % 2 == 0 && value.All(char.IsAsciiHexDigit)
            : value.Length is >= 20 and <= TokenMaxLength && value.All(c => c is > ' ' and <= '~');
        return valid ? value : throw new DomainRuleException("push_token_invalid", "The push token is not valid.");
    }
}
