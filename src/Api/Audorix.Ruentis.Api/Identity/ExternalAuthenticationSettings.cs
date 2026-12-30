namespace Audorix.Ruentis.Api.Identity;

/// <summary>
/// OAuth/OpenID Connect providers bound from <c>Authentication</c>. A provider is enabled only
/// when all its values are configured (client id and secret; for Apple see <see cref="AppleProviderSettings"/>); disabled providers do not affect local sign-in.
/// Register redirect URIs as <c>{public origin}/api/v1/auth/external/signin-google</c>,
/// <c>…/signin-microsoft</c> and <c>…/signin-apple</c>.
/// </summary>
public sealed class ExternalAuthenticationSettings
{
    public const string SectionName = "Authentication";

    public OAuthProviderSettings Google { get; set; } = new();

    public OAuthProviderSettings Microsoft { get; set; } = new();

    public AppleProviderSettings Apple { get; set; } = new();

    public IReadOnlyList<string> EnabledProviders =>
        ExternalProviders.All.Where(p => p.Name switch
        {
            "google" => Google.IsEnabled,
            "microsoft" => Microsoft.IsEnabled,
            "apple" => Apple.IsEnabled,
            _ => false,
        }).Select(p => p.Name).ToList();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Google.IsPartiallyConfigured)
        {
            errors.Add("Authentication:Google:ClientId and Authentication:Google:ClientSecret must be set together.");
        }

        if (Microsoft.IsPartiallyConfigured)
        {
            errors.Add("Authentication:Microsoft:ClientId and Authentication:Microsoft:ClientSecret must be set together.");
        }

        if (Apple.IsPartiallyConfigured)
        {
            errors.Add("Authentication:Apple:ClientId, TeamId, KeyId and PrivateKey must be set together.");
        }
        else if (Apple.IsEnabled && !Apple.HasUsableKey)
        {
            errors.Add("Authentication:Apple:PrivateKey is not a usable key. Give the contents of the .p8 file from the Apple developer account.");
        }

        return errors;
    }
}

public sealed class OAuthProviderSettings
{
    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public bool IsEnabled => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    internal bool IsPartiallyConfigured => string.IsNullOrWhiteSpace(ClientId) != string.IsNullOrWhiteSpace(ClientSecret);
}

public sealed record ExternalProvider(string Name, string Scheme, string CallbackPath)
{
    /// <summary>
    /// Whether the provider says that the address belongs to the person (Phase 163). Microsoft does not: whoever
    /// runs a Microsoft organization can enter any address for its people, so they confirm it by email first.
    /// Apple's unconfirmed addresses never get this far.
    /// </summary>
    internal bool VouchesForEmail(System.Security.Claims.ClaimsPrincipal principal) => Name switch
    {
        "google" => string.Equals(principal.FindFirst(EmailVerifiedClaim)?.Value, "true", StringComparison.OrdinalIgnoreCase),
        "apple" => true,
        _ => false,
    };

    internal const string EmailVerifiedClaim = "email_verified";
}

public static class ExternalProviders
{
    public static ExternalProvider Google { get; } = new("google", "Google", "/api/v1/auth/external/signin-google");

    public static ExternalProvider Microsoft { get; } = new("microsoft", "Microsoft", "/api/v1/auth/external/signin-microsoft");

    public static ExternalProvider Apple { get; } = new("apple", "Apple", "/api/v1/auth/external/signin-apple");

    public static IReadOnlyList<ExternalProvider> All { get; } = [Google, Microsoft, Apple];

    public static ExternalProvider? Find(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public static ExternalProvider? FindByScheme(string? scheme) =>
        All.FirstOrDefault(p => string.Equals(p.Scheme, scheme, StringComparison.Ordinal));
}
