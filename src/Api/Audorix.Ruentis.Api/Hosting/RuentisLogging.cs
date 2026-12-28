using Audorix.Ruentis.Api.Errors;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Settings.Configuration;
using Serilog.Templates;

namespace Audorix.Ruentis.Api.Hosting;

/// <summary>
/// Logging through Serilog, for the setup host, the API host and the operator commands alike.
/// <list type="bullet">
/// <item>Levels come from the standard <c>Logging:LogLevel</c> keys (<c>Default</c> and per category).</item>
/// <item>The console gets one JSON object per line (<c>Logging:Console:FormatterName</c> <c>json</c>,
/// production) or a single line of text (<c>simple</c>, development).</item>
/// <item>The <c>Serilog</c> section can add more: for example a rolling file with the bundled file sink.</item>
/// <item>Each request is logged once, by method and route template, never the raw path or query.</item>
/// </list>
/// </summary>
internal static class RuentisLogging
{
    /// <summary>JSON lines: the rendered message, its properties (other than the category) and the trace id that error responses carry.</summary>
    internal const string JsonTemplate =
        "{ {Timestamp: UtcDateTime(@t), Level: @l, Category: SourceContext, Message: @m, Exception: @x, " +
        "TraceId: @tr, SpanId: @sp, Properties: rest()} }\n";

    private const string FormerCategory = "Audorix.KnockTwice";

    internal const string TextTemplate =
        "{@t:HH:mm:ss} {@l:u3} {SourceContext}: {@m}\n{@x}";

    public static WebApplicationBuilder AddRuentisLogging(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Logging.ClearProviders();
        // A logger per host, not the static Log.Logger: setup restarts into a second host in-process.
        // The host disposes it on shutdown, which flushes file sinks.
        var logger = Configure(new LoggerConfiguration(), builder.Configuration).CreateLogger();
        builder.Services.AddSingleton<Serilog.ILogger>(logger);
        builder.Services.AddSerilog(logger, dispose: true);
        return builder;
    }

    internal static LoggerConfiguration Configure(LoggerConfiguration logger, IConfiguration configuration)
    {
        var levels = configuration.GetSection("Logging:LogLevel");
        logger.MinimumLevel.Is(ToSerilog(levels["Default"]) ?? LogEventLevel.Information);
        ApplyFormerCategories(logger, configuration, levels);
        foreach (var category in levels.GetChildren())
        {
            if (!string.Equals(category.Key, "Default", StringComparison.OrdinalIgnoreCase) && ToSerilog(category.Value) is { } level)
            {
                logger.MinimumLevel.Override(category.Key, level);
            }
        }

        logger.Enrich.FromLogContext();
        // ASP.NET Core's request scope carries the raw path; logs name routes by template only.
        logger.Enrich.With<DropRawRequestPath>();

        var json = !string.Equals(configuration["Logging:Console:FormatterName"], "simple", StringComparison.OrdinalIgnoreCase);
        logger.WriteTo.Console(new ExpressionTemplate(json ? JsonTemplate : TextTemplate));

        // Optional extras from the "Serilog" section, such as a file sink; only the bundled sinks load.
        var options = new ConfigurationReaderOptions(
            typeof(ConsoleLoggerConfigurationExtensions).Assembly,
            typeof(FileLoggerConfigurationExtensions).Assembly);
        return logger.ReadFrom.Configuration(configuration, options);
    }

    /// <summary>
    /// Levels set for the server's categories before 2.0, when they began with Audorix.KnockTwice, go on working until 3.0.
    /// They come first, so a level set for the new name wins.
    /// </summary>
    private static void ApplyFormerCategories(LoggerConfiguration logger, IConfiguration configuration, IConfiguration levels)
    {
        foreach (var category in levels.GetChildren().Concat(configuration.GetSection("Serilog:MinimumLevel:Override").GetChildren()))
        {
            if (category.Key.Equals(FormerCategory, StringComparison.OrdinalIgnoreCase)
                || category.Key.StartsWith(FormerCategory + ".", StringComparison.OrdinalIgnoreCase))
            {
                var level = ToSerilog(category.Value) ?? (Enum.TryParse<LogEventLevel>(category.Value, ignoreCase: true, out var named) ? named : null);
                if (level is { } value)
                {
                    logger.MinimumLevel.Override("Audorix.Ruentis" + category.Key[FormerCategory.Length..], value);
                }
            }
        }
    }

    /// <summary>Maps <c>Logging:LogLevel</c> names; <c>None</c> becomes a level above Fatal, so nothing is written.</summary>
    internal static LogEventLevel? ToSerilog(string? level) => level?.Trim().ToUpperInvariant() switch
    {
        "TRACE" => LogEventLevel.Verbose,
        "DEBUG" => LogEventLevel.Debug,
        "INFORMATION" => LogEventLevel.Information,
        "WARNING" => LogEventLevel.Warning,
        "ERROR" => LogEventLevel.Error,
        "CRITICAL" => LogEventLevel.Fatal,
        "NONE" => LogEventLevel.Fatal + 1,
        _ => null,
    };

    /// <summary>One line per request: method, route template, status and time. Health checks only at Debug.</summary>
    public static WebApplication UseRuentisRequestLogging(this WebApplication app)
    {
        if (!app.Configuration.GetValue("Logging:Requests:Enabled", true))
        {
            return app;
        }

        app.UseSerilogRequestLogging(options =>
        {
            options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
            options.MessageTemplate = "HTTP {RequestMethod} {RoutePattern} responded {StatusCode} in {Elapsed:0.0} ms";
            options.GetMessageTemplateProperties = static (context, _, elapsed, status) =>
            [
                new LogEventProperty("RequestMethod", new ScalarValue(RequestLogText.MethodOf(context))),
                new LogEventProperty("RoutePattern", new ScalarValue(RequestLogText.RouteOf(context))),
                new LogEventProperty("StatusCode", new ScalarValue(status)),
                new LogEventProperty("Elapsed", new ScalarValue(elapsed)),
            ];
            options.GetLevel = static (context, _, exception) => RequestLevel(context, exception);
        });
        return app;
    }

    /// <summary>
    /// The level of a request's log line. Health checks are polled all the time and answer 503 by
    /// design while the API is not ready (during setup, before <c>migrate</c>), so they stay at
    /// Debug unless they throw; other server errors are logged at Error.
    /// </summary>
    internal static LogEventLevel RequestLevel(HttpContext context, Exception? exception) =>
        exception is not null ? LogEventLevel.Error
        : context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ? LogEventLevel.Debug
        : context.Response.StatusCode >= StatusCodes.Status500InternalServerError ? LogEventLevel.Error
        : LogEventLevel.Information;

    /// <summary>Removes the raw request path that ASP.NET Core adds to its request scope.</summary>
    private sealed class DropRawRequestPath : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) => logEvent.RemovePropertyIfPresent("RequestPath");
    }
}
