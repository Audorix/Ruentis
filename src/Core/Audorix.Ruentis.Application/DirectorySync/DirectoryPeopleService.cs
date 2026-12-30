using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Localization;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.PrivateChats;
using Audorix.Ruentis.Application.Sessions;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Domain.Users;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.DirectorySync;

/// <summary>
/// What a directory does with people (Phase 164, ADR-069). Someone active becomes a member, with a new account if
/// there is none for their address. Someone inactive or removed loses the membership, everything that comes with it
/// and every sign-in. Only accounts the directory created are renamed or disabled; accounts that were there before
/// belong to the person. Every step can run again, so an interrupted request is completed by repeating it.
/// </summary>
public sealed class DirectoryPeopleService(
    IDirectoryStore store,
    IOrganizationStore organizations,
    OrganizationService organizationService,
    IUserAccountManager accounts,
    IUserProfileStore profiles,
    ConversationService conversations,
    PrivateChatService privateChats,
    SessionService sessions,
    DirectoryAccessService access,
    AuditService audit,
    IOptionsSnapshot<AccountSettings> accountSettings,
    IOptionsSnapshot<LocalizationSettings> localization,
    TimeProvider time)
{
    public const int MaxPageSize = 200;

    public async Task<DirectoryPersonView> GetAsync(Guid organizationId, Guid personId, CancellationToken cancellationToken) =>
        await store.FindPersonAsync(organizationId, personId, cancellationToken).ConfigureAwait(false) ?? throw NotFound();

    /// <param name="startIndex">Counted from 1.</param>
    public Task<(IReadOnlyList<DirectoryPersonView> People, int Total)> ListAsync(
        Guid organizationId, string? filter, int startIndex, int count, CancellationToken cancellationToken) =>
        store.ListPeopleAsync(organizationId, ScimFilter.Parse(filter), Math.Max(startIndex, 1) - 1, Math.Clamp(count, 0, MaxPageSize), cancellationToken);

    public async Task<DirectoryPersonView> CreateAsync(Guid organizationId, ScimPerson input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var now = time.GetUtcNow();
        var person = DirectoryPerson.Create(Guid.CreateVersion7(now), organizationId, input.Values, now);
        await RequireFreeUserNameAsync(person, cancellationToken).ConfigureAwait(false);
        if (input.Active != false)
        {
            await ActivateAsync(person, isNew: true, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            store.Add(person);
            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        return await GetAsync(organizationId, person.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DirectoryPersonView> ReplaceAsync(Guid organizationId, Guid personId, ScimPerson input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var view = await GetAsync(organizationId, personId, cancellationToken).ConfigureAwait(false);
        var person = view.Person;
        var before = person.Values;
        if (before != input.Values)
        {
            person.Change(input.Values, time.GetUtcNow());
            await RequireFreeUserNameAsync(person, cancellationToken).ConfigureAwait(false);
        }

        if (input.Active == true && !view.Active)
        {
            await ActivateAsync(person, isNew: false, cancellationToken).ConfigureAwait(false);
        }
        else if (input.Active == false && person.IsActive)
        {
            await DeactivateAsync(person, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (person.Values.Name is { } name && name != before.Name)
            {
                await RenameAsync(person, name, cancellationToken).ConfigureAwait(false);
            }

            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        return await GetAsync(organizationId, personId, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveAsync(Guid organizationId, Guid personId, CancellationToken cancellationToken)
    {
        var person = (await GetAsync(organizationId, personId, cancellationToken).ConfigureAwait(false)).Person;
        if (person.IsActive)
        {
            await DeactivateAsync(person, cancellationToken).ConfigureAwait(false);
        }

        if (person.UserId is null)
        {
            store.Remove(person);
        }
        else
        {
            person.Remove(time.GetUtcNow());
        }

        await store.RemoveFromGroupsAsync(personId, cancellationToken).ConfigureAwait(false);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether the organization's own sign-in may open the account without asking the person first (ADR-068): the
    /// directory of the same organization created it, and nobody has a way to sign in to it yet.
    /// </summary>
    public async Task<bool> IsUnusedAccountOfAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        await store.FindPersonByAccountAsync(organizationId, userId, cancellationToken).ConfigureAwait(false) is { CreatedAccount: true, IsActive: true }
        && await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false) is { HasPassword: false, ExternalProviders.Count: 0, IsDeleted: false };

    private async Task ActivateAsync(DirectoryPerson person, bool isNew, CancellationToken cancellationToken)
    {
        var account = person.UserId is { } known ? await accounts.FindByIdAsync(known, cancellationToken).ConfigureAwait(false) : null;
        var address = account?.Email ?? person.Values.Address
            ?? throw ScimException.Value("An email address is needed: as userName, or as the address of the type \"work\".");
        await RequireOwnDomainAsync(person.OrganizationId, address, cancellationToken).ConfigureAwait(false);

        account ??= await accounts.FindByEmailAsync(address, cancellationToken).ConfigureAwait(false);
        var createdAccount = false;
        if (account is null)
        {
            account = await CreateAccountAsync(address, person.Values.Name, cancellationToken).ConfigureAwait(false);
            createdAccount = true;
        }
        else if (!account.EmailConfirmed || account.IsDeleted || account.IsVisitor)
        {
            // Whoever made it may not be the person with this mailbox (ADR-068).
            throw new ScimException(409, "uniqueness",
                "There is an account with this address, but nobody has confirmed the address. The person can confirm it with \"Forgot your password?\" on the sign-in page. Then try again.");
        }

        if (person.UserId is null && await store.FindPersonByAccountAsync(person.OrganizationId, account.Id, cancellationToken).ConfigureAwait(false) is { } earlier)
        {
            if (!earlier.IsRemoved)
            {
                throw new ScimException(409, "uniqueness", "The directory already has a person with this email address.");
            }

            person.Continue(earlier);
            store.Remove(earlier);
        }

        if (isNew)
        {
            store.Add(person);
        }

        var enable = person.CreatedAccount && person.DisabledAccountAtMs is { } disabled && account.DisabledAtUtc?.ToUnixTimeMilliseconds() == disabled;
        if (await JoinAsync(person.OrganizationId, account.Id, cancellationToken).ConfigureAwait(false))
        {
            // What groups gave before went with the earlier membership.
            await store.RemoveGrantsAsync(person.OrganizationId, account.Id, cancellationToken).ConfigureAwait(false);
        }

        person.Activate(account.Id, createdAccount, time.GetUtcNow());
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        if (enable)
        {
            await accounts.SetDisabledAsync(account.Id, false, cancellationToken).ConfigureAwait(false);
        }

        if (!createdAccount && person.Values.Name is { } name)
        {
            await RenameAsync(person, name, cancellationToken).ConfigureAwait(false);
        }

        await RecordAsync(AuditActions.DirectoryMemberAdded, person, "account", createdAccount ? "created" : enable ? "enabled" : "existing", cancellationToken).ConfigureAwait(false);
        await access.UpdateMemberAsync(person.OrganizationId, account.Id, cancellationToken).ConfigureAwait(false);
    }

    private async Task DeactivateAsync(DirectoryPerson person, CancellationToken cancellationToken)
    {
        var (organizationId, userId, now) = (person.OrganizationId, person.UserId!.Value, time.GetUtcNow());
        if (await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false) is { IsActive: true })
        {
            try
            {
                await organizationService.RemoveMemberAsAdministratorAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
            }
            catch (ConflictException exception) when (exception.Code == "last_owner")
            {
                throw new ScimException(409, "mutability", "This person is the only owner of the organization. Make someone else an owner first.");
            }
        }

        if (await organizations.FindGuestAsync(organizationId, userId, cancellationToken).ConfigureAwait(false) is { IsActive: true } guest)
        {
            guest.Revoke(now);
            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        await conversations.RemoveFromOrganizationAsync(userId, organizationId, userId, cancellationToken).ConfigureAwait(false);

        // Signed out everywhere, on the web and in the apps; realtime connections close with the sessions.
        await sessions.RevokeAllAsync(userId, null, cancellationToken).ConfigureAwait(false);
        await privateChats.EndForUserAsync(userId, cancellationToken).ConfigureAwait(false);

        DateTimeOffset? disabledAt = null;
        if (person.CreatedAccount && await IsOnlyHereAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            await accounts.SetDisabledAsync(userId, true, cancellationToken).ConfigureAwait(false);
            disabledAt = (await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false))?.DisabledAtUtc;
        }

        await store.RemoveGrantsAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
        person.Deactivate(disabledAt, time.GetUtcNow());
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.DirectoryMemberRemoved, person, "account", disabledAt is null ? "kept" : "disabled", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>An account that is also used elsewhere, or runs the installation, is not the directory's to disable. Nor one that is disabled already.</summary>
    private async Task<bool> IsOnlyHereAsync(Guid userId, CancellationToken cancellationToken) =>
        await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false) is { Roles.Count: 0, DisabledAtUtc: null, IsDeleted: false }
        && (await organizations.ListActiveMembershipsAsync(userId, cancellationToken).ConfigureAwait(false)).Count == 0
        && (await organizations.ListGuestOrganizationsAsync(userId, cancellationToken).ConfigureAwait(false)).Count == 0;

    private async Task<UserAccount> CreateAccountAsync(string address, string? name, CancellationToken cancellationToken)
    {
        if (accountSettings.Value.EffectiveRegistrationMode == RegistrationModes.Closed)
        {
            throw new ScimException(403, null, "Registration is closed on this installation, so no account can be created. An installation administrator can choose \"Invitation only\".");
        }

        var now = time.GetUtcNow();
        var id = Guid.CreateVersion7(now);
        var profile = UserProfile.Create(id, DisplayName(name, address), localization.Value.DefaultLanguage.Trim().ToLowerInvariant(), now);
        // The organization proved that the domain is its own; it decides who has an address there.
        var result = await accounts.CreateAsync(new NewAccount(id, address, EmailConfirmed: true), profile, null, null, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw result.HasError("duplicate_email")
                ? new ScimException(409, "uniqueness", "An account with this address was created at the same time. Try again.")
                : ScimException.Value("The email address is not valid.");
        }

        return (await accounts.FindByIdAsync(id, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>As a member, in the first workspace, like people who join by their address.</summary>
    /// <returns>Whether they were no active member before.</returns>
    private async Task<bool> JoinAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var member = await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
        if (member is { IsActive: true })
        {
            return false; // Invited before: keeps their role.
        }

        if (member is null)
        {
            member = OrganizationMember.Join(Guid.CreateVersion7(now), organizationId, userId, OrganizationRole.Member, now);
            organizations.Add(member);
        }
        else
        {
            member.Reactivate(OrganizationRole.Member, now);
        }

        if ((await organizations.ListWorkspacesAsync(organizationId, cancellationToken).ConfigureAwait(false)).OrderBy(w => w.CreatedAtUtc).ThenBy(w => w.Id).FirstOrDefault() is not { } workspace)
        {
            return true;
        }

        var workspaceMember = await organizations.FindWorkspaceMemberAsync(workspace.Id, userId, cancellationToken).ConfigureAwait(false);
        if (workspaceMember is null)
        {
            organizations.Add(WorkspaceMember.Join(Guid.CreateVersion7(now), workspace, member, WorkspaceRole.Member, now));
        }
        else if (!workspaceMember.IsActive)
        {
            workspaceMember.Reactivate(member, WorkspaceRole.Member, now);
        }

        return true;
    }

    private async Task RenameAsync(DirectoryPerson person, string name, CancellationToken cancellationToken)
    {
        if (person is { CreatedAccount: true, UserId: { } userId }
            && await profiles.FindAsync(userId, cancellationToken).ConfigureAwait(false) is { IsDeleted: false } profile
            && DisplayName(name, person.UserName!) is var displayName && displayName != profile.DisplayName)
        {
            profile.Rename(displayName, time.GetUtcNow());
            await profiles.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static string DisplayName(string? name, string address)
    {
        name = name is { Length: > UserProfile.DisplayNameMaxLength } ? name[..UserProfile.DisplayNameMaxLength].Trim() : name;
        try
        {
            return UserProfile.NormalizeDisplayName(string.IsNullOrWhiteSpace(name) ? address.Split('@')[0] : name);
        }
        catch (DomainRuleException)
        {
            var fallback = address.Split('@')[0];
            return UserProfile.NormalizeDisplayName(fallback[..Math.Min(fallback.Length, UserProfile.DisplayNameMaxLength)]);
        }
    }

    private async Task RequireOwnDomainAsync(Guid organizationId, string address, CancellationToken cancellationToken)
    {
        string? domain = null;
        try
        {
            domain = VerifiedOrganizationDomain.NormalizeDomain(address[(address.LastIndexOf('@') + 1)..]);
        }
        catch (DomainRuleException)
        {
        }

        if (domain is null || address.LastIndexOf('@') <= 0
            || !(await organizations.ListVerifiedDomainsAsync(organizationId, cancellationToken).ConfigureAwait(false)).Any(d => d.IsVerified && d.Domain == domain))
        {
            throw ScimException.Value("The email address is not in a verified domain of the organization. Add the domain in the organization's settings, or leave this person out.");
        }
    }

    private async Task RequireFreeUserNameAsync(DirectoryPerson person, CancellationToken cancellationToken)
    {
        if (await store.IsUserNameTakenAsync(person.OrganizationId, person.NormalizedUserName!, person.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new ScimException(409, "uniqueness", "There is already a person with this userName.");
        }
    }

    private Task RecordAsync(string action, DirectoryPerson person, string detail, string value, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, null, "organization", person.OrganizationId.ToString(),
            new Dictionary<string, object?> { ["user"] = person.UserId.ToString(), [detail] = value }, cancellationToken: cancellationToken);

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ScimException(409, "uniqueness", "The person was changed at the same time. Try again.");
        }
    }

    private static ScimException NotFound() => new(404, null, "There is no such person.");
}
