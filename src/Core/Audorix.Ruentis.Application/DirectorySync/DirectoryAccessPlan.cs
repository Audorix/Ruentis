using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Application.DirectorySync;

/// <param name="Administrator">In the workspace.</param>
public sealed record DirectoryRuleWorkspace(Guid WorkspaceId, bool Administrator);

/// <summary>What a directory group gives.</summary>
public sealed record DirectoryRule(bool Administrator, Guid? AccessGroupId, IReadOnlyList<DirectoryRuleWorkspace> Workspaces)
{
    public static readonly DirectoryRule Nothing = new(false, null, []);

    public bool IsEmpty => !Administrator && AccessGroupId is null && Workspaces.Count == 0;

    /// <summary>In the order in which it has to be given: a workspace before its administration.</summary>
    public IEnumerable<DirectoryAccess> Gives(Guid organizationId)
    {
        if (Administrator)
        {
            yield return new(DirectoryAccessKind.Administrator, organizationId);
        }

        if (AccessGroupId is { } accessGroupId)
        {
            yield return new(DirectoryAccessKind.AccessGroup, accessGroupId);
        }

        foreach (var workspace in Workspaces)
        {
            yield return new(DirectoryAccessKind.Workspace, workspace.WorkspaceId);
            if (workspace.Administrator)
            {
                yield return new(DirectoryAccessKind.WorkspaceAdministrator, workspace.WorkspaceId);
            }
        }
    }
}

/// <summary>What an active member has now, and what of it came from the directory.</summary>
public sealed record DirectoryMemberAccess(
    OrganizationMember Member, IReadOnlyList<WorkspaceMember> Workspaces, IReadOnlySet<Guid> AccessGroupIds,
    IReadOnlyList<DirectoryGrant> Grants, IReadOnlySet<Guid> DirectoryGroupIds)
{
    public Guid UserId => Member.UserId;

    public bool Has(DirectoryAccess access) => access.Kind switch
    {
        DirectoryAccessKind.Administrator => Member.Role is OrganizationRole.Administrator or OrganizationRole.Owner,
        DirectoryAccessKind.AccessGroup => AccessGroupIds.Contains(access.TargetId),
        DirectoryAccessKind.Workspace => Workspaces.Any(w => w.WorkspaceId == access.TargetId && w.IsActive),
        _ => Workspaces.Any(w => w.WorkspaceId == access.TargetId && w is { IsActive: true, Role: WorkspaceRole.Administrator }),
    };
}

/// <param name="Give">False: it is taken away.</param>
public sealed record DirectoryAccessChange(Guid UserId, DirectoryAccess Access, bool Give);

/// <summary>Works out what has to change. The preview and the change itself use the same plan (Phase 165, ADR-070).</summary>
public static class DirectoryAccessPlan
{
    /// <param name="rules">Of every directory group of the organization that gives something.</param>
    public static IReadOnlyList<DirectoryAccessChange> For(DirectoryMemberAccess member, IReadOnlyDictionary<Guid, DirectoryRule> rules)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(rules);
        var wanted = member.DirectoryGroupIds.Order().Where(rules.ContainsKey).SelectMany(id => rules[id].Gives(member.Member.OrganizationId)).Distinct().ToList();
        // An owner stays an owner, also when a group made them an administrator before.
        var taken = member.Grants.Select(g => g.Access).Where(a => !wanted.Contains(a) && member.Has(a)
            && !(a.Kind == DirectoryAccessKind.Administrator && member.Member.Role == OrganizationRole.Owner));
        return
        [
            .. taken.OrderByDescending(a => a.Kind).ThenBy(a => a.TargetId).Select(a => new DirectoryAccessChange(member.UserId, a, false)),
            .. wanted.Where(a => !member.Has(a)).Select(a => new DirectoryAccessChange(member.UserId, a, true)),
        ];
    }
}
