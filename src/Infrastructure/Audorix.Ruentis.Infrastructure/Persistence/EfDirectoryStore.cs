using Audorix.Ruentis.Application.DirectorySync;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Phase 164: the organization's directory and the people it manages.</summary>
internal sealed partial class EfDirectoryStore(RuentisDbContext db) : IDirectoryStore
{
    public void Add(OrganizationDirectory directory) => db.OrganizationDirectories.Add(directory);

    public void Remove(OrganizationDirectory directory) => db.OrganizationDirectories.Remove(directory);

    public void Add(DirectoryPerson person) => db.DirectoryPeople.Add(person);

    public void Remove(DirectoryPerson person) => db.DirectoryPeople.Remove(person);

    public Task<OrganizationDirectory?> FindAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.OrganizationDirectories.FirstOrDefaultAsync(d => d.OrganizationId == organizationId, cancellationToken);

    public Task<OrganizationDirectory?> FindByTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        db.OrganizationDirectories.AsNoTracking().FirstOrDefaultAsync(d => d.TokenHash == tokenHash, cancellationToken);

    public Task TouchAsync(Guid organizationId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken) =>
        db.OrganizationDirectories.Where(d => d.OrganizationId == organizationId && (d.LastUsedAtTicks == null || d.LastUsedAtTicks < ifBeforeTicks))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastUsedAtTicks, nowTicks), cancellationToken);

    public async Task<DirectoryPersonView?> FindPersonAsync(Guid organizationId, Guid personId, CancellationToken cancellationToken)
    {
        var person = await db.DirectoryPeople.FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == personId && !p.IsRemoved, cancellationToken)
            .ConfigureAwait(false);
        return person is null ? null : (await WithMembershipAsync(organizationId, [person], cancellationToken).ConfigureAwait(false))[0];
    }

    public Task<DirectoryPerson?> FindPersonByAccountAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        db.DirectoryPeople.FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.UserId == userId, cancellationToken);

    public Task<bool> IsUserNameTakenAsync(Guid organizationId, string normalizedUserName, Guid? exceptPersonId, CancellationToken cancellationToken) =>
        db.DirectoryPeople.AnyAsync(p => p.OrganizationId == organizationId && p.NormalizedUserName == normalizedUserName && p.Id != exceptPersonId, cancellationToken);

    public async Task<(IReadOnlyList<DirectoryPersonView> People, int Total)> ListPeopleAsync(
        Guid organizationId, ScimFilter filter, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Nobody)
        {
            return ([], 0);
        }

        var people = db.DirectoryPeople.AsNoTracking().Where(p => p.OrganizationId == organizationId && !p.IsRemoved);
        if (filter.Id is { } id)
        {
            people = people.Where(p => p.Id == id);
        }

        if (filter.NormalizedUserName is { } userName)
        {
            people = people.Where(p => p.NormalizedUserName == userName);
        }

        if (filter.ExternalId is { } externalId)
        {
            people = people.Where(p => p.ExternalId == externalId);
        }

        if (filter.NormalizedEmail is { } email)
        {
            people = people.Where(p => p.NormalizedEmail == email);
        }

        var total = await people.CountAsync(cancellationToken).ConfigureAwait(false);
        var page = take == 0 || skip >= total ? []
            : await people.OrderBy(p => p.CreatedAtTicks).ThenBy(p => p.Id).Skip(skip).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (await WithMembershipAsync(organizationId, page, cancellationToken).ConfigureAwait(false), total);
    }

    public Task<int> CountActiveAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.DirectoryPeople.CountAsync(p => p.OrganizationId == organizationId && p.IsActive
            && db.OrganizationMembers.Any(m => m.OrganizationId == organizationId && m.UserId == p.UserId && m.Status == MembershipStatus.Active), cancellationToken);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    private async Task<IReadOnlyList<DirectoryPersonView>> WithMembershipAsync(Guid organizationId, IReadOnlyList<DirectoryPerson> people, CancellationToken cancellationToken)
    {
        var userIds = people.Where(p => p.UserId is not null).Select(p => p.UserId!.Value).ToList();
        var members = userIds.Count == 0 ? [] : (await db.OrganizationMembers.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.Status == MembershipStatus.Active && userIds.Contains(m.UserId))
            .Select(m => m.UserId).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        return people.Select(p => new DirectoryPersonView(p, p.UserId is { } userId && members.Contains(userId))).ToList();
    }
}

internal sealed class OrganizationDirectoryConfiguration : IEntityTypeConfiguration<OrganizationDirectory>
{
    public void Configure(EntityTypeBuilder<OrganizationDirectory> builder)
    {
        builder.ToTable("organization_directories");
        builder.HasKey(d => d.OrganizationId);
        builder.Property(d => d.OrganizationId).ValueGeneratedNever();
        builder.Property(d => d.TokenHash).HasMaxLength(64);
        builder.Property(d => d.TokenEnding).HasMaxLength(8);
        builder.Property(d => d.Revision).IsConcurrencyToken();
        builder.HasIndex(d => d.TokenHash).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DirectoryPersonConfiguration : IEntityTypeConfiguration<DirectoryPerson>
{
    public void Configure(EntityTypeBuilder<DirectoryPerson> builder)
    {
        builder.ToTable("directory_people");
        builder.Property(p => p.Id).ValueGeneratedNever();
        foreach (var name in new[]
        {
            nameof(DirectoryPerson.UserName), nameof(DirectoryPerson.NormalizedUserName), nameof(DirectoryPerson.ExternalId), nameof(DirectoryPerson.Email),
            nameof(DirectoryPerson.NormalizedEmail), nameof(DirectoryPerson.DisplayName), nameof(DirectoryPerson.FormattedName),
            nameof(DirectoryPerson.GivenName), nameof(DirectoryPerson.FamilyName),
        })
        {
            builder.Property<string?>(name).HasMaxLength(DirectoryPerson.ValueMaxLength);
        }

        builder.Ignore(p => p.Values);
        builder.HasIndex(p => new { p.OrganizationId, p.NormalizedUserName }).IsUnique();
        builder.HasIndex(p => new { p.OrganizationId, p.UserId }).IsUnique();
        builder.HasIndex(p => new { p.OrganizationId, p.CreatedAtTicks, p.Id });
        builder.HasIndex(p => p.UserId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<RuentisUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
