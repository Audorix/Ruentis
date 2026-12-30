using Audorix.Ruentis.Application.DirectorySync;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Phase 165: the directory's groups, what they give and what was given.</summary>
internal sealed partial class EfDirectoryStore
{
    /// <summary>Ids in one query; a large group takes several.</summary>
    private const int BatchSize = 500;

    public void Add(DirectoryGroup group) => db.DirectoryGroups.Add(group);

    public void Remove(DirectoryGroup group) => db.DirectoryGroups.Remove(group);

    public void Add(DirectoryGroupMember member) => db.DirectoryGroupMembers.Add(member);

    public void Remove(DirectoryGroupMember member) => db.DirectoryGroupMembers.Remove(member);

    public void Add(DirectoryGrant grant) => db.DirectoryGrants.Add(grant);

    public void Remove(DirectoryGrant grant) => db.DirectoryGrants.Remove(grant);

    public void Add(AccessGroupMember member) => db.AccessGroupMembers.Add(member);

    public async Task RemoveAccessGroupMemberAsync(Guid accessGroupId, Guid userId, CancellationToken cancellationToken)
    {
        if (await db.AccessGroupMembers.FirstOrDefaultAsync(m => m.GroupId == accessGroupId && m.UserId == userId, cancellationToken).ConfigureAwait(false) is { } member)
        {
            db.AccessGroupMembers.Remove(member);
        }
    }

    public Task<DirectoryGroup?> FindGroupAsync(Guid organizationId, Guid groupId, CancellationToken cancellationToken) =>
        db.DirectoryGroups.FirstOrDefaultAsync(g => g.OrganizationId == organizationId && g.Id == groupId, cancellationToken);

    public Task<bool> IsGroupNameTakenAsync(Guid organizationId, string normalizedName, Guid exceptGroupId, CancellationToken cancellationToken) =>
        db.DirectoryGroups.AnyAsync(g => g.OrganizationId == organizationId && g.NormalizedName == normalizedName && g.Id != exceptGroupId, cancellationToken);

    public async Task<(IReadOnlyList<DirectoryGroup> Groups, int Total)> ListGroupsAsync(
        Guid organizationId, ScimGroupFilter filter, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Nothing)
        {
            return ([], 0);
        }

        var groups = db.DirectoryGroups.AsNoTracking().Where(g => g.OrganizationId == organizationId);
        if (filter.Id is { } id)
        {
            groups = groups.Where(g => g.Id == id);
        }

        if (filter.NormalizedName is { } name)
        {
            groups = groups.Where(g => g.NormalizedName == name);
        }

        if (filter.ExternalId is { } externalId)
        {
            groups = groups.Where(g => g.ExternalId == externalId);
        }

        if (filter.MemberId is { } personId)
        {
            groups = groups.Where(g => db.DirectoryGroupMembers.Any(m => m.GroupId == g.Id && m.PersonId == personId));
        }

        var total = await groups.CountAsync(cancellationToken).ConfigureAwait(false);
        var page = take == 0 || skip >= total ? []
            : await groups.OrderBy(g => g.CreatedAtTicks).ThenBy(g => g.Id).Skip(skip).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (page, total);
    }

    public async Task<IReadOnlyList<(DirectoryGroup Group, int People)>> ListAllGroupsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var groups = await db.DirectoryGroups.AsNoTracking().Where(g => g.OrganizationId == organizationId)
            .OrderBy(g => g.NormalizedName).ToListAsync(cancellationToken).ConfigureAwait(false);
        var people = await (from member in db.DirectoryGroupMembers
                            join person in ManagedPeople(organizationId) on member.PersonId equals person.Id
                            group member by member.GroupId into grouping
                            select new { grouping.Key, Count = grouping.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken).ConfigureAwait(false);
        return groups.Select(g => (g, people.GetValueOrDefault(g.Id))).ToList();
    }

    public async Task<ILookup<Guid, Guid>> ListGroupPeopleAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken) =>
        (await db.DirectoryGroupMembers.AsNoTracking().Where(m => groupIds.Contains(m.GroupId)).OrderBy(m => m.PersonId).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(m => m.GroupId, m => m.PersonId);

    public async Task<IReadOnlyList<(DirectoryGroupMember Member, Guid? UserId)>> FindGroupMembersAsync(
        Guid groupId, IReadOnlyCollection<Guid>? personIds, CancellationToken cancellationToken)
    {
        var result = new List<(DirectoryGroupMember, Guid?)>();
        foreach (var batch in personIds?.Distinct().Chunk(BatchSize).ToList() ?? [[]])
        {
            var members = db.DirectoryGroupMembers.Where(m => m.GroupId == groupId);
            if (personIds is not null)
            {
                members = members.Where(m => batch.Contains(m.PersonId));
            }

            var rows = await members.Join(db.DirectoryPeople, m => m.PersonId, p => p.Id, (Member, person) => new { Member, person.UserId })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            result.AddRange(rows.Select(r => (r.Member, r.UserId)));
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<Guid, Guid?>> FindAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, Guid?>();
        foreach (var batch in personIds.Distinct().Chunk(BatchSize))
        {
            foreach (var person in await db.DirectoryPeople.Where(p => p.OrganizationId == organizationId && !p.IsRemoved && batch.Contains(p.Id))
                .Select(p => new { p.Id, p.UserId }).ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                result[person.Id] = person.UserId;
            }
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<Guid, DirectoryRule>> ListRulesAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var workspaces = (await db.DirectoryGroupWorkspaces.AsNoTracking()
                .Where(w => db.DirectoryGroups.Any(g => g.Id == w.GroupId && g.OrganizationId == organizationId)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(w => w.GroupId, w => new DirectoryRuleWorkspace(w.WorkspaceId, w.IsAdministrator));
        return (await db.DirectoryGroups.AsNoTracking().Where(g => g.OrganizationId == organizationId)
                .Select(g => new { g.Id, g.GivesAdministrator, g.AccessGroupId }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(g => (g.Id, Rule: new DirectoryRule(g.GivesAdministrator, g.AccessGroupId, workspaces[g.Id].OrderBy(w => w.WorkspaceId).ToList())))
            .Where(g => !g.Rule.IsEmpty).ToDictionary(g => g.Id, g => g.Rule);
    }

    public async Task ReplaceGroupWorkspacesAsync(Guid groupId, IReadOnlyList<DirectoryRuleWorkspace> workspaces, CancellationToken cancellationToken)
    {
        var before = await db.DirectoryGroupWorkspaces.Where(w => w.GroupId == groupId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var same = before.Where(b => workspaces.Contains(new DirectoryRuleWorkspace(b.WorkspaceId, b.IsAdministrator))).ToList();
        foreach (var workspace in workspaces.Where(w => !same.Any(s => s.WorkspaceId == w.WorkspaceId)))
        {
            if (before.FirstOrDefault(b => b.WorkspaceId == workspace.WorkspaceId) is { } changed)
            {
                db.Entry(changed).Property(w => w.IsAdministrator).CurrentValue = workspace.Administrator;
                same.Add(changed);
            }
            else
            {
                db.DirectoryGroupWorkspaces.Add(DirectoryGroupWorkspace.Create(groupId, workspace.WorkspaceId, workspace.Administrator));
            }
        }

        db.DirectoryGroupWorkspaces.RemoveRange(before.Except(same));
    }

    public async Task<IReadOnlyList<DirectoryMemberAccess>> ListMemberAccessAsync(Guid organizationId, Guid groupId, CancellationToken cancellationToken)
    {
        var userIds = await db.DirectoryGroupMembers.Where(m => m.GroupId == groupId)
            .Join(ManagedPeople(organizationId), m => m.PersonId, p => p.Id, (_, p) => p.UserId!.Value).ToListAsync(cancellationToken).ConfigureAwait(false);
        return await ListMemberAccessAsync(organizationId, userIds, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DirectoryMemberAccess>> ListMemberAccessAsync(Guid organizationId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        // Who joins or leaves a group in this request is only staged so far.
        var staged = db.ChangeTracker.Entries<DirectoryGroupMember>().Where(e => e.State is EntityState.Added or EntityState.Deleted)
            .ToLookup(e => e.Entity.PersonId, e => (e.Entity.GroupId, IsAdded: e.State == EntityState.Added));
        var result = new List<DirectoryMemberAccess>();
        foreach (var batch in userIds.Distinct().Chunk(BatchSize))
        {
            var people = await ManagedPeople(organizationId).Where(p => batch.Contains(p.UserId!.Value))
                .Select(p => new { p.Id, UserId = p.UserId!.Value }).ToListAsync(cancellationToken).ConfigureAwait(false);
            var members = await db.OrganizationMembers.Where(m => m.OrganizationId == organizationId && batch.Contains(m.UserId))
                .ToDictionaryAsync(m => m.UserId, cancellationToken).ConfigureAwait(false);
            var workspaces = (await db.WorkspaceMembers.Where(m => m.OrganizationId == organizationId && batch.Contains(m.UserId)).ToListAsync(cancellationToken).ConfigureAwait(false))
                .ToLookup(m => m.UserId);
            var accessGroups = (await db.AccessGroupMembers.AsNoTracking()
                    .Where(m => batch.Contains(m.UserId) && db.AccessGroups.Any(g => g.Id == m.GroupId && g.OrganizationId == organizationId))
                    .Select(m => new { m.UserId, m.GroupId }).ToListAsync(cancellationToken).ConfigureAwait(false)).ToLookup(m => m.UserId, m => m.GroupId);
            var grants = (await db.DirectoryGrants.Where(g => g.OrganizationId == organizationId && batch.Contains(g.UserId)).ToListAsync(cancellationToken).ConfigureAwait(false))
                .ToLookup(g => g.UserId);
            var personIds = people.Select(p => p.Id).ToList();
            var groups = (await db.DirectoryGroupMembers.AsNoTracking().Where(m => personIds.Contains(m.PersonId)).ToListAsync(cancellationToken).ConfigureAwait(false))
                .ToLookup(m => m.PersonId, m => m.GroupId);
            foreach (var person in people)
            {
                var inGroups = groups[person.Id].ToHashSet();
                foreach (var (groupId, isAdded) in staged[person.Id])
                {
                    _ = isAdded ? inGroups.Add(groupId) : inGroups.Remove(groupId);
                }

                result.Add(new DirectoryMemberAccess(
                    members[person.UserId], workspaces[person.UserId].ToList(), accessGroups[person.UserId].ToHashSet(), grants[person.UserId].ToList(), inGroups));
            }
        }

        return result;
    }

    public Task RemoveGrantsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        db.DirectoryGrants.Where(g => g.OrganizationId == organizationId && g.UserId == userId).ExecuteDeleteAsync(cancellationToken);

    public Task RemoveFromGroupsAsync(Guid personId, CancellationToken cancellationToken) =>
        db.DirectoryGroupMembers.Where(m => m.PersonId == personId).ExecuteDeleteAsync(cancellationToken);

    public async Task RemoveGroupsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        await db.DirectoryGrants.Where(g => g.OrganizationId == organizationId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.DirectoryGroups.Where(g => g.OrganizationId == organizationId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Active in the directory and active members here.</summary>
    private IQueryable<DirectoryPerson> ManagedPeople(Guid organizationId) =>
        db.DirectoryPeople.Where(p => p.OrganizationId == organizationId && p.IsActive && !p.IsRemoved && p.UserId != null
            && db.OrganizationMembers.Any(m => m.OrganizationId == organizationId && m.UserId == p.UserId && m.Status == MembershipStatus.Active));
}

internal sealed class DirectoryGroupConfiguration : IEntityTypeConfiguration<DirectoryGroup>
{
    public void Configure(EntityTypeBuilder<DirectoryGroup> builder)
    {
        builder.ToTable("directory_groups");
        builder.Property(g => g.Id).ValueGeneratedNever();
        builder.Property(g => g.DisplayName).HasMaxLength(DirectoryGroup.ValueMaxLength);
        builder.Property(g => g.NormalizedName).HasMaxLength(DirectoryGroup.ValueMaxLength);
        builder.Property(g => g.ExternalId).HasMaxLength(DirectoryGroup.ValueMaxLength);
        builder.HasIndex(g => new { g.OrganizationId, g.NormalizedName }).IsUnique();
        builder.HasIndex(g => g.AccessGroupId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(g => g.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AccessGroup>().WithMany().HasForeignKey(g => g.AccessGroupId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class DirectoryGroupWorkspaceConfiguration : IEntityTypeConfiguration<DirectoryGroupWorkspace>
{
    public void Configure(EntityTypeBuilder<DirectoryGroupWorkspace> builder)
    {
        builder.ToTable("directory_group_workspaces");
        builder.HasKey(w => new { w.GroupId, w.WorkspaceId });
        builder.HasIndex(w => w.WorkspaceId);
        builder.HasOne<DirectoryGroup>().WithMany().HasForeignKey(w => w.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(w => w.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DirectoryGroupMemberConfiguration : IEntityTypeConfiguration<DirectoryGroupMember>
{
    public void Configure(EntityTypeBuilder<DirectoryGroupMember> builder)
    {
        builder.ToTable("directory_group_members");
        builder.HasKey(m => new { m.GroupId, m.PersonId });
        builder.HasIndex(m => m.PersonId);
        builder.HasOne<DirectoryGroup>().WithMany().HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<DirectoryPerson>().WithMany().HasForeignKey(m => m.PersonId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DirectoryGrantConfiguration : IEntityTypeConfiguration<DirectoryGrant>
{
    public void Configure(EntityTypeBuilder<DirectoryGrant> builder)
    {
        builder.ToTable("directory_grants");
        builder.HasKey(g => new { g.OrganizationId, g.UserId, g.Kind, g.TargetId });
        builder.Property(g => g.Kind).HasConversion<int>();
        builder.Ignore(g => g.Access);
        builder.HasIndex(g => g.UserId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(g => g.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<RuentisUser>().WithMany().HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
