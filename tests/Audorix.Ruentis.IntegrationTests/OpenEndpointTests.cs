using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>What answers without a sign-in is a decision (Phase 163): a new endpoint must ask for one, or be listed here.</summary>
public sealed class OpenEndpointTests
{
    private static readonly string[] Expected =
    [
        "* /health/live",
        "* /health/ready",
        "GET /api/v1/auth/config",
        "GET /api/v1/auth/csrf",
        "GET /api/v1/auth/external/callback",
        "GET /api/v1/auth/external/{provider}",
        "GET /api/v1/auth/organization-sso",
        "GET /api/v1/auth/organization-sso/complete/{organizationId:guid}",
        "GET /api/v1/auth/organization-sso/{organizationId:guid}",
        "GET /api/v1/auth/passkey/app",
        "GET /api/v1/meta",
        "GET /api/v1/notifications/phone/{id}",
        "GET /api/v1/setup/status",
        "GET /api/v1/widget/{widgetId:guid}/config",
        "GET /api/v1/widget/{widgetId:guid}/frame-policy",
        "POST /api/v1/auth/app/session",
        "POST /api/v1/auth/confirm-email",
        "POST /api/v1/auth/forgot-password",
        "POST /api/v1/auth/login",
        "POST /api/v1/auth/passkey",
        "POST /api/v1/auth/passkey/app",
        "POST /api/v1/auth/passkey/options",
        "POST /api/v1/auth/register",
        "POST /api/v1/auth/resend-confirmation",
        "POST /api/v1/auth/reset-password",
        "POST /api/v1/incoming/{secret}",
        "POST /api/v1/support/email/inbound",
        "POST /api/v1/widget/{widgetId:guid}/sessions",
    ];

    [Fact]
    public async Task Only_these_endpoints_answer_without_a_sign_in()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await TwoStepTests.StartAsync(db, new TwoStepTests.Clock());
        var open = api.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is null || e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"]).Select(m => $"{m} /{e.RoutePattern.RawText!.Trim('/')}"))
            .Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Expected, open);
    }
}
