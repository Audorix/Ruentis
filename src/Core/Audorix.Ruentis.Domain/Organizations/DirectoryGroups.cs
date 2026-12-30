namespace Audorix.Ruentis.Domain.Organizations;

/// <summary>
/// A group of the organization's directory (Phase 165, ADR-070). It gives its people nothing until an owner says what
/// it stands for: administrator of the organization, an access group, workspaces.
/// </summary>
public sealed class DirectoryGroup
{
    public const int ValueMaxLength = 256;

    private DirectoryGroup(Guid id, Guid organizationId, long createdAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        CreatedAtTicks = createdAtTicks;
        UpdatedAtTicks = createdAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string DisplayName { get; private set; } = string.Empty;

    public string NormalizedName { get; private set; } = string.Empty;

    public string? ExternalId { get; private set; }

    /// <summary>Never owner: that is given by hand only.</summary>
    public bool GivesAdministrator { get; private set; }

    /// <summary>An access group of the organization.</summary>
    public Guid? AccessGroupId { get; private set; }

    public long CreatedAtTicks { get; private set; }

    public long UpdatedAtTicks { get; private set; }

    public static DirectoryGroup Create(Guid id, Guid organizationId, string? displayName, string? externalId, DateTimeOffset nowUtc)
    {
        var group = new DirectoryGroup(Require.Id(id), Require.Id(organizationId), Require.Utc(nowUtc).UtcTicks);
        group.Change(displayName, externalId, nowUtc);
        return group;
    }

    public static string Normalize(string value) => value.Trim().ToUpperInvariant();

    public void Change(string? displayName, string? externalId, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new DomainRuleException("directory_group_name_required", "displayName is required.");
        }

        if (new[] { displayName, externalId }.Any(v => v is not null && (v.Length > ValueMaxLength || v.Any(char.IsControl))))
        {
            throw new DomainRuleException("directory_value_invalid", $"Values can have at most {ValueMaxLength} characters and no control characters.");
        }

        (DisplayName, NormalizedName, ExternalId) = (displayName, Normalize(displayName), externalId);
        Touch(nowUtc);
    }

    public void Touch(DateTimeOffset nowUtc) => UpdatedAtTicks = Require.Utc(nowUtc).UtcTicks;

    public void Give(bool administrator, Guid? accessGroupId) => (GivesAdministrator, AccessGroupId) = (administrator, accessGroupId);
}

/// <summary>A workspace that a directory group opens.</summary>
public sealed class DirectoryGroupWorkspace
{
    private DirectoryGroupWorkspace(Guid groupId, Guid workspaceId, bool isAdministrator) =>
        (GroupId, WorkspaceId, IsAdministrator) = (groupId, workspaceId, isAdministrator);

    public Guid GroupId { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public bool IsAdministrator { get; private set; }

    public static DirectoryGroupWorkspace Create(Guid groupId, Guid workspaceId, bool isAdministrator) =>
        new(Require.Id(groupId), Require.Id(workspaceId), isAdministrator);
}

/// <summary>Who is in a directory group, as the directory sent it.</summary>
public sealed class DirectoryGroupMember
{
    private DirectoryGroupMember(Guid groupId, Guid personId) => (GroupId, PersonId) = (groupId, personId);

    public Guid GroupId { get; private set; }

    public Guid PersonId { get; private set; }

    public static DirectoryGroupMember Create(Guid groupId, Guid personId) => new(Require.Id(groupId), Require.Id(personId));
}

public enum DirectoryAccessKind
{
    /// <summary>Administrator of the organization; the target is the organization.</summary>
    Administrator = 1,

    AccessGroup = 2,

    Workspace = 3,

    WorkspaceAdministrator = 4,
}

/// <summary>Something a group gives. Compared by value.</summary>
public readonly record struct DirectoryAccess(DirectoryAccessKind Kind, Guid TargetId);

/// <summary>What a person has because of a directory group. Only this is taken away when they leave the group; what was given by hand stays.</summary>
public sealed class DirectoryGrant
{
    private DirectoryGrant(Guid organizationId, Guid userId, DirectoryAccessKind kind, Guid targetId) =>
        (OrganizationId, UserId, Kind, TargetId) = (organizationId, userId, kind, targetId);

    public Guid OrganizationId { get; private set; }

    public Guid UserId { get; private set; }

    public DirectoryAccessKind Kind { get; private set; }

    public Guid TargetId { get; private set; }

    public DirectoryAccess Access => new(Kind, TargetId);

    public static DirectoryGrant Create(Guid organizationId, Guid userId, DirectoryAccess access) =>
        new(Require.Id(organizationId), Require.Id(userId), Require.Defined(access.Kind), Require.Id(access.TargetId));
}
