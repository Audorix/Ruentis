using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Domain.Widgets;

namespace Audorix.Ruentis.Application.Widgets;

/// <summary>Embedded chat policy (owner decisions of 2026-11-23, "balanced"), bound from <c>Widgets</c>.</summary>
public sealed class WidgetSettings
{
    public const string SectionName = "Widgets";

    public bool Enabled { get; set; } = true;

    /// <summary>A visitor session lasts this long and is renewed while it is used.</summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Renewal is written at most this often.</summary>
    public TimeSpan SessionTouchInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Signed identity tokens may be valid at most this long (exp − iat).</summary>
    public TimeSpan IdentityTokenMaxLifetime { get; set; } = TimeSpan.FromHours(1);

    public int AnonymousSessionsPerHourPerAddress { get; set; } = 5;

    public int MessagesPerMinute { get; set; } = 20;

    /// <summary>Phase 60: how long after its last activity a resolved case can still be resumed by a signed-in visitor.</summary>
    public TimeSpan CaseResumeWindow { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Phase 176: after so many answers in one conversation, the assistant hands over to people.</summary>
    public int AssistantAnswersPerConversation { get; set; } = 30;

    /// <summary>Phase 176: an assistant that has not answered by then hands over to people.</summary>
    public TimeSpan AssistantTimeLimit { get; set; } = TimeSpan.FromSeconds(90);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (SessionLifetime < TimeSpan.FromMinutes(5) || SessionLifetime > TimeSpan.FromDays(365) || SessionTouchInterval <= TimeSpan.Zero)
        {
            errors.Add("Widgets:SessionLifetime must be 5 minutes to 365 days and SessionTouchInterval positive.");
        }

        if (IdentityTokenMaxLifetime < TimeSpan.FromMinutes(1) || IdentityTokenMaxLifetime > TimeSpan.FromDays(1))
        {
            errors.Add("Widgets:IdentityTokenMaxLifetime must be between 1 minute and 1 day.");
        }

        if (AnonymousSessionsPerHourPerAddress is < 1 or > 10000 || MessagesPerMinute is < 1 or > 1000)
        {
            errors.Add("Widgets:AnonymousSessionsPerHourPerAddress must be 1-10000 and MessagesPerMinute 1-1000.");
        }

        if (CaseResumeWindow < TimeSpan.Zero || CaseResumeWindow > TimeSpan.FromDays(365))
        {
            errors.Add("Widgets:CaseResumeWindow must be 0 to 365 days.");
        }

        if (AssistantAnswersPerConversation is < 1 or > 1000 || AssistantTimeLimit < TimeSpan.FromSeconds(1) || AssistantTimeLimit > TimeSpan.FromMinutes(10))
        {
            errors.Add("Widgets:AssistantAnswersPerConversation must be 1-1000 and AssistantTimeLimit 1 second to 10 minutes.");
        }

        return errors;
    }
}

public interface IWidgetStore
{
    void Add(Widget widget);

    void Add(Visitor visitor);

    void Add(VisitorSession session);

    /// <summary>Phase 57: records that the widget loaded on <paramref name="origin"/> (an allowed, normalized origin).</summary>
    Task RecordInstallationSeenAsync(Guid widgetId, string origin, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<WidgetInstallation>> ListInstallationsAsync(Guid widgetId, CancellationToken cancellationToken);

    Task<Widget?> FindAsync(Guid widgetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Widget>> ListForOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> ListResponderIdsAsync(Guid widgetId, CancellationToken cancellationToken);

    Task ReplaceRespondersAsync(Guid widgetId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    Task<Visitor?> FindVisitorAsync(Guid visitorId, CancellationToken cancellationToken);

    Task<Visitor?> FindVisitorBySubjectAsync(Guid widgetId, string subject, CancellationToken cancellationToken);

    Task<VisitorSession?> FindSessionByHashAsync(string tokenHash, CancellationToken cancellationToken);

    Task<VisitorSession?> FindSessionAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>The visitor's current website conversation (Phase 60: the case the widget shows), if any.</summary>
    Task<Guid?> FindConversationIdAsync(Guid widgetId, Guid visitorUserId, CancellationToken cancellationToken);

    /// <summary>Phase 61: the widget whose support email address this is (lower case).</summary>
    Task<Widget?> FindByInboundEmailAsync(string address, CancellationToken cancellationToken);

    /// <summary>Phase 61: the email visitor of this widget with this sender address.</summary>
    Task<Visitor?> FindEmailVisitorAsync(Guid widgetId, string email, CancellationToken cancellationToken);

    Task<Visitor?> FindVisitorByUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Phase 60: every website conversation of this widget the visitor takes part in.</summary>
    Task<IReadOnlyList<Guid>> ListConversationIdsAsync(Guid widgetId, Guid visitorUserId, CancellationToken cancellationToken);

    /// <summary>Phase 60: makes <paramref name="conversationId"/> the visitor's current case (null: the next message starts a new one).</summary>
    Task SetCurrentConversationAsync(Guid visitorId, Guid? conversationId, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Protects widget signing secrets at rest (Data Protection in production).</summary>
public interface IWidgetSecretProtector
{
    string Protect(string secret);

    string Unprotect(string protectedSecret);
}

/// <summary>Creates the stand-in accounts visitors take part in conversations with.</summary>
public interface IVisitorAccounts
{
    Task CreateAsync(Guid userId, string displayName, string language, CancellationToken cancellationToken);

    Task RenameAsync(Guid userId, string displayName, CancellationToken cancellationToken);

    /// <summary>A returning customer uses the chat window in this language now.</summary>
    Task ChangeLanguageAsync(Guid userId, string language, CancellationToken cancellationToken);

    /// <summary>The language of the visitor's chat window, see <see cref="Widget.VisitorLanguage"/>.</summary>
    Task<string> GetLanguageAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Claims of a verified host-signed identity token.</summary>
/// <param name="Details">Phase 176: from the claim <c>details</c>.</param>
public sealed record VerifiedIdentity(string Subject, string Name, string? Email, IReadOnlyList<VisitorDetail> Details);

/// <summary>
/// Verifies identity tokens signed by a host server (owner decision: HS256 JWT with the widget's
/// secret). Requirements: header <c>alg</c> exactly HS256; constant-time signature check;
/// <c>aud</c> equal to the widget id; <c>sub</c> present; <c>exp</c> in the future, <c>iat</c> not
/// in the future, and a total validity no longer than the configured maximum. Anything else fails.
/// </summary>
public static class IdentityTokens
{
    public static VerifiedIdentity? Verify(string? token, string secret, Guid widgetId, DateTimeOffset now, TimeSpan maxLifetime)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
        {
            return null;
        }

        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            using var header = JsonDocument.Parse(Base64UrlDecode(parts[0]));
            if (!header.RootElement.TryGetProperty("alg", out var alg) || alg.GetString() != "HS256")
            {
                return null;
            }

            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"));
            if (!CryptographicOperations.FixedTimeEquals(expected, Base64UrlDecode(parts[2])))
            {
                return null;
            }

            using var payload = JsonDocument.Parse(Base64UrlDecode(parts[1]));
            var claims = payload.RootElement;
            var audience = claims.TryGetProperty("aud", out var aud) ? aud.ValueKind switch
            {
                JsonValueKind.String => [aud.GetString()],
                JsonValueKind.Array => aud.EnumerateArray().Select(a => a.GetString()).ToArray(),
                _ => [],
            } : [];
            if (!audience.Contains(widgetId.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            if (!claims.TryGetProperty("exp", out var expClaim) || !expClaim.TryGetInt64(out var exp)
                || !claims.TryGetProperty("iat", out var iatClaim) || !iatClaim.TryGetInt64(out var iat))
            {
                return null;
            }

            var skew = TimeSpan.FromMinutes(1);
            var issued = DateTimeOffset.FromUnixTimeSeconds(iat);
            var expires = DateTimeOffset.FromUnixTimeSeconds(exp);
            if (expires <= now || issued > now + skew || expires - issued > maxLifetime)
            {
                return null;
            }

            var subject = claims.TryGetProperty("sub", out var sub) && sub.ValueKind == JsonValueKind.String ? sub.GetString()?.Trim() : null;
            if (string.IsNullOrEmpty(subject) || subject.Length > Visitor.SubjectMaxLength)
            {
                return null;
            }

            var name = claims.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()?.Trim() : null;
            var email = claims.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()?.Trim() : null;
            return new VerifiedIdentity(subject, string.IsNullOrEmpty(name) ? subject : name[..Math.Min(name.Length, 80)], string.IsNullOrEmpty(email) ? null : email[..Math.Min(email.Length, 254)],
                claims.TryGetProperty("details", out var details) ? ReadDetails(details) : []);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// An object of names with a text, a number, true or false. Like the name and the address, what is
    /// too long is cut and what does not fit is left out: a detail must not keep anybody from the chat.
    /// </summary>
    private static List<VisitorDetail> ReadDetails(JsonElement claim)
    {
        var details = new List<VisitorDetail>();
        foreach (var item in claim.ValueKind == JsonValueKind.Object ? claim.EnumerateObject().ToList() : [])
        {
            var name = Line(item.Name, VisitorDetail.NameMaxLength);
            var value = item.Value.ValueKind switch
            {
                JsonValueKind.String => Line(item.Value.GetString()!, VisitorDetail.ValueMaxLength),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => Line(item.Value.GetRawText(), VisitorDetail.ValueMaxLength),
                _ => string.Empty,
            };
            if (name.Length > 0 && value.Length > 0 && details.Count < VisitorDetail.MaxCount && !details.Any(d => d.Name == name))
            {
                details.Add(new VisitorDetail(name, value));
            }
        }

        return details;

        static string Line(string text, int length)
        {
            var line = string.Join(' ', new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return line.Length <= length ? line : line[..(char.IsHighSurrogate(line[length - 1]) ? length - 1 : length)];
        }
    }

    /// <summary>Creates a token the way a host server would (for tests and the documentation's example).</summary>
    public static string Sign(string secret, Guid widgetId, string subject, string? name, string? email, DateTimeOffset issuedAt, TimeSpan lifetime,
        IReadOnlyDictionary<string, object?>? details = null)
    {
        var header = Base64UrlEncode("""{"alg":"HS256","typ":"JWT"}"""u8.ToArray());
        var payload = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["sub"] = subject,
            ["name"] = name,
            ["email"] = email,
            ["aud"] = widgetId.ToString(),
            ["iat"] = issuedAt.ToUnixTimeSeconds(),
            ["exp"] = (issuedAt + lifetime).ToUnixTimeSeconds(),
            ["details"] = details,
        }));
        var signature = Base64UrlEncode(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.ASCII.GetBytes($"{header}.{payload}")));
        return $"{header}.{payload}.{signature}";
    }

    public static string Base64UrlEncode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded += (padded.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            0 => string.Empty,
            _ => throw new FormatException("Invalid base64url."),
        };
        return Convert.FromBase64String(padded);
    }
}

/// <summary>
/// Visitor abuse limits (Phase 10). Phase 21: counted through <see cref="Common.IRateCounter"/>,
/// so with several API instances the limits are shared (Redis) instead of per instance.
/// </summary>
public sealed class VisitorRateLimiter(Common.IRateCounter counter)
{
    /// <summary>Counts an event for <paramref name="key"/>; false when the limit within <paramref name="window"/> is reached.</summary>
    public bool TryAcquire(string key, int limit, TimeSpan window) => counter.TryAcquire($"visitor:{key}", limit, window);
}
