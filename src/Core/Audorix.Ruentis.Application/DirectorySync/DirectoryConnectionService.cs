using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.DirectorySync;

/// <param name="IsMember">Whether the person is an active member now.</param>
public sealed record DirectoryPersonView(DirectoryPerson Person, bool IsMember)
{
    public bool Active => Person.IsActive && IsMember;
}

public interface IDirectoryStore
{
    void Add(OrganizationDirectory directory);

    void Remove(OrganizationDirectory directory);

    void Add(DirectoryPerson person);

    void Remove(DirectoryPerson person);

    Task<OrganizationDirectory?> FindAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<OrganizationDirectory?> FindByTokenAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Remembers when the token was used, at most once a minute.</summary>
    Task TouchAsync(Guid organizationId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken);

    /// <summary>Not those the directory removed.</summary>
    Task<DirectoryPersonView?> FindPersonAsync(Guid organizationId, Guid personId, CancellationToken cancellationToken);

    /// <summary>Also when the directory removed the person.</summary>
    Task<DirectoryPerson?> FindPersonByAccountAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    Task<bool> IsUserNameTakenAsync(Guid organizationId, string normalizedUserName, Guid? exceptPersonId, CancellationToken cancellationToken);

    /// <summary>In a stable order, with the number of all matches.</summary>
    Task<(IReadOnlyList<DirectoryPersonView> People, int Total)> ListPeopleAsync(Guid organizationId, ScimFilter filter, int skip, int take, CancellationToken cancellationToken);

    Task<int> CountActiveAsync(Guid organizationId, CancellationToken cancellationToken);

    // ---- Groups (Phase 165) ----------------------------------------------------------------------

    void Add(DirectoryGroup group);

    void Remove(DirectoryGroup group);

    void Add(DirectoryGroupMember member);

    void Remove(DirectoryGroupMember member);

    void Add(DirectoryGrant grant);

    void Remove(DirectoryGrant grant);

    void Add(AccessGroupMember member);

    Task RemoveAccessGroupMemberAsync(Guid accessGroupId, Guid userId, CancellationToken cancellationToken);

    Task<DirectoryGroup?> FindGroupAsync(Guid organizationId, Guid groupId, CancellationToken cancellationToken);

    Task<bool> IsGroupNameTakenAsync(Guid organizationId, string normalizedName, Guid exceptGroupId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<DirectoryGroup> Groups, int Total)> ListGroupsAsync(Guid organizationId, ScimGroupFilter filter, int skip, int take, CancellationToken cancellationToken);

    /// <summary>By name, with the number of active members in each.</summary>
    Task<IReadOnlyList<(DirectoryGroup Group, int People)>> ListAllGroupsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>The people in each group.</summary>
    Task<ILookup<Guid, Guid>> ListGroupPeopleAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken);

    /// <summary>Rows of a group with the accounts, all or only those of some people.</summary>
    Task<IReadOnlyList<(DirectoryGroupMember Member, Guid? UserId)>> FindGroupMembersAsync(Guid groupId, IReadOnlyCollection<Guid>? personIds, CancellationToken cancellationToken);

    /// <summary>Those of the people the directory has here, with their account.</summary>
    Task<IReadOnlyDictionary<Guid, Guid?>> FindAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken);

    /// <summary>What the groups give; only those that give something.</summary>
    Task<IReadOnlyDictionary<Guid, DirectoryRule>> ListRulesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task ReplaceGroupWorkspacesAsync(Guid groupId, IReadOnlyList<DirectoryRuleWorkspace> workspaces, CancellationToken cancellationToken);

    /// <summary>Active members in a group, with changes to groups that are not saved yet left out.</summary>
    Task<IReadOnlyList<DirectoryMemberAccess>> ListMemberAccessAsync(Guid organizationId, Guid groupId, CancellationToken cancellationToken);

    /// <summary>Those of the accounts that are active members the directory manages. Changes to groups that are not saved yet count.</summary>
    Task<IReadOnlyList<DirectoryMemberAccess>> ListMemberAccessAsync(Guid organizationId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>At once: forgets what the directory gave someone who is no longer a member.</summary>
    Task RemoveGrantsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    /// <summary>At once: a person the directory removed is in no group any more.</summary>
    Task RemoveFromGroupsAsync(Guid personId, CancellationToken cancellationToken);

    /// <summary>At once: all groups and what was given through them; the access itself stays.</summary>
    Task RemoveGroupsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Saves; false (and nothing saved) when someone else saved the same at the same time.</summary>
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);
}

/// <param name="Directory">Null when none is connected.</param>
/// <param name="People">Active members the directory manages.</param>
/// <param name="CanCreateAccounts">False while registration is closed on this installation.</param>
public sealed record DirectoryConnectionView(OrganizationDirectory? Directory, int People, bool HasVerifiedDomain, bool CanCreateAccounts);

/// <summary>Owners connect their organization's directory (Phase 164). The token is shown once, when it is made.</summary>
public sealed class DirectoryConnectionService(
    IDirectoryStore store, IOrganizationStore organizationStore, OrganizationService organizations, AuditService audit,
    IOptionsSnapshot<AccountSettings> accounts, TimeProvider time)
{
    public const string TokenPrefix = "ktdr_";

    public async Task<DirectoryConnectionView> GetAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await DescribeAsync(organizationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Connects a directory, or makes a new token. The previous one stops working at once.</summary>
    public async Task<(DirectoryConnectionView View, string Token)> ConnectAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (!(await organizationStore.ListVerifiedDomainsAsync(organizationId, cancellationToken).ConfigureAwait(false)).Any(d => d.IsVerified))
        {
            throw new ConflictException("directory_requires_verified_domain");
        }

        var directory = await store.FindAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var action = directory is null ? AuditActions.DirectoryConnected : AuditActions.DirectoryTokenReplaced;
        if (directory is null)
        {
            directory = OrganizationDirectory.Connect(organizationId, userId, time.GetUtcNow());
            store.Add(directory);
        }

        var token = TokenPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        directory.UseToken(Hash(token), token[^4..]);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(action, userId, "organization", organizationId.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return (await DescribeAsync(organizationId, cancellationToken).ConfigureAwait(false), token);
    }

    /// <summary>The token stops working. Members stay as they are, with what groups gave them; the groups are forgotten.</summary>
    public async Task DisconnectAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (await store.FindAsync(organizationId, cancellationToken).ConfigureAwait(false) is not { } directory)
        {
            return;
        }

        await store.RemoveGroupsAsync(organizationId, cancellationToken).ConfigureAwait(false);
        store.Remove(directory);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.DirectoryDisconnected, userId, "organization", organizationId.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The organization whose directory a token belongs to.</summary>
    public async Task<Guid?> AuthenticateAsync(string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (!token.StartsWith(TokenPrefix, StringComparison.Ordinal) || token.Length > 100
            || await store.FindByTokenAsync(Hash(token), cancellationToken).ConfigureAwait(false) is not { } directory)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var before = (now - TimeSpan.FromMinutes(1)).UtcTicks;
        if (directory.LastUsedAtTicks is null || directory.LastUsedAtTicks < before)
        {
            await store.TouchAsync(directory.OrganizationId, now.UtcTicks, before, cancellationToken).ConfigureAwait(false);
        }

        return directory.OrganizationId;
    }

    internal static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    // Whoever has the token can remove owners, so an administrator cannot make one.
    private Task RequireOwnerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken) =>
        organizations.RequireRoleManagementAsync(userId, organizationId, cancellationToken);

    private async Task<DirectoryConnectionView> DescribeAsync(Guid organizationId, CancellationToken cancellationToken) => new(
        await store.FindAsync(organizationId, cancellationToken).ConfigureAwait(false),
        await store.CountActiveAsync(organizationId, cancellationToken).ConfigureAwait(false),
        (await organizationStore.ListVerifiedDomainsAsync(organizationId, cancellationToken).ConfigureAwait(false)).Any(d => d.IsVerified),
        accounts.Value.EffectiveRegistrationMode != RegistrationModes.Closed);

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }
}
