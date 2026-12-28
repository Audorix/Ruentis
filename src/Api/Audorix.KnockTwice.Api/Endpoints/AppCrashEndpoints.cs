using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Diagnostics;
using Audorix.KnockTwice.Contracts.V1.Administration;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Diagnostics;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>Phase 146: crashes of the mobile app, reported with the person's agreement.</summary>
internal static class AppCrashEndpoints
{
    public static RouteGroupBuilder MapAppCrashEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapPost("/app-crashes", async (ReportAppCrashRequest request, HttpContext http, AppCrashService service, CancellationToken ct) =>
        {
            var platform = request.Platform?.Trim().ToLowerInvariant();
            if (platform is not ("android" or "ios"))
            {
                throw new RequestValidationException("platform", "app_crash_platform_invalid");
            }

            await service.ReportAsync(http.User.RequireUserId(),
                AppCrashDetails.Clean(platform, request.AppVersion, request.Build, request.OsVersion, request.Device, request.Screen, request.Name, request.Message, request.Stack), ct);
            return TypedResults.NoContent();
        }).RequireAuthorization().WithTags("App")
            .WithSummary("Reports a crash of the mobile app, after the person agreed. Who sent it is not stored. The same crash is counted, not stored again.");

        var admin = v1.MapGroup("/admin/app-crashes").WithTags("Administration");
        admin.MapGet(string.Empty, async (AppCrashService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(ct)).Select(c => new AppCrashResponse(
                c.Id, c.Count, Time(c.FirstSeenTicks), Time(c.LastSeenTicks), c.Platform, c.AppVersion, c.Build, c.OsVersion, c.Device, c.Screen, c.Name, c.Message, c.Stack)).ToList()))
            .RequireAuthorization(Permissions.InstallationRead)
            .WithSummary("Crashes of the mobile app that people agreed to report, latest first. Erased 90 days after the last report.");
        admin.MapDelete("/{crashId:guid}", async (Guid crashId, HttpContext http, AppCrashService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), crashId, ct);
            return TypedResults.NoContent();
        }).RequireAuthorization(Permissions.InstallationManage);
        admin.MapDelete(string.Empty, async (HttpContext http, AppCrashService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), null, ct);
            return TypedResults.NoContent();
        }).RequireAuthorization(Permissions.InstallationManage).WithSummary("Deletes every crash report.");
        return v1;
    }

    private static DateTimeOffset Time(long ticks) => new(ticks, TimeSpan.Zero);
}
