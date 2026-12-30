using Audorix.Ruentis.Contracts.V1.Users;

namespace Audorix.Ruentis.Contracts.V1.Organizations;

/// <summary>Organization roles on the wire: <c>owner</c>, <c>administrator</c>, <c>member</c>.</summary>
public static class OrganizationRoles
{
    public const string Owner = "owner";
    public const string Administrator = "administrator";
    public const string Member = "member";
}

/// <summary>Workspace roles on the wire: <c>administrator</c>, <c>member</c>.</summary>
public static class WorkspaceRoles
{
    public const string Administrator = "administrator";
    public const string Member = "member";
}

/// <param name="SupportAgent">The caller holds the Support Agent role (Phase 11).</param>
/// <param name="GuestsEnabled">Organization setting: guests may be invited to channels.</param>
/// <param name="ChannelCreation"><c>members</c> or <c>administrators</c>.</param>
/// <param name="PhotoUrl">The organization's square picture (null: show its initials); the address changes with every new picture.</param>
/// <param name="BannerUrl">The wide background image of its header (null: none).</param>
/// <param name="TwoStepFrom">Members need two-step sign-in from this day on, UTC (Phase 156); null: not required.</param>
/// <param name="TwoStepByProvider">Signing in with Google, Microsoft, Apple or the organization's own sign-in is enough for it.</param>
public sealed record OrganizationResponse(
    Guid Id, string Name, string MyRole, DateTimeOffset CreatedAtUtc, IReadOnlyList<string> MyPermissions,
    bool SupportAgent = false, bool GuestsEnabled = true, string ChannelCreation = "members",
    string? PhotoUrl = null, string? BannerUrl = null, bool PrivateChatsRequireSharedTeam = false,
    DateOnly? TwoStepFrom = null, bool TwoStepByProvider = true);

/// <summary>Organization-specific configuration (Phase 11). Null fields stay unchanged.</summary>
public sealed record UpdateOrganizationSettingsRequest(bool? GuestsEnabled, string? ChannelCreation, bool? PrivateChatsRequireSharedTeam = null);

/// <param name="From">The first day it is required, UTC; may stay out when a day is already set.</param>
/// <param name="ByProvider">Null: unchanged.</param>
public sealed record OrganizationTwoStepRequest(bool Required, DateOnly? From = null, bool? ByProvider = null);

public sealed record AddOrganizationDomainRequest(string? Domain);

public sealed record OrganizationDomainResponse(Guid Id, string Domain, string TxtRecordName, string TxtRecordValue, bool Verified, DateTimeOffset CreatedAtUtc, DateTimeOffset? VerifiedAtUtc);

public sealed record SetAutomaticEnrollmentRequest(bool Enabled);

public sealed record AutomaticEnrollmentResponse(bool Enabled);

public sealed record ConfigureOrganizationSsoRequest(string? Issuer, string? ClientId, string? ClientSecret);

public sealed record OrganizationSsoResponse(bool Configured, string? Issuer, string? ClientId, bool ClientSecretConfigured);

public sealed record SetSupportAgentRequest(bool SupportAgent);

public sealed record RenameWorkspaceRequest(string? Name);

public sealed record ChangeWorkspaceRoleRequest(string? Role);

public sealed record CreateOrganizationRequest(string? Name);

public sealed record UpdateOrganizationRequest(string? Name);

/// <param name="TwoStep"><c>on</c>, <c>off</c> or <c>provider</c> (no password: the second step of their sign-in service). In the member list, for those who manage members.</param>
public sealed record OrganizationMemberResponse(UserSummaryResponse User, string Role, DateTimeOffset JoinedAtUtc, bool SupportAgent = false,
    string? TwoStep = null);

/// <summary>Invitations are only included for members allowed to manage membership.</summary>
public sealed record OrganizationMembersResponse(IReadOnlyList<OrganizationMemberResponse> Members, IReadOnlyList<InvitationResponse>? Invitations);

public sealed record InvitationResponse(Guid Id, string Email, string Role, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc);

public sealed record CreateInvitationRequest(string? Email, string? Role);

public sealed record ChangeMemberRoleRequest(string? Role);

/// <summary>An invitation addressed to the signed-in user's confirmed email address.</summary>
public sealed record MyInvitationResponse(
    Guid Id, Guid OrganizationId, string OrganizationName, string Role, UserSummaryResponse? InvitedBy, DateTimeOffset ExpiresAtUtc);

public sealed record WorkspaceResponse(Guid Id, Guid OrganizationId, string Name, string? MyRole, DateTimeOffset CreatedAtUtc);

public sealed record CreateWorkspaceRequest(string? Name);

public sealed record WorkspaceMemberResponse(UserSummaryResponse User, string Role, DateTimeOffset JoinedAtUtc);

public sealed record AddWorkspaceMemberRequest(Guid UserId, string? Role);

/// <summary>Confirms deleting an organization by repeating its name (Phase 13).</summary>
public sealed record DeleteOrganizationRequest(string? ConfirmName);
