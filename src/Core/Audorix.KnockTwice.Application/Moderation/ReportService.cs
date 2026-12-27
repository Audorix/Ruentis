using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Contacts;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Messaging;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Application.Realtime;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Domain.Moderation;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Moderation;

/// <summary>Where reviewers read reports: one organization, or the installation (null).</summary>
public sealed record ReportScope(Guid? OrganizationId);

/// <summary>Reports (implemented by Infrastructure). Queries never return reports about the viewer.</summary>
public interface IReportStore
{
    void Add(AbuseReport report);

    Task<AbuseReport?> FindAsync(Guid reportId, ReportScope scope, Guid viewerId, CancellationToken cancellationToken);

    /// <summary>The reporter's own open report about the same message, or the same person in the same place.</summary>
    Task<AbuseReport?> FindOpenAsync(Guid reporterId, Guid reportedUserId, Guid? conversationId, Guid? messageId, CancellationToken cancellationToken);

    /// <summary>Open reports oldest first, closed ones by when they were closed, latest first.</summary>
    Task<IReadOnlyList<AbuseReport>> ListAsync(ReportScope scope, Guid viewerId, bool open, int skip, int take, CancellationToken cancellationToken);

    Task<int> CountAsync(ReportScope scope, Guid viewerId, bool open, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> ListAdministratorIdsAsync(CancellationToken cancellationToken);

    Task<int> EraseClosedAsync(long closedUntilTicks, CancellationToken cancellationToken);

    /// <summary>False when another reviewer changed the report first.</summary>
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);
}

/// <param name="ConversationId">Where it was seen; required with a message.</param>
/// <param name="MessageId">The reported message, or null to report a person.</param>
/// <param name="UserId">The reported person; taken from the message when there is one.</param>
public sealed record NewReport(Guid? ConversationId, Guid? MessageId, Guid? UserId, ReportReason Reason, string? Comment);

/// <param name="CanDeleteMessage">The reported message is still there.</param>
/// <param name="CanRemoveMember">Organization review: the person still belongs to the organization (or is its guest).</param>
/// <param name="CanDisableAccount">Installation review: the account can still sign in.</param>
public sealed record ReportView(
    AbuseReport Report, UserSummary? Reporter, UserSummary? Reported, UserSummary? ClosedBy, string? OrganizationName, string? ConversationTitle,
    bool CanDeleteMessage, bool CanRemoveMember, bool CanDisableAccount);

public sealed record ReportPage(IReadOnlyList<ReportView> Items, int Total, int Open);

public sealed record OpenReports(int Installation, IReadOnlyList<(Guid OrganizationId, int Open)> Organizations);

/// <summary>Phase 131: reports the receiver reviews changed; their apps count them again.</summary>
public sealed record ReportsChanged : IRealtimeEvent;

/// <summary>
/// Reports of messages and people (Phase 131, ADR-057, owner decisions of 2026-12-27). Reports from an
/// organization's chats go to its owners and administrators, reports from personal chats to the
/// installation's administrators, who also get reports about an organization's owner or
/// administrator. Reviewers see a copy of the reported message only, never the conversation, and
/// nobody sees reports about themselves. The reported person is not told.
/// </summary>
public sealed class ReportService(
    IReportStore reports,
    IConversationStore conversationStore,
    ConversationService conversations,
    MessagingService messaging,
    IAttachmentStore attachments,
    IOrganizationStore organizationStore,
    OrganizationService organizations,
    GuestService guests,
    IContactStore contacts,
    IUserDirectory directory,
    IAdminDirectory accounts,
    UserAdministrationService administration,
    IRealtimePublisher publisher,
    IRateCounter rate,
    AuditService audit,
    TimeProvider time)
{
    /// <summary>Owner decision: a report and its copy are erased this long after it was closed.</summary>
    public static readonly TimeSpan KeptAfterClosing = TimeSpan.FromDays(90);

    private const int MaxPerHour = 30;

    public async Task ReportAsync(Guid userId, NewReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!rate.TryAcquire($"reports:{userId:N}", MaxPerHour, TimeSpan.FromHours(1)))
        {
            throw new Widgets.TooManyRequestsException();
        }

        Guid? organizationId = null;
        Domain.Conversations.ConversationEvent? message = null;
        var reportedId = report.UserId;
        if (report.ConversationId is { } conversationId)
        {
            var (conversation, me) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
            organizationId = conversation.OrganizationId;
            if (report.MessageId is { } messageId)
            {
                message = await conversationStore.FindEntryAsync(conversationId, messageId, cancellationToken).ConfigureAwait(false);
                if (message is not { IsMessage: true, IsDeleted: false } || message.Sequence < me.VisibleFromSequence)
                {
                    throw new ResourceNotFoundException("message_not_found");
                }

                reportedId = message.ActorUserId;
            }
            else if (reportedId is not { } person || await conversationStore.FindParticipantAsync(conversationId, person, cancellationToken).ConfigureAwait(false) is null)
            {
                throw new ResourceNotFoundException("user_not_found");
            }
        }
        else if (report.MessageId is not null || reportedId is not { } person || !await KnowsAsync(userId, person, cancellationToken).ConfigureAwait(false))
        {
            throw new ResourceNotFoundException(report.MessageId is null ? "user_not_found" : "message_not_found");
        }

        // Asking twice is fine: the open report stands.
        if (await reports.FindOpenAsync(userId, reportedId!.Value, report.ConversationId, report.MessageId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return;
        }

        var aboutManager = organizationId is { } org
            && await organizationStore.FindMemberAsync(org, reportedId.Value, cancellationToken).ConfigureAwait(false)
                is { IsActive: true, Role: OrganizationRole.Owner or OrganizationRole.Administrator };
        var now = time.GetUtcNow();
        var created = AbuseReport.Create(Guid.CreateVersion7(now), userId, reportedId.Value, organizationId, aboutManager, report.Reason, report.Comment, report.ConversationId, now);
        if (message is not null)
        {
            var files = (await attachments.ListReadyForMessagesAsync([message.Id], cancellationToken).ConfigureAwait(false)).Select(a => a.FileName)
                .Concat(message.Documents.Select(d => d.Name)).ToList();
            created.CopyMessage(message.Id, message.Body, files, message.CreatedAtUtc);
        }

        reports.Add(created);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await TellReviewersAsync(created, cancellationToken).ConfigureAwait(false);
    }

    // ---- Review --------------------------------------------------------------------------------

    /// <summary>How many open reports wait for the person, wherever they review them.</summary>
    public async Task<OpenReports> CountOpenAsync(Guid userId, bool administrator, CancellationToken cancellationToken)
    {
        var installation = administrator ? await reports.CountAsync(new ReportScope(null), userId, true, cancellationToken).ConfigureAwait(false) : 0;
        var counts = new List<(Guid, int)>();
        foreach (var (organization, membership) in await organizationStore.ListActiveMembershipsAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            if (await organizations.HasPermissionAsync(userId, organization.Id, membership, ReviewPermission, OrganizationPermission.ManageMembers, cancellationToken).ConfigureAwait(false)
                && await reports.CountAsync(new ReportScope(organization.Id), userId, true, cancellationToken).ConfigureAwait(false) is > 0 and var open)
            {
                counts.Add((organization.Id, open));
            }
        }

        return new OpenReports(installation, counts);
    }

    public async Task<ReportPage> ListAsync(Guid userId, ReportScope scope, bool open, int skip, int take, CancellationToken cancellationToken)
    {
        await RequireReviewerAsync(userId, scope, cancellationToken).ConfigureAwait(false);
        var items = await reports.ListAsync(scope, userId, open, Math.Max(0, skip), Math.Clamp(take, 1, 50), cancellationToken).ConfigureAwait(false);
        var openCount = await reports.CountAsync(scope, userId, true, cancellationToken).ConfigureAwait(false);
        var total = open ? openCount : await reports.CountAsync(scope, userId, false, cancellationToken).ConfigureAwait(false);
        return new ReportPage(await ViewsAsync(items, scope, cancellationToken).ConfigureAwait(false), total, openCount);
    }

    public async Task<ReportView> CloseAsync(Guid userId, ReportScope scope, Guid reportId, string? note, CancellationToken cancellationToken)
    {
        var report = await RequireAsync(userId, scope, reportId, cancellationToken).ConfigureAwait(false);
        report.Close(userId, note, time.GetUtcNow());
        return await RecordAsync(userId, scope, report, AuditActions.ReportClosed, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ReportView> DeleteMessageAsync(Guid userId, ReportScope scope, Guid reportId, CancellationToken cancellationToken)
    {
        var report = await RequireAsync(userId, scope, reportId, cancellationToken).ConfigureAwait(false);
        if (report is not { ConversationId: { } conversationId, MessageId: { } messageId })
        {
            throw new ResourceNotFoundException("message_not_found");
        }

        await messaging.DeleteReportedAsync(userId, conversationId, messageId, cancellationToken).ConfigureAwait(false);
        report.RecordMessageDeleted();
        return await RecordAsync(userId, scope, report, AuditActions.ReportMessageDeleted, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends the person's membership (or guest access) and with it their organization conversations.</summary>
    public async Task<ReportView> RemoveMemberAsync(Guid userId, Guid organizationId, Guid reportId, CancellationToken cancellationToken)
    {
        var scope = new ReportScope(organizationId);
        var report = await RequireAsync(userId, scope, reportId, cancellationToken).ConfigureAwait(false);
        if (await organizationStore.FindMemberAsync(organizationId, report.ReportedUserId, cancellationToken).ConfigureAwait(false) is { IsActive: true })
        {
            await organizations.RemoveMemberAsync(userId, organizationId, report.ReportedUserId, cancellationToken).ConfigureAwait(false);
            await conversations.RemoveFromOrganizationAsync(userId, organizationId, report.ReportedUserId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await guests.RemoveGuestAsync(userId, organizationId, report.ReportedUserId, cancellationToken).ConfigureAwait(false);
        }

        report.RecordMemberRemoved();
        return await RecordAsync(userId, scope, report, AuditActions.ReportMemberRemoved, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Installation administrators: the account can no longer sign in anywhere. The caller closes its connections.</summary>
    public async Task<ReportView> DisableAccountAsync(Guid userId, Guid reportId, CancellationToken cancellationToken)
    {
        var scope = new ReportScope(null);
        var report = await RequireAsync(userId, scope, reportId, cancellationToken).ConfigureAwait(false);
        await administration.SetDisabledAsync(userId, report.ReportedUserId, true, cancellationToken).ConfigureAwait(false);
        report.RecordAccountDisabled();
        return await RecordAsync(userId, scope, report, AuditActions.ReportAccountDisabled, cancellationToken).ConfigureAwait(false);
    }

    // ---- Helpers -------------------------------------------------------------------------------

    private const string ReviewPermission = "organization.members.manage";

    /// <summary>The endpoints already checked the installation permission.</summary>
    private async Task RequireReviewerAsync(Guid userId, ReportScope scope, CancellationToken cancellationToken)
    {
        if (scope.OrganizationId is { } organizationId)
        {
            var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
            await organizations.RequirePermissionAsync(userId, organizationId, membership, ReviewPermission, OrganizationPermission.ManageMembers, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<AbuseReport> RequireAsync(Guid userId, ReportScope scope, Guid reportId, CancellationToken cancellationToken)
    {
        await RequireReviewerAsync(userId, scope, cancellationToken).ConfigureAwait(false);
        var report = await reports.FindAsync(reportId, scope, userId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("report_not_found");
        report.RequireOpen();
        return report;
    }

    /// <summary>Saves what was done and writes it to the audit log, without the reporter: the log has other readers.</summary>
    private async Task<ReportView> RecordAsync(Guid userId, ReportScope scope, AbuseReport report, string action, CancellationToken cancellationToken)
    {
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(action, userId, "report", report.Id.ToString(), new Dictionary<string, object?>
        {
            ["user"] = report.ReportedUserId,
            ["organization"] = report.OrganizationId,
            ["message"] = report.MessageId,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await TellReviewersAsync(report, cancellationToken).ConfigureAwait(false);
        return (await ViewsAsync([report], scope, cancellationToken).ConfigureAwait(false))[0];
    }

    /// <summary>Contacts, people asking for contact, colleagues, and people the caller already blocked.</summary>
    private async Task<bool> KnowsAsync(Guid userId, Guid otherId, CancellationToken cancellationToken) =>
        await contacts.AreContactsOrPendingAsync(userId, otherId, cancellationToken).ConfigureAwait(false)
        || await directory.SharesActiveOrganizationAsync(userId, otherId, cancellationToken).ConfigureAwait(false)
        || await contacts.FindBlockAsync(userId, otherId, cancellationToken).ConfigureAwait(false) is not null;

    private async Task TellReviewersAsync(AbuseReport report, CancellationToken cancellationToken)
    {
        var reviewers = new HashSet<Guid>();
        if (report.ForInstallation)
        {
            reviewers.UnionWith(await reports.ListAdministratorIdsAsync(cancellationToken).ConfigureAwait(false));
        }

        if (report.OrganizationId is { } organizationId)
        {
            reviewers.UnionWith((await organizationStore.ListActiveMembersAsync(organizationId, cancellationToken).ConfigureAwait(false))
                .Where(m => m.Can(OrganizationPermission.ManageMembers)).Select(m => m.UserId));
        }

        reviewers.Remove(report.ReportedUserId);
        if (reviewers.Count > 0)
        {
            await publisher.PublishToUsersAsync(reviewers, new ReportsChanged(), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<ReportView>> ViewsAsync(IReadOnlyList<AbuseReport> items, ReportScope scope, CancellationToken cancellationToken)
    {
        var people = await directory.GetSummariesAsync(items.SelectMany(r => new[] { r.ReporterId, r.ReportedUserId, r.ClosedByUserId ?? r.ReporterId }).Distinct().ToList(), cancellationToken)
            .ConfigureAwait(false);
        var present = (await conversationStore.FindEntriesAsync(items.Where(r => r.MessageId is not null).Select(r => r.MessageId!.Value).Distinct().ToList(), cancellationToken)
            .ConfigureAwait(false)).Where(e => !e.IsDeleted).Select(e => e.Id).ToHashSet();
        var titles = new Dictionary<Guid, string?>();
        var names = new Dictionary<Guid, string?>();
        var views = new List<ReportView>();
        foreach (var report in items)
        {
            if (report.ConversationId is { } conversationId && !titles.ContainsKey(conversationId))
            {
                titles[conversationId] = (await conversationStore.FindAsync(conversationId, cancellationToken).ConfigureAwait(false))?.Title;
            }

            if (report.OrganizationId is { } organizationId && !names.ContainsKey(organizationId))
            {
                names[organizationId] = (await organizationStore.FindOrganizationAsync(organizationId, cancellationToken).ConfigureAwait(false))?.Name;
            }

            var canRemove = report.IsOpen && scope.OrganizationId is { } own
                && (await organizationStore.FindMemberAsync(own, report.ReportedUserId, cancellationToken).ConfigureAwait(false) is { IsActive: true }
                    || await organizationStore.FindGuestAsync(own, report.ReportedUserId, cancellationToken).ConfigureAwait(false) is { } guest && guest.IsActiveAt(time.GetUtcNow()));
            var canDisable = report.IsOpen && scope.OrganizationId is null
                && await accounts.FindUserAsync(report.ReportedUserId, cancellationToken).ConfigureAwait(false) is { Disabled: false };
            views.Add(new ReportView(report, people.GetValueOrDefault(report.ReporterId), people.GetValueOrDefault(report.ReportedUserId),
                report.ClosedByUserId is { } closer ? people.GetValueOrDefault(closer) : null,
                report.OrganizationId is { } o ? names[o] : null, report.ConversationId is { } c ? titles[c] : null,
                report.IsOpen && report.MessageId is { } m && present.Contains(m), canRemove, canDisable));
        }

        return views;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await reports.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }
}
