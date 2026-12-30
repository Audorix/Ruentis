namespace Audorix.Ruentis.Contracts.V1.Auth;

/// <summary>Public sign-in configuration for the web app (no secrets).</summary>
/// <param name="AutoConfirmEmail">Development mode: registration creates a confirmed account and sends no email.</param>
/// <param name="BrandingRemoved">A branding removal key covers this installation: hide the copyright notice.</param>
/// <param name="AppSignIn">The server can hand a sign-in made in the phone's browser to the mobile app (Phase 134).</param>
/// <param name="PasskeyDomain">The domain passkeys belong to (Phase 158); null where browsers offer none. On any other address they do not work.</param>
/// <param name="App">Which versions of the mobile app work with this server (Phase 135).</param>
public sealed record AuthConfigurationResponse(
    bool RegistrationEnabled,
    bool RequireConfirmedEmail,
    int PasswordMinimumLength,
    CaptchaConfigurationResponse Captcha,
    IReadOnlyList<string> ExternalProviders,
    bool AutoConfirmEmail,
    bool DemoDataEnabled,
    string RegistrationMode = "open",
    bool BrandingRemoved = false,
    bool AppSignIn = false,
    AppCompatibilityResponse? App = null,
    int RememberedDeviceDays = 0,
    string? PasskeyDomain = null);

/// <summary>What the mobile app checks before it offers something (Phase 135).</summary>
/// <param name="ApiLevel">Rises with each release that adds something the app depends on.</param>
/// <param name="MinimumVersion">The oldest app version this server works with.</param>
/// <param name="NextMinimumVersion">The oldest version after the next change; null when none is planned.</param>
/// <param name="NextMinimumFrom">When that change is planned.</param>
public sealed record AppCompatibilityResponse(int ApiLevel, string MinimumVersion, string? NextMinimumVersion, DateOnly? NextMinimumFrom);

/// <summary>The organization that signs in the addresses of an email domain (Phase 134).</summary>
public sealed record OrganizationSsoSignInResponse(Guid OrganizationId, string Name);

/// <summary>The organization whose sign-in is about to be connected to the caller's account (Phase 163).</summary>
public sealed record OrganizationSsoConnectResponse(string OrganizationName);

public sealed record ConnectOrganizationSsoRequest(string? Ticket);

/// <summary>Exchanges the code the phone's browser brought back to the app for a session (Phase 134).</summary>
/// <param name="Verifier">The secret whose SHA-256 (base64url) started the sign-in.</param>
public sealed record AppSignInRequest(string? Code, string? Verifier);

/// <param name="Provider"><c>turnstile</c> or <c>none</c>.</param>
/// <param name="SiteKey">Public site key; null when no challenge is required.</param>
public sealed record CaptchaConfigurationResponse(string Provider, string? SiteKey);

/// <summary>Antiforgery token to send in <see cref="HeaderName"/> on every POST/PUT/PATCH/DELETE under <c>/api/v1/</c>.</summary>
public sealed record CsrfTokenResponse(string Token, string HeaderName);

public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName, string? Language, string? CaptchaToken);

/// <param name="Code">Two-step sign-in (Phase 155): a code from the authenticator app or a recovery code. Send it after the answer <c>two_step_required</c>.</param>
/// <param name="RememberDevice">With a code: do not ask for one on this device for the days in the configuration (Phase 157).</param>
public sealed record LoginRequest(string? Email, string? Password, bool RememberMe, string? Code = null, bool RememberDevice = false);

/// <param name="Address">Opens the mobile app, with a code that works once, for two minutes.</param>
public sealed record PasskeyAppSignInResponse(string Address);

public sealed record EmailActionRequest(string? Email, string? CaptchaToken);

/// <param name="Password">The account's password, chosen when it was created; accounts without one need none (Phase 163).</param>
public sealed record ConfirmEmailRequest(Guid UserId, string? Token, string? Password = null);

public sealed record ResetPasswordRequest(Guid UserId, string? Token, string? NewPassword);

/// <summary>Uniform response for operations that must not reveal whether an account exists.</summary>
public sealed record AcceptedResponse(string Status);

public sealed record SessionResponse(
    Guid Id,
    string Description,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastSeenAtUtc,
    DateTimeOffset ExpiresAtUtc,
    bool Persistent,
    bool Current);

public sealed record RevokedSessionsResponse(int Revoked);
