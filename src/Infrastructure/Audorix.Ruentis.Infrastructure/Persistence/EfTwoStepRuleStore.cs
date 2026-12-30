using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Persistence;

internal sealed class EfTwoStepRuleStore(RuentisDbContext db) : ITwoStepRuleStore
{
    public async Task<TwoStepSubject?> FindAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var account = await (
            from s in db.UserSessions.AsNoTracking()
            where s.Id == sessionId && s.UserId == userId
            join u in db.Users.AsNoTracking() on s.UserId equals u.Id
            select new { HasPassword = u.PasswordHash != null, u.TwoFactorEnabled, s.SignInMethod, HasPasskey = db.UserPasskeys.Any(p => p.UserId == userId) })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return null;
        }

        var organizations = await (
            from m in db.OrganizationMembers.AsNoTracking()
            where m.UserId == userId && m.Status == MembershipStatus.Active
            join o in db.Organizations.AsNoTracking() on m.OrganizationId equals o.Id
            where o.TwoStepFrom != null
            orderby o.Name
            select new { o.Id, o.Name, o.TwoStepFrom, o.TwoStepByProvider }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var roles = await (
            from ur in db.UserRoles.AsNoTracking()
            where ur.UserId == userId
            join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
            select r.Name!).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new TwoStepSubject(account.HasPassword, account.TwoFactorEnabled, account.SignInMethod, roles,
            organizations.Select(o => new TwoStepOrganizationRule(o.Id, o.Name, o.TwoStepFrom!.Value, o.TwoStepByProvider)).ToList(), account.HasPasskey);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> DescribeUseAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        (await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.TwoFactorEnabled, HasPassword = u.PasswordHash != null, HasPasskey = db.UserPasskeys.Any(p => p.UserId == u.Id) })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
        .ToDictionary(u => u.Id, u => TwoStepUse.Describe(u.TwoFactorEnabled, u.HasPassword, u.HasPasskey));
}
