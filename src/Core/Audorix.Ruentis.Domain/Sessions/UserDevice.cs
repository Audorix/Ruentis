namespace Audorix.Ruentis.Domain.Sessions;

/// <summary>
/// A browser or phone on which a person signed in before (Phase 157). It proves itself with a secret
/// in a cookie; only the hash of the secret is stored. It can be remembered: then signing in with the
/// password does not ask for a code there for a limited time.
/// </summary>
public sealed class UserDevice
{
    public const int SecretHashLength = 64;

    private UserDevice(Guid id, Guid userId, string secretHash, string description, DateTimeOffset createdAtUtc)
    {
        Id = id;
        UserId = userId;
        SecretHash = secretHash;
        Description = description;
        CreatedAtUtc = createdAtUtc;
        LastSignInAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>SHA-256 of the secret, in lower-case hexadecimal.</summary>
    public string SecretHash { get; private set; }

    /// <summary>As for sessions: for example "Firefox on Windows", never the raw user agent or IP.</summary>
    public string Description { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset LastSignInAtUtc { get; private set; }

    /// <summary>When the person gave a code here and asked not to be asked again; null when not remembered.</summary>
    public DateTimeOffset? RememberedAtUtc { get; private set; }

    public static UserDevice Create(Guid id, Guid userId, string secretHash, string description, DateTimeOffset nowUtc)
    {
        if (id == Guid.Empty || userId == Guid.Empty)
        {
            throw new DomainRuleException("device_identity_required", "Device and user identifiers are required.");
        }

        if (secretHash is not { Length: SecretHashLength })
        {
            throw new DomainRuleException("device_secret_invalid", "The hash of the device's secret is required.");
        }

        return new UserDevice(id, userId, secretHash, Shorten(description), nowUtc);
    }

    /// <summary>The person signed in here again, perhaps with a newer browser.</summary>
    public void SignedIn(string description, DateTimeOffset nowUtc)
    {
        Description = Shorten(description);
        LastSignInAtUtc = nowUtc;
    }

    public void Remember(DateTimeOffset nowUtc) => RememberedAtUtc = nowUtc;

    public void Forget() => RememberedAtUtc = null;

    /// <summary>The time counts from the last code, not from the last sign-in. No days: nothing is remembered.</summary>
    public bool IsRemembered(int days, DateTimeOffset nowUtc) => days > 0 && RememberedAtUtc is { } at && nowUtc < at.AddDays(days);

    private static string Shorten(string description)
    {
        var text = string.IsNullOrWhiteSpace(description) ? "Unknown client" : description.Trim();
        return text.Length > UserSession.DescriptionMaxLength ? text[..UserSession.DescriptionMaxLength] : text;
    }
}
