using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Application.DirectorySync;

/// <param name="Members">The ids the directory knows its people by; null when they were not asked for.</param>
public sealed record ScimGroupView(DirectoryGroup Group, IReadOnlyList<Guid>? Members);

/// <summary>What a directory does with groups (Phase 165, ADR-070). Whoever joins or leaves a group gets or loses what it stands for in the same step.</summary>
public sealed class DirectoryGroupsService(IDirectoryStore store, DirectoryAccessService access, AuditService audit, TimeProvider time)
{
    public async Task<ScimGroupView> GetAsync(Guid organizationId, Guid groupId, bool withMembers, CancellationToken cancellationToken)
    {
        var group = await FindAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false);
        return new ScimGroupView(group, withMembers ? Of(await store.ListGroupPeopleAsync([groupId], cancellationToken).ConfigureAwait(false), groupId) : null);
    }

    /// <param name="startIndex">Counted from 1.</param>
    public async Task<(IReadOnlyList<ScimGroupView> Groups, int Total)> ListAsync(
        Guid organizationId, string? filter, int startIndex, int count, bool withMembers, CancellationToken cancellationToken)
    {
        var (groups, total) = await store.ListGroupsAsync(
            organizationId, ScimGroupFilter.Parse(filter), Math.Max(startIndex, 1) - 1, Math.Clamp(count, 0, DirectoryPeopleService.MaxPageSize), cancellationToken).ConfigureAwait(false);
        var people = withMembers ? await store.ListGroupPeopleAsync(groups.Select(g => g.Id).ToList(), cancellationToken).ConfigureAwait(false) : null;
        return (groups.Select(g => new ScimGroupView(g, people is null ? null : Of(people, g.Id))).ToList(), total);
    }

    /// <summary>A new group gives nothing yet, so nobody's access changes.</summary>
    public async Task<ScimGroupView> CreateAsync(Guid organizationId, ScimGroupChanges input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var now = time.GetUtcNow();
        var group = DirectoryGroup.Create(Guid.CreateVersion7(now), organizationId, input.DisplayName, input.ExternalId, now);
        await RequireFreeNameAsync(group, cancellationToken).ConfigureAwait(false);
        var members = await RequirePeopleAsync(organizationId, input.Added, cancellationToken).ConfigureAwait(false);
        store.Add(group);
        foreach (var personId in members.Keys)
        {
            store.Add(DirectoryGroupMember.Create(group.Id, personId));
        }

        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw Conflict();
        }

        return await GetAsync(organizationId, group.Id, true, cancellationToken).ConfigureAwait(false);
    }

    public Task ChangeAsync(Guid organizationId, Guid groupId, ScimGroupChanges input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return UpdateAsync(organizationId, async () =>
        {
            var group = await FindAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false);
            var now = time.GetUtcNow();
            var (name, externalId) = (input.DisplayName ?? group.DisplayName, input.SetsExternalId ? input.ExternalId : group.ExternalId);
            if (name != group.DisplayName || externalId != group.ExternalId)
            {
                group.Change(name, externalId, now);
                await RequireFreeNameAsync(group, cancellationToken).ConfigureAwait(false);
            }

            var affected = new HashSet<Guid>();
            var added = await RequirePeopleAsync(organizationId, input.Added, cancellationToken).ConfigureAwait(false);
            var before = await store.FindGroupMembersAsync(groupId, input.ReplacesMembers ? null : [.. input.Added, .. input.Removed], cancellationToken).ConfigureAwait(false);
            foreach (var (member, userId) in before.Where(m => input.ReplacesMembers ? !added.ContainsKey(m.Member.PersonId) : input.Removed.Contains(m.Member.PersonId)))
            {
                store.Remove(member);
                Note(userId);
            }

            var known = before.Select(m => m.Member.PersonId).ToHashSet();
            foreach (var (personId, userId) in added.Where(p => !known.Contains(p.Key)))
            {
                store.Add(DirectoryGroupMember.Create(groupId, personId));
                Note(userId);
            }

            if (affected.Count > 0)
            {
                group.Touch(now);
            }

            return affected;

            void Note(Guid? userId)
            {
                if (userId is { } id)
                {
                    affected.Add(id);
                }
            }
        }, cancellationToken);
    }

    /// <summary>What the group gave is taken back.</summary>
    public Task RemoveAsync(Guid organizationId, Guid groupId, CancellationToken cancellationToken) =>
        UpdateAsync(organizationId, async () =>
        {
            var group = await FindAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false);
            var members = await store.FindGroupMembersAsync(groupId, null, cancellationToken).ConfigureAwait(false);
            foreach (var (member, _) in members)
            {
                store.Remove(member);
            }

            store.Remove(group);
            audit.Add(AuditActions.DirectoryGroupRemoved, null, "organization", organizationId.ToString(), new Dictionary<string, object?> { ["group"] = group.DisplayName });
            return members.Where(m => m.UserId is not null).Select(m => m.UserId!.Value).ToHashSet();
        }, cancellationToken);

    private async Task UpdateAsync(Guid organizationId, Func<Task<HashSet<Guid>>> change, CancellationToken cancellationToken)
    {
        try
        {
            await access.UpdateMembersAsync(organizationId, async () => await change().ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }
        catch (ConflictException)
        {
            throw Conflict();
        }
    }

    private async Task<DirectoryGroup> FindAsync(Guid organizationId, Guid groupId, CancellationToken cancellationToken) =>
        await store.FindGroupAsync(organizationId, groupId, cancellationToken).ConfigureAwait(false) ?? throw new ScimException(404, null, "There is no such group.");

    /// <summary>The people and their accounts, if they have one. Somebody unknown is an error, so that the directory tries again after sending them.</summary>
    private async Task<IReadOnlyDictionary<Guid, Guid?>> RequirePeopleAsync(Guid organizationId, IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken)
    {
        var people = await store.FindAccountsAsync(organizationId, personIds, cancellationToken).ConfigureAwait(false);
        return personIds.All(people.ContainsKey) ? people
            : throw ScimException.Value($"The group contains someone this organization does not have: {personIds.First(id => !people.ContainsKey(id))}. Groups in groups are not supported.");
    }

    private async Task RequireFreeNameAsync(DirectoryGroup group, CancellationToken cancellationToken)
    {
        if (await store.IsGroupNameTakenAsync(group.OrganizationId, group.NormalizedName, group.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new ScimException(409, "uniqueness", "There is already a group with this displayName.");
        }
    }

    private static List<Guid> Of(ILookup<Guid, Guid> people, Guid groupId) => people[groupId].ToList();

    private static ScimException Conflict() => new(409, null, "The group was changed at the same time. Try again.");
}
