using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Moderation;
using Audorix.KnockTwice.Contracts.V1.Moderation;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Moderation;
using Microsoft.AspNetCore.Authorization;
using static Audorix.KnockTwice.Api.Endpoints.OrganizationEndpoints;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>Phase 131: reporting messages and people, and reviewing the reports.</summary>
internal static class ReportEndpoints
{
    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder v1)
    {
        var reports = v1.MapGroup("/reports").RequireAuthorization().WithTags("Reports");
        reports.MapPost(string.Empty, async (CreateReportRequest request, HttpContext http, ReportService service, CancellationToken ct) =>
        {
            await service.ReportAsync(http.User.RequireUserId(),
                new NewReport(request.ConversationId, request.MessageId, request.UserId, ParseReason(request.Reason), request.Comment), ct);
            return TypedResults.NoContent();
        }).WithSummary("Reports a message or a person. From an organization's chats it goes to the organization's owners and administrators, otherwise to the installation's administrators. The person is not told. Repeating an open report changes nothing.");
        reports.MapGet("/open", async (HttpContext http, IAuthorizationService authorization, ReportService service, CancellationToken ct) =>
        {
            var administrator = (await authorization.AuthorizeAsync(http.User, http, Permissions.UsersManage)).Succeeded;
            var open = await service.CountOpenAsync(http.User.RequireUserId(), administrator, ct);
            return TypedResults.Ok(new OpenReportsResponse(open.Installation, open.Organizations.Select(o => new OrganizationOpenReportsResponse(o.OrganizationId, o.Open)).ToList()));
        }).WithSummary("How many open reports the caller can review, by place.");

        // Owners and administrators of one organization; the service checks the membership.
        var organization = v1.MapGroup("/organizations/{organizationId:guid}/reports").RequireAuthorization().WithTags("Reports");
        organization.MapGet(string.Empty, async (Guid organizationId, string? state, int? skip, int? take, HttpContext http, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.ListAsync(http.User.RequireUserId(), new ReportScope(organizationId), IsOpen(state), skip ?? 0, take ?? 20, ct))))
            .WithSummary("Reports from the organization's chats (owners and administrators). state: open (default, oldest first) or closed. Never includes reports about the caller.");
        organization.MapPost("/{reportId:guid}/close", async (Guid organizationId, Guid reportId, CloseReportRequest request, HttpContext http, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.CloseAsync(http.User.RequireUserId(), new ReportScope(organizationId), reportId, request.Note, ct))))
            .WithSummary("Closes a report, with a note for other reviewers. It is erased 90 days later.");
        organization.MapPost("/{reportId:guid}/delete-message", async (Guid organizationId, Guid reportId, HttpContext http, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.DeleteMessageAsync(http.User.RequireUserId(), new ReportScope(organizationId), reportId, ct))))
            .WithSummary("Deletes the reported message for everybody.");
        organization.MapPost("/{reportId:guid}/remove-member", async (Guid organizationId, Guid reportId, HttpContext http, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.RemoveMemberAsync(http.User.RequireUserId(), organizationId, reportId, ct))))
            .WithSummary("Removes the reported person from the organization and its conversations.");

        var installation = v1.MapGroup("/admin/reports").RequireAuthorization(Permissions.UsersManage).WithTags("Administration");
        installation.MapGet(string.Empty, async (string? state, int? skip, int? take, HttpContext http, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.ListAsync(http.User.RequireUserId(), new ReportScope(null), IsOpen(state), skip ?? 0, take ?? 20, ct))))
            .WithSummary("Reports from personal chats, and reports about owners and administrators of organizations.");
        installation.MapPost("/{reportId:guid}/close", async (Guid reportId, CloseReportRequest request, HttpContext http, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.CloseAsync(http.User.RequireUserId(), new ReportScope(null), reportId, request.Note, ct))));
        installation.MapPost("/{reportId:guid}/delete-message", async (Guid reportId, HttpContext http, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.DeleteMessageAsync(http.User.RequireUserId(), new ReportScope(null), reportId, ct))));
        installation.MapPost("/{reportId:guid}/disable-account", async (Guid reportId, HttpContext http, ReportService service, IServiceProvider services, CancellationToken ct) =>
        {
            var result = await service.DisableAccountAsync(http.User.RequireUserId(), reportId, ct);
            await AdminEndpoints.DisconnectAsync(services, ct);
            return TypedResults.Ok(ToResponse(result));
        }).WithSummary("Disables the reported person's account and signs it out everywhere.");
        return v1;
    }

    private static bool IsOpen(string? state) => state?.Trim().ToLowerInvariant() switch
    {
        null or "" or "open" => true,
        "closed" => false,
        _ => throw new RequestValidationException("state", "report_state_invalid"),
    };

    private static ReportReason ParseReason(string? reason) => reason?.Trim().ToLowerInvariant() switch
    {
        "spam" => ReportReason.Spam,
        "harassment" => ReportReason.Harassment,
        "hate" => ReportReason.Hate,
        "violence" => ReportReason.Violence,
        "sexual" => ReportReason.Sexual,
        "other" => ReportReason.Other,
        _ => throw new RequestValidationException("reason", "report_reason_invalid"),
    };

    private static ReportPageResponse ToResponse(ReportPage page) => new(page.Items.Select(ToResponse).ToList(), page.Total, page.Open);

    private static ReportResponse ToResponse(ReportView view)
    {
        var r = view.Report;
        return new ReportResponse(
            r.Id, r.Reason.ToString().ToLowerInvariant(), r.Comment, Time(r.CreatedTicks), view.Reporter is { } reporter ? ToUser(reporter) : null,
            view.Reported is { } reported ? ToUser(reported) : null, r.OrganizationId, view.OrganizationName, view.ConversationTitle,
            r.MessageId is null ? null : new ReportedMessageResponse(r.MessageBody, r.MessageFiles, Time(r.MessageSentTicks ?? r.CreatedTicks)),
            view.CanDeleteMessage, view.CanRemoveMember, view.CanDisableAccount, r.MessageDeleted, r.MemberRemoved, r.AccountDisabled,
            r.ClosedTicks is { } closed ? Time(closed) : null, view.ClosedBy is { } closer ? ToUser(closer) : null, r.CloseNote);
    }

    private static DateTimeOffset Time(long ticks) => new(ticks, TimeSpan.Zero);
}
