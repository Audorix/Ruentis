using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Contracts.Errors;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Modules;
using Microsoft.AspNetCore.Authorization;

namespace Audorix.Ruentis.Api.Modules;

internal static class ModuleSetup
{
    /// <summary>Loads the installed modules and adds their services. Without <c>Modules:Folder</c> there are none.</summary>
    public static IServiceCollection AddRuentisModules(this IServiceCollection services, IConfiguration configuration, string contentRoot)
    {
        var log = new ModuleLog();
        var catalog = ModuleLoader.Load(configuration[ModuleSettings.FolderKey], contentRoot, log);
        foreach (var module in catalog.Working.ToList())
        {
            AddServices(services, configuration, module, log);
        }

        var registry = catalog.CreateRegistry();
        services.AddSingleton(catalog);
        services.AddSingleton(log);
        services.AddSingleton(registry); // Instead of the one without modules.
        services.AddScoped<IModuleDatabase, ModuleDatabase>();
        services.AddScoped(typeof(IModuleHost<>), typeof(ModuleHost<>));
        services.AddScoped(typeof(IModuleSchedule<>), typeof(ModuleSchedule<>));
        services.AddScoped(typeof(IModuleAi<>), typeof(ModuleAi<>));
        services.AddScoped<Application.Recurring.IRecurringTaskRunner, ModuleTaskRunner>();
        services.AddSingleton<Application.Widgets.IWebsiteAssistants, ModuleWebsiteAssistants>();
        if (catalog.Working.Any())
        {
            var authorization = services.AddAuthorizationBuilder();
            foreach (var permission in registry.Modules.Where(p => p.Scope == PermissionScopes.Installation))
            {
                authorization.AddPolicy(permission.Key, policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission.Key)));
            }

            services.AddHostedService<ModuleRunner>();
        }

        return services;
    }

    /// <summary>What a module adds counts only if it added without an error, and only additions.</summary>
    private static void AddServices(IServiceCollection services, IConfiguration configuration, InstalledModule module, ModuleLog log)
    {
        var before = services.ToArray();
        try
        {
            module.Module!.AddServices(services, configuration.GetSection(ModuleSettings.SettingsSection(module.Id)));
            if (services.Count < before.Length || !services.Take(before.Length).SequenceEqual(before))
            {
                Undo("It removed or replaced services of the server.", null);
            }
            else if (services.Skip(before.Length).FirstOrDefault(IsNotAllowed) is { } refused)
            {
                Undo($"It adds {refused.ServiceType.Name}, which modules must not do.", null);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Undo("Adding its services failed.", ex);
        }

        void Undo(string reason, Exception? exception)
        {
            services.Clear();
            foreach (var descriptor in before)
            {
                services.Add(descriptor);
            }

            log.Failed(module, ModuleProblems.Services, reason, exception);
        }
    }

    /// <summary>Services that could stop the server, change every request, or take the place of one of its own.</summary>
    private static bool IsNotAllowed(ServiceDescriptor descriptor)
    {
        var type = descriptor.ServiceType;
        return type == typeof(IHostedService) || type == typeof(IStartupFilter)
            || type.GenericTypeArguments.Any(a => a.Name == "StartupValidatorOptions") // ValidateOnStart() stops the server.
            || (type.Assembly.GetName().Name!.StartsWith("Audorix.Ruentis.", StringComparison.Ordinal)
                && System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(type.Assembly) == System.Runtime.Loader.AssemblyLoadContext.Default);
    }

    /// <summary>
    /// Adds the addresses of each module. They are built here already: a mistake in one would otherwise show up with the first
    /// request to the server, and every request would fail.
    /// </summary>
    public static WebApplication MapRuentisModules(this WebApplication app)
    {
        var catalog = app.Services.GetRequiredService<ModuleCatalog>();
        var log = app.Services.GetRequiredService<ModuleLog>();
        log.WriteTo(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Audorix.Ruentis.Modules"));
        foreach (var module in catalog.Working.ToList())
        {
            var routes = new ModuleRoutes(app.Services, ((IEndpointRouteBuilder)app).CreateApplicationBuilder);
            try
            {
                var group = routes.MapGroup($"/api/v1/modules/{module.Id}");
                group.RequireAuthorization().ExcludeFromDescription()
                    .AddEndpointFilter(async (context, next) => module.State == ModuleState.Running
                        ? await next(context).ConfigureAwait(false)
                        : AuthEndpoints.Problem(StatusCodes.Status503ServiceUnavailable, ErrorCodes.ModuleUnavailable))
                    .AddEndpointFilter<RouteGroupBuilder, AntiforgeryEndpointFilter>();
                ((IEndpointConventionBuilder)group).Finally(endpoint =>
                {
                    // Nobody without a sign-in, and no names that could be there twice.
                    foreach (var item in endpoint.Metadata.Where(m => m is IAllowAnonymous or IEndpointNameMetadata).ToList())
                    {
                        endpoint.Metadata.Remove(item);
                    }
                });
                module.Module!.MapRoutes(group);
                var endpoints = routes.DataSources.SelectMany(s => s.Endpoints).ToList();
                if (endpoints.SelectMany(e => e.Metadata.GetOrderedMetadata<IAuthorizeData>()).FirstOrDefault(a => a.AuthenticationSchemes is not null) is not null)
                {
                    log.Failed(module, ModuleProblems.Routes, "One of its addresses asks for another way to sign in.", null);
                    continue;
                }

                ((IEndpointRouteBuilder)app).DataSources.Add(new DefaultEndpointDataSource(endpoints));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.Failed(module, ModuleProblems.Routes, "Adding its addresses failed.", ex);
            }
        }

        return app;
    }

    private sealed class ModuleRoutes(IServiceProvider services, Func<IApplicationBuilder> createApplicationBuilder) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider => services;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => createApplicationBuilder();
    }
}
