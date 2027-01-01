namespace Audorix.Ruentis.Contracts.V1.Users;

/// <summary>The signed-in user's own account, profile and preferences.</summary>
public sealed record CurrentUserResponse(
    Guid Id,
    string Email,
    bool EmailConfirmed,
    string DisplayName,
    AvatarResponse Avatar,
    UserPreferencesResponse Preferences,
    bool HasPassword,
    IReadOnlyList<string> ExternalProviders,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    string? Handle = null,
    TwoStepRuleResponse? TwoStepRule = null);

/// <summary>Two-step sign-in is required of the person, and this session does not have it (Phase 156).</summary>
/// <param name="Action"><c>setUp</c>, <c>signInAgain</c> (it is on, or their sign-in service is enough, but this session was not started that way) or <c>addPassword</c> (first set a password, with "Forgot password").</param>
/// <param name="From">The first day it is required, UTC; the earliest of the rules.</param>
/// <param name="AppBlocked">An organization's rule is in force: everything but the person's own account answers 403 <c>two_step_setup_required</c>.</param>
/// <param name="AdministrationBlocked">The same for the administration of the installation.</param>
/// <param name="ForAdministrators">One of the rules is the one for administrators of the installation.</param>
public sealed record TwoStepRuleResponse(
    string Action, DateOnly From, bool AppBlocked, bool AdministrationBlocked, bool ForAdministrators, IReadOnlyList<TwoStepRuleOrganizationResponse> Organizations);

public sealed record TwoStepRuleOrganizationResponse(Guid Id, string Name, DateOnly From, bool Due);

/// <summary>Another user as shown to the caller. Never includes the email address.</summary>
/// <param name="Deleted">The account was deleted; show a localized "Deleted user" instead of <paramref name="DisplayName"/>.</param>
/// <param name="Bot">Not a person but a bot of the organization; show a "Bot" label with the name (Phase 170).</param>
/// <param name="Ai">An AI assistant: show "AI" instead of "Bot" (Phase 96).</param>
public sealed record UserSummaryResponse(Guid Id, string DisplayName, AvatarResponse Avatar, bool Deleted = false, bool Bot = false, bool Ai = false);

/// <summary>Two-step sign-in of the signed-in account (Phase 155).</summary>
/// <param name="Available">False for accounts without a password: they use the second step of their sign-in provider.</param>
public sealed record TwoStepStateResponse(bool Available, bool Enabled, int RecoveryCodesLeft);

/// <summary>A device that is not asked for a code when signing in (Phase 157).</summary>
/// <param name="Description">For example "Firefox on Windows".</param>
/// <param name="UntilUtc">From then on it is asked again.</param>
/// <param name="Current">The device this request comes from.</param>
public sealed record RememberedDeviceResponse(Guid Id, string Description, DateTimeOffset LastSignInAtUtc, DateTimeOffset UntilUtc, bool Current);

public sealed record BeginTwoStepRequest(string? Password);

/// <param name="Key">For typing into the authenticator app.</param>
/// <param name="Address">The <c>otpauth://</c> address to show as a QR code.</param>
/// <param name="Ticket">Send it back with the first code, within 15 minutes.</param>
public sealed record TwoStepSetupResponse(string Key, string Address, string Ticket);

public sealed record EnableTwoStepRequest(string? Ticket, string? Code);

/// <param name="Code">A code from the authenticator app or a recovery code.</param>
public sealed record ConfirmTwoStepRequest(string? Password, string? Code);

/// <summary>A passkey or security key of the signed-in person (Phase 158).</summary>
/// <param name="Synced">A password manager or cloud account keeps it, so it works on the person's other devices too.</param>
public sealed record PasskeyResponse(string Id, string Name, DateTimeOffset CreatedAtUtc, bool Synced);

/// <param name="Code">With two-step sign-in: a code from the authenticator app or a recovery code.</param>
public sealed record ConfirmPasskeyRequest(string? Password, string? Code = null);

public sealed record RenamePasskeyRequest(string? Name);

/// <summary>Shown once: each code signs in one time without the phone.</summary>
public sealed record RecoveryCodesResponse(IReadOnlyList<string> Codes);

/// <summary>What deleting the signed-in account involves (Phase 13).</summary>
/// <param name="CanDelete">False while <paramref name="BlockingOrganizations"/> is not empty or the account is the last administrator.</param>
/// <param name="BlockingOrganizations">Organizations the user is the only owner of: hand them over first.</param>
/// <param name="LastAdministrator">The account is the installation's only enabled administrator.</param>
/// <param name="RequiresPassword">Confirm with the password; otherwise (external sign-in only) type the email address.</param>
public sealed record AccountDeletionCheckResponse(
    bool CanDelete, IReadOnlyList<DeletionBlockerResponse> BlockingOrganizations, bool LastAdministrator, bool RequiresPassword);

public sealed record DeletionBlockerResponse(Guid OrganizationId, string Name);

/// <summary>Confirms deleting the signed-in account: the current password, or the account email for external-only accounts.</summary>
public sealed record DeleteAccountRequest(string? Password, string? ConfirmEmail);

/// <summary>Generated avatar. Image upload arrives with the storage module (Phase 7).</summary>
/// <param name="PhotoUrl">The profile photo (signed-in people only; the address changes with every new photo), or null for initials.</param>
public sealed record AvatarResponse(string Initials, string? PhotoUrl = null, string? GeneratedStyle = null, string? GeneratedSeed = null);

/// <summary>Sets a locally rendered generated avatar; null style and seed restores initials.</summary>
public sealed record UpdateAvatarRequest(string? Style, string? Seed);

/// <param name="Platform"><c>website</c>, <c>github</c>, <c>linkedin</c>, <c>youtube</c>, <c>instagram</c> or <c>x</c>.</param>
/// <param name="Visibility"><c>contacts</c> or <c>only_me</c>.</param>
public sealed record ProfileLinkResponse(string Platform, string Url, string Visibility);

/// <param name="Links">In order; replaces all links (at most 10).</param>
public sealed record ReplaceProfileLinksRequest(IReadOnlyList<ProfileLinkRequest>? Links);

public sealed record ProfileLinkRequest(string? Platform, string? Url, string? Visibility);

/// <param name="Theme"><c>system</c>, <c>light</c> or <c>dark</c>.</param>
/// <param name="DesktopNotifications">Browser notifications switched on (each browser also asks for permission).</param>
/// <param name="NotificationPreviews">Desktop notifications may include message text.</param>
/// <param name="EmailNotifications"><c>batched</c> (default: soon after messages stay unread, at most hourly), <c>daily</c> or <c>off</c> (Phase 15).</param>
/// <param name="ShareEmailWithContacts">Contacts see the email address in your profile drawer (off by default).</param>
/// <param name="QuietHours">Phase 66: when push and desktop notifications stay silent and unread-message emails wait.</param>
/// <param name="SupportAssignmentAlerts">Phase 66: a separate alert when a support case is assigned to you.</param>
/// <param name="TranslationLanguage">Phase 89: the language messages are translated into; null is the display language.</param>
public sealed record UserPreferencesResponse(
    string UiLanguage, string Theme = "system", bool DesktopNotifications = false, bool NotificationPreviews = true, string EmailNotifications = "batched",
    bool ShareEmailWithContacts = false, QuietHoursResponse? QuietHours = null, bool SupportAssignmentAlerts = true, string? TranslationLanguage = null);

/// <param name="Start">Local time <c>HH:mm</c>; a period that ends before it starts runs past midnight.</param>
/// <param name="TimeZone">IANA time zone id, for example <c>Europe/Madrid</c>.</param>
public sealed record QuietHoursResponse(bool Enabled, string Start, string End, string? TimeZone);

/// <param name="Start">Local time <c>HH:mm</c>.</param>
/// <param name="End">Local time <c>HH:mm</c>; earlier than <paramref name="Start"/> runs past midnight.</param>
/// <param name="TimeZone">IANA time zone id (required when enabled), usually the browser's.</param>
public sealed record QuietHoursRequest(bool Enabled, string? Start, string? End, string? TimeZone);

/// <param name="Handle">New Display ID (unique; 3-30 of a-z, 0-9, dots and underscores; a leading @ is ignored); null keeps it.</param>
public sealed record UpdateProfileRequest(string? DisplayName, string? Handle = null);

/// <summary>Null fields are left unchanged.</summary>
/// <param name="TranslationLanguage">A listed language, or <c>display</c> to follow the display language.</param>
public sealed record UpdatePreferencesRequest(
    string? UiLanguage, string? Theme = null, bool? DesktopNotifications = null, bool? NotificationPreviews = null, string? EmailNotifications = null,
    bool? ShareEmailWithContacts = null, QuietHoursRequest? QuietHours = null, bool? SupportAssignmentAlerts = null, string? TranslationLanguage = null);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
