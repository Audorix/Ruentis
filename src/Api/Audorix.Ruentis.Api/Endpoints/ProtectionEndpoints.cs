using Audorix.Ruentis.Api.Administration;
using Audorix.Ruentis.Domain.Authorization;

namespace Audorix.Ruentis.Api.Endpoints;

/// <summary>Phase 162: what is protected and what is not.</summary>
internal static class ProtectionEndpoints
{
    public static RouteGroupBuilder MapProtectionEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/admin/protection", async (ProtectionOverview overview, CancellationToken ct) => TypedResults.Ok(await overview.GetAsync(ct)))
            .RequireAuthorization(Permissions.InstallationRead).WithTags("Administration")
            .WithSummary("Which connections and stored data are protected, and which are not.");
        return v1;
    }
}
