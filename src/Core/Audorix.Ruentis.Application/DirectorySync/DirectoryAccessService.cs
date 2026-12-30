using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Application.DirectorySync;

/// <param name="People">Active members in the group.</param>
public sealed record DirectoryGroupView(DirectoryGroup Group, int People, DirectoryRule Rule);

public sealed record DirectoryGroupsView(IReadOnlyList<DirectoryGroupView> Groups, IReadOnlyList<AccessGroup> AccessGroups, IReadOnlyList<Workspace> Workspaces);

/// <param name="Name">Of the access group or the workspace; null for the organization.</param>
public sealed record DirectoryAccessChangeView(UserSummary User, DirectoryAccessKind Kind, string? Name, bool Give);

/// <param name="Version">Belongs to exactly these changes; saving asks for it.</param>
/// <param name="Changes">The first ones; the numbers count all.</param>
public sealed record DirectoryRulePreview(string Version, int People, int Given, int Taken, IReadOnlyList<DirectoryAccessChangeView> Changes);

/// <summary>
/// Gives people what their directory groups stand for, and takes back what the directory gave (Phase 165, ADR-070).
/// Everything one request changes is saved together with its audit entries. The revision of the directory's connection
/// makes simultaneous requests wait for each other: the one that loses starts again with the new state.
/// </summary>
public sealed class DirectoryAccessService(
    IDirectoryStore store, IOrganizationStore organizationStore, OrganizationService organizations, IScopedAccessStore access,
    IUserDirectory users, AuditService audit, TimeProvider time)
{
    public const int PreviewSize = 200;
    private const int Attempts = 12;

    // ---- Owners ----------------------------------------------------------------------------------

    public async Task<DirectoryGroupsView> ListAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var groups = await store.ListAllGroupsAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var rules = await store.ListRulesAsync(organizationId, cancellationToken).ConfigureAwait(false);
        return new DirectoryGroupsView(
            groups.Select(g => new DirectoryGroupView(g.Group, g.People, rules.GetValueOrDefault(g.Group.Id, DirectoryRule.Nothing))).ToList(),
            await ListAccessGroupsAsync(organizationId, cancellationToken).ConfigureAwait(false),
            await organizationStore.ListWorkspacesAsync(organizationId, cancellationToken).ConfigureAwait(false));
    }

    public async Task<DirectoryRulePreview> PreviewAsync(Guid userId, Guid organizationId, Guid groupId, DirectoryRule rule, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await RequireValidAsync(organizationId, rule, cancellationToken).ConfigureAwait(false);
        await RequireGroupAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false);
        var (members, changes) = await PlanAsync(organizationId, groupId, rule, cancellationToken).ConfigureAwait(false);

        var shown = changes.Take(PreviewSize).ToList();
        var people = await users.GetSummariesAsync(shown.Select(c => c.UserId).Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        var names = (await organizationStore.ListWorkspacesAsync(organizationId, cancellationToken).ConfigureAwait(false)).ToDictionary(w => w.Id, w => w.Name);
        foreach (var accessGroup in await ListAccessGroupsAsync(organizationId, cancellationToken).ConfigureAwait(false))
        {
            names[accessGroup.Id] = accessGroup.Name;
        }

        return new DirectoryRulePreview(
            Version(rule, changes), members, changes.Count(c => c.Give), changes.Count(c => !c.Give),
            shown.Where(c => people.ContainsKey(c.UserId))
                .Select(c => new DirectoryAccessChangeView(people[c.UserId], c.Access.Kind, names.GetValueOrDefault(c.Access.TargetId), c.Give)).ToList());
    }

    /// <summary>Saves what a group gives and applies it. Only with the version of a preview that still holds.</summary>
    public async Task<DirectoryGroupView> SaveAsync(Guid userId, Guid organizationId, Guid groupId, DirectoryRule rule, string? version, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await RequireValidAsync(organizationId, rule, cancellationToken).ConfigureAwait(false);
        await ChangeAsync(organizationId, async () =>
        {
            var group = await RequireGroupAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false);
            var (_, changes) = await PlanAsync(organizationId, groupId, rule, cancellationToken).ConfigureAwait(false);
            if (Version(rule, changes) != version)
            {
                throw new ConflictException("directory_preview_outdated");
            }

            group.Give(rule.Administrator, rule.AccessGroupId);
            await store.ReplaceGroupWorkspacesAsync(groupId, rule.Workspaces, cancellationToken).ConfigureAwait(false);
            audit.Add(AuditActions.DirectoryGroupChanged, userId, "organization", organizationId.ToString(), new Dictionary<string, object?>
            {
                ["group"] = group.DisplayName, ["administrator"] = rule.Administrator, ["accessGroup"] = rule.AccessGroupId?.ToString(),
                ["workspaces"] = rule.Workspaces.Count, ["given"] = changes.Count(c => c.Give), ["taken"] = changes.Count(c => !c.Give),
            });
            return (await store.ListMemberAccessAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false),
                await RulesWithAsync(organizationId, groupId, rule, cancellationToken).ConfigureAwait(false));
        }, cancellationToken).ConfigureAwait(false);
        return (await ListAsync(userId, organizationId, cancellationToken).ConfigureAwait(false)).Groups.Single(g => g.Group.Id == groupId);
    }

    // ---- The directory ---------------------------------------------------------------------------

    /// <summary>After a person became a member again: gives them what their groups stand for.</summary>
    internal async Task UpdateMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(organizationId, cancellationToken).ConfigureAwait(false) is not null)
        {
            await UpdateMembersAsync(organizationId, () => Task.FromResult<IReadOnlyCollection<Guid>>([userId]), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <param name="change">Stages who is in which group, and returns the accounts it concerns. Runs again when another request was faster.</param>
    internal Task UpdateMembersAsync(Guid organizationId, Func<Task<IReadOnlyCollection<Guid>>> change, CancellationToken cancellationToken) =>
        ChangeAsync(organizationId, async () =>
        {
            var affected = await change().ConfigureAwait(false);
            return affected.Count == 0 ? ([], new Dictionary<Guid, DirectoryRule>())
                : (await store.ListMemberAccessAsync(organizationId, affected, cancellationToken).ConfigureAwait(false),
                    await store.ListRulesAsync(organizationId, cancellationToken).ConfigureAwait(false));
        }, cancellationToken);

    private async Task ChangeAsync(
        Guid organizationId, Func<Task<(IReadOnlyList<DirectoryMemberAccess> Members, IReadOnlyDictionary<Guid, DirectoryRule> Rules)>> prepare, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var directory = await store.FindAsync(organizationId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("directory_not_connected");
            directory.NextRevision();
            var (members, rules) = await prepare().ConfigureAwait(false);
            await ApplyAsync(directory, members, rules, cancellationToken).ConfigureAwait(false);
            if (await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            if (attempt == Attempts)
            {
                throw new ConflictException("conflict");
            }

            await Task.Delay(RandomNumberGenerator.GetInt32(10, 40 * attempt), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ApplyAsync(
        OrganizationDirectory directory, IReadOnlyList<DirectoryMemberAccess> members, IReadOnlyDictionary<Guid, DirectoryRule> rules, CancellationToken cancellationToken)
    {
        var (organizationId, now) = (directory.OrganizationId, time.GetUtcNow());
        Dictionary<Guid, Workspace>? workspaces = null;
        foreach (var member in members)
        {
            var changes = DirectoryAccessPlan.For(member, rules);
            foreach (var (_, target, give) in changes)
            {
                switch (target.Kind)
                {
                    case DirectoryAccessKind.Administrator:
                        member.Member.ChangeRole(give ? OrganizationRole.Administrator : OrganizationRole.Member);
                        break;
                    case DirectoryAccessKind.AccessGroup when give:
                        store.Add(AccessGroupMember.Create(target.TargetId, member.UserId, now, directory.CreatedByUserId));
                        break;
                    case DirectoryAccessKind.AccessGroup:
                        await store.RemoveAccessGroupMemberAsync(target.TargetId, member.UserId, cancellationToken).ConfigureAwait(false);
                        break;
                    case DirectoryAccessKind.Workspace when give:
                        workspaces ??= (await organizationStore.ListWorkspacesAsync(organizationId, cancellationToken).ConfigureAwait(false)).ToDictionary(w => w.Id);
                        var asAdministrator = changes.Contains(new DirectoryAccessChange(member.UserId, new(DirectoryAccessKind.WorkspaceAdministrator, target.TargetId), true));
                        var role = asAdministrator ? WorkspaceRole.Administrator : WorkspaceRole.Member;
                        if (member.Workspaces.FirstOrDefault(w => w.WorkspaceId == target.TargetId) is { } before)
                        {
                            before.Reactivate(member.Member, role, now);
                        }
                        else
                        {
                            organizationStore.Add(WorkspaceMember.Join(Guid.CreateVersion7(now), workspaces[target.TargetId], member.Member, role, now));
                        }

                        break;
                    case DirectoryAccessKind.Workspace:
                        member.Workspaces.Single(w => w.WorkspaceId == target.TargetId).Revoke(now);
                        foreach (var team in await organizationStore.ListTeamMembershipsAsync(target.TargetId, member.UserId, cancellationToken).ConfigureAwait(false))
                        {
                            organizationStore.Remove(team);
                        }

                        break;
                    case DirectoryAccessKind.WorkspaceAdministrator:
                        // Not yet there: joined as an administrator just now.
                        member.Workspaces.FirstOrDefault(w => w.WorkspaceId == target.TargetId)?.ChangeRole(give ? WorkspaceRole.Administrator : WorkspaceRole.Member);
                        break;
                }

                if (give && !member.Grants.Any(g => g.Access == target))
                {
                    store.Add(DirectoryGrant.Create(organizationId, member.UserId, target));
                }

                audit.Add(give ? AuditActions.DirectoryAccessGiven : AuditActions.DirectoryAccessTaken, null, "organization", organizationId.ToString(),
                    new Dictionary<string, object?> { ["user"] = member.UserId.ToString(), ["access"] = NameOf(target.Kind), ["target"] = target.TargetId.ToString() });
            }

            var wanted = member.DirectoryGroupIds.Where(rules.ContainsKey).SelectMany(id => rules[id].Gives(organizationId)).ToHashSet();
            foreach (var grant in member.Grants.Where(g => !wanted.Contains(g.Access)))
            {
                store.Remove(grant);
            }
        }
    }

    public static string NameOf(DirectoryAccessKind kind) => kind switch
    {
        DirectoryAccessKind.Administrator => "administrator",
        DirectoryAccessKind.AccessGroup => "access_group",
        DirectoryAccessKind.Workspace => "workspace",
        _ => "workspace_administrator",
    };

    private async Task<(int Members, IReadOnlyList<DirectoryAccessChange> Changes)> PlanAsync(
        Guid organizationId, Guid groupId, DirectoryRule rule, CancellationToken cancellationToken)
    {
        var rules = await RulesWithAsync(organizationId, groupId, rule, cancellationToken).ConfigureAwait(false);
        var members = await store.ListMemberAccessAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false);
        return (members.Count, members.OrderBy(m => m.UserId).SelectMany(m => DirectoryAccessPlan.For(m, rules)).ToList());
    }

    private async Task<IReadOnlyDictionary<Guid, DirectoryRule>> RulesWithAsync(Guid organizationId, Guid groupId, DirectoryRule rule, CancellationToken cancellationToken) =>
        new Dictionary<Guid, DirectoryRule>(await store.ListRulesAsync(organizationId, cancellationToken).ConfigureAwait(false)) { [groupId] = rule };

    private static string Version(DirectoryRule rule, IReadOnlyList<DirectoryAccessChange> changes)
    {
        var text = new StringBuilder().Append(rule.Administrator).Append('|').Append(rule.AccessGroupId);
        foreach (var workspace in rule.Workspaces.OrderBy(w => w.WorkspaceId))
        {
            text.Append(CultureInfo.InvariantCulture, $"|{workspace.WorkspaceId}:{workspace.Administrator}");
        }

        foreach (var (userId, target, give) in changes)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{userId}|{(int)target.Kind}|{target.TargetId}|{give}");
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private async Task RequireValidAsync(Guid organizationId, DirectoryRule rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var workspaces = (await organizationStore.ListWorkspacesAsync(organizationId, cancellationToken).ConfigureAwait(false)).Select(w => w.Id).ToHashSet();
        if (rule.Workspaces.Any(w => !workspaces.Contains(w.WorkspaceId)))
        {
            throw new ResourceNotFoundException("workspace_not_found");
        }

        if (rule.Workspaces.DistinctBy(w => w.WorkspaceId).Count() != rule.Workspaces.Count)
        {
            throw new RequestValidationException("workspaces", "value_invalid");
        }

        if (rule.AccessGroupId is { } id && !(await ListAccessGroupsAsync(organizationId, cancellationToken).ConfigureAwait(false)).Any(g => g.Id == id))
        {
            throw new ResourceNotFoundException("access_group_not_found");
        }
    }

    private async Task<IReadOnlyList<AccessGroup>> ListAccessGroupsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await access.ListGroupsAsync(PermissionScopes.Organization, organizationId, null, cancellationToken).ConfigureAwait(false)).Select(g => g.Group).ToList();

    private async Task<DirectoryGroup> RequireGroupAsync(Guid organizationId, Guid groupId, CancellationToken cancellationToken) =>
        await store.FindGroupAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("directory_group_not_found");

    private Task RequireOwnerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken) =>
        organizations.RequireRoleManagementAsync(userId, organizationId, cancellationToken);
}
