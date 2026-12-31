using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Contracts.Errors;
using Audorix.Ruentis.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace Audorix.Ruentis.Api.Identity;

/// <summary>
/// The endpoint also answers people who still have to set up two-step sign-in: their own account, and
/// signing out. With <paramref name="OwnUserRouteValue"/> only when that route value is the caller.
/// </summary>
internal sealed record AllowedWithoutTwoStep(string? OwnUserRouteValue = null);

/// <summary>
/// Holds back signed-in people whose session does not meet a two-step rule in force (Phase 156). Every
/// endpoint that needs a sign-in is covered, also the realtime connection, unless it is marked with
/// <see cref="AllowedWithoutTwoStep"/>. The rule for administrators only covers administration.
/// </summary>
internal static class TwoStepRuleMiddleware
{
    public static WebApplication UseTwoStepRules(this WebApplication app)
    {
        app.Use(static async (context, next) =>
        {
            if (await IsHeldBackAsync(context).ConfigureAwait(false))
            {
                await AuthEndpoints.Problem(StatusCodes.Status403Forbidden, ErrorCodes.TwoStepSetupRequired).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
        });
        return app;
    }

    private static async Task<bool> IsHeldBackAsync(HttpContext context)
    {
        // Visitors of a website chat and service accounts have no session id.
        if (context.GetEndpoint() is not { } endpoint
            || endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>() is not { Count: > 0 } authorize
            || context.User.GetUserId() is not { } userId || context.User.GetSessionId() is not { } sessionId)
        {
            return false;
        }

        if (endpoint.Metadata.GetMetadata<AllowedWithoutTwoStep>() is { } allowed
            && (allowed.OwnUserRouteValue is null
                || (Guid.TryParse(context.GetRouteValue(allowed.OwnUserRouteValue)?.ToString(), out var target) && target == userId)))
        {
            return false;
        }

        var unmet = await context.RequestServices.GetRequiredService<TwoStepRuleService>()
            .FindBlockingAsync(userId, sessionId, context.RequestAborted).ConfigureAwait(false);
        return unmet is not null
            && (unmet.AppBlocked || authorize.Any(a => a.Policy is { } policy && (Permissions.All.Contains(policy) || Permissions.IsOfModule(policy))));
    }
}
