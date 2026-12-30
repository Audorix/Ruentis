using Audorix.Ruentis.Domain.Authorization;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>
/// Who may still read the website cases they take part in, as a condition for queries (Phase 163). The same rule as
/// <c>ConversationService.GetSupportAccessAsync</c>: someone who may no longer open a case is not sent its messages either.
/// </summary>
internal static class SupportReaders
{
    private const string Access = "support.access";
    private const string Read = "support.cases.read";

    public static IQueryable<SupportReader> Refused(RuentisDbContext db)
    {
        var decisions =
            from groupRole in db.AccessRoleGroupAssignments
            join scopedGroup in db.AccessGroups on groupRole.GroupId equals scopedGroup.Id
            where scopedGroup.Scope == PermissionScopes.Installation || scopedGroup.Scope == PermissionScopes.Organization
            join permission in db.AccessRolePermissions on groupRole.RoleId equals permission.RoleId
            where permission.PermissionKey == Access || permission.PermissionKey == Read
            select new { groupRole.GroupId, scopedGroup.OrganizationId, permission.PermissionKey, permission.Effect };
        var mine =
            from decision in decisions
            join groupMember in db.AccessGroupMembers on decision.GroupId equals groupMember.GroupId
            select new { decision.OrganizationId, decision.PermissionKey, decision.Effect, groupMember.UserId };
        return db.OrganizationMembers
            .Where(m =>
                mine.Any(d => d.UserId == m.UserId && (d.OrganizationId == null || d.OrganizationId == m.OrganizationId)
                    && d.PermissionKey == Access && d.Effect == PermissionEffect.Deny)
                || (decisions.Any(d => d.OrganizationId == m.OrganizationId && d.PermissionKey == Access)
                    && !mine.Any(d => d.UserId == m.UserId && (d.OrganizationId == null || d.OrganizationId == m.OrganizationId)
                        && d.PermissionKey == Access && d.Effect == PermissionEffect.Allow))
                || (decisions.Any(d => d.OrganizationId == m.OrganizationId && d.PermissionKey == Read)
                    && (mine.Any(d => d.UserId == m.UserId && (d.OrganizationId == null || d.OrganizationId == m.OrganizationId)
                            && d.PermissionKey == Read && d.Effect == PermissionEffect.Deny)
                        || !mine.Any(d => d.UserId == m.UserId && (d.OrganizationId == null || d.OrganizationId == m.OrganizationId)
                            && d.PermissionKey == Read && d.Effect == PermissionEffect.Allow))))
            .Select(m => new SupportReader { OrganizationId = m.OrganizationId, UserId = m.UserId });
    }
}

internal sealed class SupportReader
{
    public Guid OrganizationId { get; init; }

    public Guid UserId { get; init; }
}
