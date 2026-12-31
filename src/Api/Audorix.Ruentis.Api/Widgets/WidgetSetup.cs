using Audorix.Ruentis.Application.Widgets;
using Microsoft.AspNetCore.Authentication;

namespace Audorix.Ruentis.Api.Widgets;

/// <summary>Registration of the embedded chat: visitor authentication, its policy, the widget hub and its endpoints.</summary>
internal static class WidgetSetup
{
    public static IServiceCollection AddRuentisWidgets(this IServiceCollection services)
    {
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, VisitorAuthenticationHandler>(VisitorAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder().AddPolicy(VisitorAuthenticationHandler.PolicyName, policy => policy
            .AddAuthenticationSchemes(VisitorAuthenticationHandler.SchemeName)
            .RequireAuthenticatedUser());
        services.AddSingleton<WidgetConnections>();
        services.AddHostedService<WidgetConnectionSweeper>();
        services.AddHostedService<WebsiteAssistantDispatcher>();
        return services;
    }

    public static WebApplication MapRuentisWidgets(this WebApplication app)
    {
        app.MapGroup("/api/v1/widget").MapWidgetEndpoints();
        SupportQueue.SupportEmailSetup.MapSupportEmail(app);
        app.MapHub<WidgetHub>(VisitorAuthenticationHandler.HubPath).RequireAuthorization(VisitorAuthenticationHandler.PolicyName);
        return app;
    }
}
