using System.Net;
using Audorix.Ruentis.Application.Notifications;
using Audorix.Ruentis.PhonePush;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.PushGateway;

/// <summary>
/// The push gateway (Phase 125): Google and Apple accept notifications only from whoever published the app. Audorix runs this
/// one program, so that the servers of all companies can notify phones without holding those credentials. It learns a phone's
/// token and the id of a notification, never a text or a name. ADR-079.
/// </summary>
internal static class GatewayApp
{
    private const int MaxRequestBytes = 1024 * 1024;

    public static int Main(string[] args)
    {
        if (GatewayCommands.Known(args))
        {
            var configuration = WebApplication.CreateBuilder([]).Configuration;
            var store = new GatewayStore((configuration.GetSection(GatewaySettings.SectionName).Get<GatewaySettings>() ?? new()).DatabasePath, TimeProvider.System);
            store.Prepare();
            return GatewayCommands.Run(args, store, Console.Out);
        }

        Create(args).Run();
        return 0;
    }

    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? change = null, Action<IServiceCollection>? replace = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        // One line for each request would be a record of who notifies when.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = MaxRequestBytes;
        });
        change?.Invoke(builder);

        builder.Services.AddOptions<GatewaySettings>().BindConfiguration(GatewaySettings.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<GatewaySettings>>(new Validator<GatewaySettings>(s => s.Validate()));
        builder.Services.AddOptions<NotificationSettings>().BindConfiguration(NotificationSettings.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<NotificationSettings>>(new Validator<NotificationSettings>(s => [.. s.Fcm.Validate(), .. s.Apns.Validate()]));
        builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<GatewaySettings>>((forwarded, settings) =>
        {
            forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            forwarded.KnownProxies.Clear();
            forwarded.KnownIPNetworks.Clear();
            foreach (var proxy in settings.Value.TrustedProxies)
            {
                if (IPAddress.TryParse(proxy, out var address))
                {
                    forwarded.KnownProxies.Add(address);
                }
                else
                {
                    forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy));
                }
            }
        });
        builder.Services.AddPhonePush();
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<GatewaySender>();
        builder.Services.AddSingleton<GatewayLimiter>();
        builder.Services.AddSingleton(services => new GatewayStore(services.GetRequiredService<IOptions<GatewaySettings>>().Value.DatabasePath, services.GetRequiredService<TimeProvider>()));
        builder.Services.AddHostedService<GatewayCleaning>();

        replace?.Invoke(builder.Services);

        var app = builder.Build();
        app.Services.GetRequiredService<GatewayStore>().Prepare();
        app.UseForwardedHeaders();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.MapGateway();
        return app;
    }

    private sealed class Validator<T>(Func<T, IReadOnlyList<string>> validate) : IValidateOptions<T>
        where T : class
    {
        public ValidateOptionsResult Validate(string? name, T options) =>
            validate(options) is { Count: > 0 } errors ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
    }
}

/// <summary>Forgets once a day what is no longer needed.</summary>
internal sealed class GatewayCleaning(GatewayStore store, TimeProvider time, ILogger<GatewayCleaning> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1), time);
        try
        {
            do
            {
                try
                {
                    store.Clean();
                }
                catch (Microsoft.Data.Sqlite.SqliteException ex)
                {
                    logger.LogWarning("Old rows could not be removed ({Error}). The next try is tomorrow.", ex.SqliteErrorCode);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // The gateway stops.
        }
    }
}
