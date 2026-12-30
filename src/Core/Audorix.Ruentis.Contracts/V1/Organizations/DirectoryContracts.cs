namespace Audorix.Ruentis.Contracts.V1.Organizations;

/// <param name="Address">What to enter in the directory (its "Tenant URL" or "SCIM connector base URL").</param>
/// <param name="TokenEnding">The token's last characters; null when no directory is connected.</param>
/// <param name="LastUsedAtUtc">When the directory was last here; null when never.</param>
/// <param name="People">Active members the directory manages.</param>
/// <param name="HasVerifiedDomain">A directory can be connected only with a verified domain.</param>
/// <param name="CanCreateAccounts">False while registration is closed on this installation: only people who have an account can be added.</param>
public sealed record OrganizationDirectoryResponse(
    bool Connected, string Address, string? TokenEnding, DateTimeOffset? ConnectedAtUtc, DateTimeOffset? LastUsedAtUtc,
    int People, bool HasVerifiedDomain, bool CanCreateAccounts);

/// <param name="Token">In this answer only; just a hash of it is stored.</param>
public sealed record OrganizationDirectoryTokenResponse(OrganizationDirectoryResponse Directory, string Token);

/// <summary>What a directory group gives (Phase 165). Nothing at all is allowed too.</summary>
/// <param name="Administrator">Administrator of the organization. Owners are made by hand only.</param>
public sealed record DirectoryGroupRule(bool Administrator, Guid? AccessGroupId, IReadOnlyList<DirectoryGroupRuleWorkspace>? Workspaces);

/// <param name="Administrator">In the workspace, instead of a member.</param>
public sealed record DirectoryGroupRuleWorkspace(Guid WorkspaceId, bool Administrator);

/// <param name="People">Active members in the group.</param>
public sealed record DirectoryGroupResponse(Guid Id, string Name, int People, DirectoryGroupRule Gives);

public sealed record DirectoryChoiceResponse(Guid Id, string Name);

/// <param name="AccessGroups">The organization's groups with roles, to choose from.</param>
public sealed record DirectoryGroupsResponse(
    IReadOnlyList<DirectoryGroupResponse> Groups, IReadOnlyList<DirectoryChoiceResponse> AccessGroups, IReadOnlyList<DirectoryChoiceResponse> Workspaces);

/// <param name="Access"><c>administrator</c>, <c>access_group</c>, <c>workspace</c> or <c>workspace_administrator</c>.</param>
/// <param name="Name">Of the group or the workspace; null for the organization.</param>
/// <param name="Give">False: the person loses it.</param>
public sealed record DirectoryAccessChangeResponse(string Person, string Access, string? Name, bool Give);

/// <param name="Version">Send it when saving. It holds as long as saving would do exactly this.</param>
/// <param name="Changes">The first 200; the numbers count all.</param>
public sealed record DirectoryGroupPreviewResponse(string Version, int People, int Given, int Taken, IReadOnlyList<DirectoryAccessChangeResponse> Changes);

public sealed record SaveDirectoryGroupRequest(string? Version, DirectoryGroupRule? Gives);
