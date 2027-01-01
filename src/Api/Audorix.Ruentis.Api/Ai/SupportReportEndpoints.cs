using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Contracts.V1.Ai;

namespace Audorix.Ruentis.Api.Ai;

/// <summary>Topics and trends of support cases on request (Phase 100, ADR-091).</summary>
internal static class SupportReportEndpoints
{
    public static RouteGroupBuilder MapSupportReportEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/organizations/{organizationId:guid}/support/report").RequireAuthorization().WithTags("Support");
        group.MapGet("", async (Guid organizationId, HttpContext http, SupportReportService service, CancellationToken ct) =>
            TypedResults.Ok(await GetAsync(http, service, organizationId, ct)))
            .WithSummary("The caller's report about the topics of support cases, counted from the cases they may see now, and whether they can have a new one. Deleted after 30 days.");
        group.MapPost("", async (Guid organizationId, StartSupportReportRequest request, HttpContext http, SupportReportService service, CancellationToken ct) =>
        {
            await service.StartAsync(http.User.RequireUserId(), organizationId, request.Days, request.Language, ct);
            return TypedResults.Accepted((string?)null, await GetAsync(http, service, organizationId, ct));
        }).WithSummary("Has AI name a topic for the cases of the last days that the caller may see, and of as many days before, in the background. At most 500 cases. Replaces the caller's earlier report.");
        group.MapDelete("", async (Guid organizationId, HttpContext http, SupportReportService service, CancellationToken ct) =>
        {
            await service.RemoveAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Stops and deletes the caller's report. Tags stay.");
        group.MapPost("/tags", async (Guid organizationId, TagSupportTopicRequest request, HttpContext http, SupportReportService service, CancellationToken ct) =>
            TypedResults.Ok(new TagSupportTopicResponse(await service.TagAsync(http.User.RequireUserId(), organizationId, request.Topic, ct))))
            .WithSummary("Adds a topic as a tag to its cases in the period (people who manage support cases).");
        return v1;
    }

    private static async Task<SupportReportsResponse> GetAsync(HttpContext http, SupportReportService service, Guid organizationId, CancellationToken ct)
    {
        var view = await service.GetAsync(http.User.RequireUserId(), organizationId, ct);
        return new SupportReportsResponse(view.Report is not { } r ? null : new SupportReportResponse(
            r.Running ? "running" : r.Report.FinishedAtTicks > 0 && r.Report.ErrorCode is null ? "done" : "stopped", r.Report.Days, new DateTimeOffset(r.Report.StartedAtTicks, TimeSpan.Zero),
            r.Report.Model, r.Total, r.Sorted, r.Report.Partial, r.Cases, r.Before, r.Other,
            r.Topics.Select(t => new SupportTopicResponse(t.Topic, t.About, t.Cases, t.Before, t.Untagged,
                t.Newest.Select(c => new SupportTopicCaseResponse(c.Id, c.CaseNumber, c.Subject)).ToList())).ToList(), r.Report.ErrorCode),
            view.Reason, AiEndpoints.ToReceiver(view.Provider), view.CanTag);
    }
}
