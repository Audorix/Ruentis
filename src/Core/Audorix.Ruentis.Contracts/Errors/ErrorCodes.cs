namespace Audorix.Ruentis.Contracts.Errors;

/// <summary>
/// Stable machine-readable error codes carried in the <c>code</c> member of RFC 9457
/// problem responses. Codes are part of the public contract: add new ones, never rename.
/// Validation failures (<see cref="ValidationFailed"/>) also carry an <c>errors</c> object
/// mapping request fields to arrays of field-level codes (for example <c>password_too_short</c>).
/// </summary>
public static class ErrorCodes
{
    public const string BadRequest = "bad_request";
    public const string ValidationFailed = "validation_failed";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not_found";
    public const string MethodNotAllowed = "method_not_allowed";
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string Conflict = "conflict";
    public const string TooManyRequests = "too_many_requests";
    public const string DomainRuleViolation = "domain_rule_violation";
    public const string ServiceUnavailable = "service_unavailable";
    public const string InternalError = "internal_error";

    // Identity and authentication (Phase 2)
    public const string CsrfTokenInvalid = "csrf_token_invalid";
    public const string InvalidCredentials = "invalid_credentials";

    /// <summary>The password is right; sign in again with the code from the authenticator app as well (Phase 155).</summary>
    public const string PasskeyNotAccepted = "passkey_not_accepted";
    public const string TwoStepRequired = "two_step_required";
    public const string TwoStepCodeInvalid = "two_step_code_invalid";
    /// <summary>403: a rule asks for two-step sign-in, and this session does not have it (Phase 156).</summary>
    public const string TwoStepSetupRequired = "two_step_setup_required";
    public const string TwoStepLocked = "two_step_locked";
    public const string EmailNotConfirmed = "email_not_confirmed";
    public const string InvalidOrExpiredToken = "invalid_or_expired_token";
    public const string RegistrationDisabled = "registration_disabled";
    public const string CaptchaFailed = "captcha_failed";
    public const string CaptchaUnavailable = "captcha_unavailable";
    /// <summary>The outgoing mail service did not accept a message (the code clients see stays <c>email_unavailable</c>).</summary>
    public const string MailDeliveryUnavailable = "email_unavailable";
    public const string ExternalProviderNotEnabled = "external_provider_not_enabled";

    /// <summary>The code from the phone's browser is unknown, used, too old or not for this app (Phase 134).</summary>
    public const string AppSignInInvalid = "app_sign_in_invalid";

    /// <summary>No organization signs in addresses of this email domain (Phase 134).</summary>
    public const string OrganizationSsoNotFound = "organization_sso_not_found";
    public const string OrganizationSsoConnectInvalid = "organization_sso_connect_invalid";
    public const string DeviceNotFound = "device_not_found";
    public const string SessionNotFound = "session_not_found";

    /// <summary>503: an installed module waits for its database or is still starting (Phase 173).</summary>
    public const string ModuleUnavailable = "module_unavailable";

    // Setup wizard
    public const string SetupRequired = "setup_required";
    public const string SetupTokenInvalid = "setup_token_invalid";
    public const string SetupAlreadyCompleted = "setup_already_completed";
    public const string SetupAdministratorExists = "setup_administrator_exists";
    public const string SetupSettingsInvalid = "setup_settings_invalid";
    public const string SetupDatabaseUnavailable = "setup_database_unavailable";
    public const string SetupInProgress = "setup_in_progress";
}
