using System.Globalization;
using Audorix.Ruentis.Api.DirectorySync;
using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Api.Errors;
using Audorix.Ruentis.Api.Health;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Api.Realtime;
using Audorix.Ruentis.Application;
using Audorix.Ruentis.Application.Localization;
using Audorix.Ruentis.Infrastructure;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Persistence.PostgreSql;
using Audorix.Ruentis.Persistence.Sqlite;
using Audorix.Ruentis.Api.Administration;
using Audorix.Ruentis.Api.Widgets;
using Audorix.Ruentis.Api.SupportQueue;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Hosting;

/// <summary>Composition root: wires Application, Infrastructure and both database adapters.</summary>
public static class RuentisApiComposition
{
    public static WebApplicationBuilder AddRuentisApi(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        // Do not advertise the server implementation in responses.
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

        // Live settings (Phase 9): a database layer above the settings file, below the environment.
        builder.AddRuentisRuntimeSettings();

        services.AddRuentisCoreServices(builder.Configuration, builder.Environment.ContentRootPath);
        services.AddRuentisAdministration();
        services.AddOptions<NetworkSettings>().BindConfiguration(NetworkSettings.SectionName)
            .Validate(s => s.HttpsOnlyDays is >= -1 and <= 730, "Network:HttpsOnlyDays must be between -1 and 730.").ValidateOnStart();
        services.AddSingleton(sp => KeyProtection.ServerKeyLocation.Find(sp, builder.Configuration, builder.Environment.ContentRootPath));
        services.AddScoped<ProtectionOverview>();
        services.AddRuentisRequestLocalization();
        services.AddRuentisProblemDetails();
        services.AddRuentisRealtime();
        // Phase 21: Redis backplane, shared presence and shared rate limits when ScaleOut:Redis is set.
        ScaleOut.ScaleOutSetup.AddRuentisScaleOut(services, builder.Configuration);
        services.AddRuentisWidgets();
        Search.SearchSetup.AddRuentisSearchIndexing(services);
        Notifications.NotificationSetup.AddRuentisNotificationDispatch(services);
        Planning.PlanningSetup.AddRuentisPlanningDispatch(services);
        services.AddRuentisOpenApi("REST API of Ruentis. Application endpoints live under /api/v1/.");

        // Phase 173, last: installed modules may add to what is there, never change it.
        Modules.ModuleSetup.AddRuentisModules(services, builder.Configuration, builder.Environment.ContentRootPath);

        return builder;
    }

    /// <summary>OpenAPI document generation; exposed only when <c>OpenApi:Enabled</c> (see <see cref="UseRuentisOpenApi"/>).</summary>
    internal static IServiceCollection AddRuentisOpenApi(this IServiceCollection services, string description)
    {
        services.AddOptions<OpenApiSettings>().BindConfiguration(OpenApiSettings.SectionName);
        services.AddOpenApi(OpenApiSettings.DocumentName, options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Ruentis API";
            document.Info.Version = OpenApiSettings.DocumentName;
            document.Info.Description = description;
            return Task.CompletedTask;
        }));
        return services;
    }

    /// <summary>Serves <c>/openapi/v1.json</c> and Swagger UI at <c>/swagger</c> when <c>OpenApi:Enabled</c>.</summary>
    internal static WebApplication UseRuentisOpenApi(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<OpenApiSettings>>().Value.Enabled)
        {
            app.MapOpenApi("/openapi/{documentName}.json");

            // Swagger UI renders the document above; it has no generator of its own.
            app.UseSwaggerUI(ui =>
            {
                ui.RoutePrefix = OpenApiSettings.SwaggerUiPath;
                ui.SwaggerEndpoint($"/openapi/{OpenApiSettings.DocumentName}.json", "Ruentis API v1");
                ui.DocumentTitle = "Ruentis API";
            });
        }

        return app;
    }

    /// <summary>
    /// Application, Infrastructure, both database adapters and Identity. Shared by the HTTP host
    /// and the setup wizard, which builds the same graph over candidate settings to validate
    /// them, migrate the database and create the first administrator.
    /// </summary>
    internal static IServiceCollection AddRuentisCoreServices(this IServiceCollection services, IConfiguration configuration, string contentRoot)
    {
        services.AddOptions<LocalizationSettings>()
            .BindConfiguration(LocalizationSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<LocalizationSettings>, LocalizationSettingsValidator>();
        services.AddOptions<Application.Users.DiscoverySettings>().BindConfiguration(Application.Users.DiscoverySettings.SectionName);
        services.AddOptions<Application.Organizations.OrganizationSettings>()
            .BindConfiguration(Application.Organizations.OrganizationSettings.SectionName)
            .Validate(s => !string.IsNullOrWhiteSpace(s.DefaultWorkspaceName) && s.DefaultWorkspaceName.Length <= 80,
                "Organizations:DefaultWorkspaceName must be 1-80 characters.")
            .ValidateOnStart();
        services.AddOptions<Application.Conversations.ConversationSettings>()
            .BindConfiguration(Application.Conversations.ConversationSettings.SectionName)
            .Validate(s => s.MaxGroupParticipants is >= 2 and <= 10000, "Conversations:MaxGroupParticipants must be between 2 and 10000.")
            .ValidateOnStart();

        services.AddOptions<Application.Demo.DemoDataSettings>().BindConfiguration(Application.Demo.DemoDataSettings.SectionName)
            .PostConfigure<Microsoft.Extensions.Hosting.IHostEnvironment>((s, env) =>
            {
                if (!string.IsNullOrWhiteSpace(s.AvatarsPath))
                {
                    s.AvatarsPath = Path.GetFullPath(s.AvatarsPath, env.ContentRootPath);
                }
            });
        services.AddSingleton<Administration.DemoDataJobs>();
        services.AddOptions<Application.Messaging.MessagingSettings>()
            .BindConfiguration(Application.Messaging.MessagingSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Messaging.MessagingSettings>, Identity.DelegatingValidator<Application.Messaging.MessagingSettings>>(
            _ => new Identity.DelegatingValidator<Application.Messaging.MessagingSettings>(s => s.Validate()));

        services.AddOptions<Application.Attachments.AttachmentSettings>()
            .BindConfiguration(Application.Attachments.AttachmentSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Attachments.AttachmentSettings>, Identity.DelegatingValidator<Application.Attachments.AttachmentSettings>>(
            _ => new Identity.DelegatingValidator<Application.Attachments.AttachmentSettings>(s => s.Validate()));
        services.AddOptions<Application.PrivateChats.PrivateChatSettings>()
            .BindConfiguration(Application.PrivateChats.PrivateChatSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.PrivateChats.PrivateChatSettings>, Identity.DelegatingValidator<Application.PrivateChats.PrivateChatSettings>>(
            _ => new Identity.DelegatingValidator<Application.PrivateChats.PrivateChatSettings>(s => s.Validate()));

        services.AddOptions<Application.Administration.AuditSettings>()
            .BindConfiguration(Application.Administration.AuditSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Administration.AuditSettings>, Identity.DelegatingValidator<Application.Administration.AuditSettings>>(
            _ => new Identity.DelegatingValidator<Application.Administration.AuditSettings>(s => s.Validate()));
        services.TryAddScoped<Application.Administration.IAuditContext, Administration.NoAuditContext>();

        services.AddOptions<Application.Administration.RetentionSettings>()
            .BindConfiguration(Application.Administration.RetentionSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Administration.RetentionSettings>, Identity.DelegatingValidator<Application.Administration.RetentionSettings>>(
            _ => new Identity.DelegatingValidator<Application.Administration.RetentionSettings>(s => s.Validate()));

        services.AddOptions<Application.Exports.ExportSettings>()
            .BindConfiguration(Application.Exports.ExportSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Exports.ExportSettings>, Identity.DelegatingValidator<Application.Exports.ExportSettings>>(
            _ => new Identity.DelegatingValidator<Application.Exports.ExportSettings>(s => s.Validate()));

        services.AddOptions<Application.Drives.MicrosoftDriveSettings>()
            .BindConfiguration(Application.Drives.MicrosoftDriveSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Drives.MicrosoftDriveSettings>, Identity.DelegatingValidator<Application.Drives.MicrosoftDriveSettings>>(
            _ => new Identity.DelegatingValidator<Application.Drives.MicrosoftDriveSettings>(s => s.Validate()));

        services.AddOptions<Application.Importing.ImportSettings>()
            .BindConfiguration(Application.Importing.ImportSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Importing.ImportSettings>, Identity.DelegatingValidator<Application.Importing.ImportSettings>>(
            _ => new Identity.DelegatingValidator<Application.Importing.ImportSettings>(s => s.Validate()));

        services.AddOptions<Application.Search.SearchSettings>()
            .BindConfiguration(Application.Search.SearchSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Search.SearchSettings>, Identity.DelegatingValidator<Application.Search.SearchSettings>>(
            _ => new Identity.DelegatingValidator<Application.Search.SearchSettings>(s => s.Validate()));

        services.AddOptions<Application.Notifications.NotificationSettings>()
            .BindConfiguration(Application.Notifications.NotificationSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Notifications.NotificationSettings>, Identity.DelegatingValidator<Application.Notifications.NotificationSettings>>(
            _ => new Identity.DelegatingValidator<Application.Notifications.NotificationSettings>(s => s.Validate()));

        services.AddOptions<Application.Planning.PlanningSettings>()
            .BindConfiguration(Application.Planning.PlanningSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Planning.PlanningSettings>, Identity.DelegatingValidator<Application.Planning.PlanningSettings>>(
            _ => new Identity.DelegatingValidator<Application.Planning.PlanningSettings>(s => s.Validate()));

        services.AddOptions<Application.Widgets.WidgetSettings>()
            .BindConfiguration(Application.Widgets.WidgetSettings.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<Application.Widgets.WidgetSettings>, Identity.DelegatingValidator<Application.Widgets.WidgetSettings>>(
            _ => new Identity.DelegatingValidator<Application.Widgets.WidgetSettings>(s => s.Validate()));

        services.AddRuentisApplication();
        services.AddRuentisInfrastructure();
        services.AddSupportRoutingQueue();
        services.AddSupportEmail();
        services.AddHostedService<SupportQueue.AttachmentStorageMigrationWorker>();

        // Local attachment storage: relative paths are relative to the content root, like the SQLite file.
        services.PostConfigure<Infrastructure.Storage.StorageOptions>(options =>
        {
            if (!string.IsNullOrWhiteSpace(options.Local.Path))
            {
                options.Local.Path = Path.GetFullPath(options.Local.Path, contentRoot);
            }
        });

        services.PostConfigure<Infrastructure.KeyProtection.KeyProtectionOptions>(options =>
        {
            options.KeyFile = Absolute(options.KeyFile);
            options.PreviousKeyFile = Absolute(options.PreviousKeyFile);
            string? Absolute(string? path) => string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path.Trim(), contentRoot);
        });
        services.AddSingleton<KeyProtection.DataKeyState>();
        services.AddHostedService<KeyProtection.DataKeyWorker>();
        services.AddSingleton<KeyProtection.FileProtectionState>();
        services.AddHostedService<KeyProtection.FileProtectionWorker>();

        // Both adapters ship in the host; Database:Provider selects exactly one at runtime.
        services.AddRuentisDatabaseProviders(contentRoot);
        services.AddLocalization(options => options.ResourcesPath = "Resources");
        services.AddRuentisIdentity(configuration);
        Integrations.IntegrationSetup.AddRuentisIntegrations(services);
        services.AddRuentisDirectorySync();
        services.AddHostedService<Tickets.TicketWorker>();
        services.AddOptions<Application.Recovery.BackupSettings>().BindConfiguration(Application.Recovery.BackupSettings.SectionName)
            .Validate(s => s.IsValid(), "Backup:MaxAge must be 1 hour to 90 days.").ValidateOnStart();
        services.AddHostedService<Recovery.BackupWarningWorker>();
        services.AddHostedService<Ai.AiLimitWarningWorker>();
        services.AddHostedService<Ai.AiJobWorker>();
        services.AddHostedService<Ai.KnowledgeWorker>();
        return services;
    }

    internal static IServiceCollection AddRuentisDatabaseProviders(this IServiceCollection services, string contentRoot)
    {
        services.AddSingleton<IDatabaseProvider>(new SqliteDatabaseProvider(contentRoot));
        services.AddSingleton<IDatabaseProvider, PostgreSqlDatabaseProvider>();
        return services;
    }

    /// <summary>Request cultures from <see cref="LocalizationSettings"/> (registered separately).</summary>
    internal static IServiceCollection AddRuentisRequestLocalization(this IServiceCollection services)
    {
        services.AddLocalization(options => options.ResourcesPath = "Resources");
        services.AddOptions<RequestLocalizationOptions>()
            .Configure<IOptions<LocalizationSettings>>((options, settings) =>
            {
                // Every shipped language is technically available; which ones are offered (and the
                // default) is decided per request from the live settings (Phase 9).
                var cultures = LocalizationSettings.AvailableLanguages
                    .Select(CultureInfo.GetCultureInfo)
                    .ToList();
                options.DefaultRequestCulture = new RequestCulture(settings.Value.DefaultLanguage);
                options.SupportedCultures = cultures;
                options.SupportedUICultures = cultures;
                options.FallBackToParentCultures = true;
                options.FallBackToParentUICultures = true;
                options.RequestCultureProviders.Insert(0, new LiveLanguageCultureProvider());
            });
        return services;
    }

    internal static WebApplication UseRuentisForwardedHeaders(this WebApplication app) => NetworkSettings.UseForwardedHeadersFrom(app);

    /// <summary>Request log, localization, problem responses and security headers; the start of both pipelines.</summary>
    internal static WebApplication UseRuentisRequestBasics(this WebApplication app)
    {
        // Outermost, so the logged status is the one the client got (after error handling).
        app.UseRuentisRequestLogging();
        // Localization first so error responses produced further out use the request language.
        app.UseRequestLocalization();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.Use(static (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            return next(context);
        });
        return app;
    }

    public static WebApplication UseRuentisApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseRuentisForwardedHeaders();
        app.UseRuentisHttpsOnly();
        app.UseRuentisRequestBasics();
        app.UseRuentisRealtimeOriginCheck();
        app.UseOrganizationOidcCallbackRegistration();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseTwoStepRules();
        app.UseRateLimiter();

        app.MapRuentisHealthEndpoints();
        app.UseRuentisOpenApi();
        app.MapGroup("/api/v1").MapRuentisV1Endpoints();
        app.MapRuentisScim();
        Integrations.IncomingMessageEndpoints.MapIncomingMessages(app);
        Integrations.BotEndpoints.MapBotApi(app);
        Endpoints.IntegrationEndpoints.MapIntegrationPosting(app);
        app.MapRuentisRealtime();
        app.MapRuentisWidgets();
        Modules.ModuleSetup.MapRuentisModules(app);

        return app;
    }
}

/// <summary>
/// Reverse proxies whose <c>X-Forwarded-For</c>/<c>X-Forwarded-Proto</c> are believed, so per-IP
/// limits (sign-in, anonymous widget sessions) see the real client. Empty (the default) believes
/// no one. List only addresses that every request must pass through: a client that can reach the
/// API directly from a listed network could otherwise claim any address.
/// </summary>
public sealed class NetworkSettings
{
    public const string SectionName = "Network";

    /// <summary>IP addresses or CIDR networks, e.g. <c>10.0.0.5</c> or <c>172.18.0.0/16</c>.</summary>
    public IList<string> TrustedProxies { get; } = [];

    /// <summary>
    /// For how many days browsers remember to open the public address only with HTTPS (Phase 162). 0 makes them forget
    /// it; -1 sends nothing, for a proxy that sends its own <c>Strict-Transport-Security</c>.
    /// </summary>
    public int HttpsOnlyDays { get; set; } = 30;

    internal static WebApplication UseForwardedHeadersFrom(WebApplication app)
    {
        var settings = app.Configuration.GetSection(SectionName).Get<NetworkSettings>() ?? new();
        if (settings.TrustedProxies.Count == 0)
        {
            return app;
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            // Walk back through the chain only while the hop is a trusted proxy (TLS proxy → nginx → API
            // is two hops); the first untrusted address is the client.
            ForwardLimit = null,
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var entry in settings.TrustedProxies)
        {
            var value = entry.Trim();
            if (System.Net.IPNetwork.TryParse(value, out var network))
            {
                options.KnownIPNetworks.Add(network);
            }
            else if (System.Net.IPAddress.TryParse(value, out var address))
            {
                options.KnownProxies.Add(address);
            }
            else
            {
                throw new InvalidOperationException($"Network:TrustedProxies contains '{value}', which is neither an IP address nor a CIDR network.");
            }
        }

        app.UseForwardedHeaders(options);
        return app;
    }
}

/// <summary>
/// OpenAPI document and Swagger UI exposure. Enabled in <c>appsettings.Development.json</c>;
/// disabled by default elsewhere so production does not publish its surface unless an operator opts in.
/// </summary>
public sealed class OpenApiSettings
{
    public const string SectionName = "OpenApi";
    public const string DocumentName = "v1";
    public const string SwaggerUiPath = "swagger";

    public bool Enabled { get; set; }
}

internal sealed class LocalizationSettingsValidator : IValidateOptions<LocalizationSettings>
{
    public ValidateOptionsResult Validate(string? name, LocalizationSettings options)
    {
        var errors = options.Validate();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
