using System.Globalization;
using Audorix.Ruentis.Application.Identity;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Hosting;

/// <summary>
/// Tells browsers to open the installation only with HTTPS (Phase 162, <c>Strict-Transport-Security</c>). The rule
/// belongs to the domain, so the API's answers are enough: the web app asks the API as soon as it is opened. It is
/// decided from the public address, not from the request, so it also works when the proxy is not trusted; browsers
/// ignore the header without HTTPS and with a certificate they do not accept.
/// </summary>
internal static class HttpsOnly
{
    public static HttpsOnlyRule For(string? publicBaseUrl, int days)
    {
        if (!Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
            || url.HostNameType != UriHostNameType.Dns || url.IsLoopback || url.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return new HttpsOnlyRule(HttpsOnlyState.NotPossible, null, null);
        }

        // The rule holds for every port of the domain. On another port, something else may well use plain HTTP there.
        if (!url.IsDefaultPort)
        {
            return new HttpsOnlyRule(HttpsOnlyState.OtherPort, null, null);
        }

        // No includeSubDomains and no preload: other names of the domain are not this installation's business.
        return days < 0
            ? new HttpsOnlyRule(HttpsOnlyState.Off, null, null)
            : new HttpsOnlyRule(days == 0 ? HttpsOnlyState.Off : HttpsOnlyState.On, url.IdnHost, string.Create(CultureInfo.InvariantCulture, $"max-age={days * 86400L}"));
    }

    public static WebApplication UseRuentisHttpsOnly(this WebApplication app)
    {
        // Only with the first request: operator commands use this application too, without a public address.
        var lazy = new Lazy<HttpsOnlyRule>(() => For(
            app.Services.GetRequiredService<IOptions<PublicUrlSettings>>().Value.PublicBaseUrl,
            app.Services.GetRequiredService<IOptions<NetworkSettings>>().Value.HttpsOnlyDays));
        app.Use((context, next) =>
        {
            var rule = lazy.Value;
            // Not for another name of the same server, which may have no HTTPS.
            if (rule.Header is not null && context.Request.Host.Host.Equals(rule.Host, StringComparison.OrdinalIgnoreCase))
            {
                // Late, because error handling clears the headers.
                context.Response.OnStarting(static state =>
                {
                    var (response, header) = ((HttpResponse, string))state;
                    response.Headers.StrictTransportSecurity = header;
                    return Task.CompletedTask;
                }, (context.Response, rule.Header));
            }

            return next(context);
        });
        return app;
    }
}

internal enum HttpsOnlyState
{
    On,
    Off,

    /// <summary>The public address has a port of its own.</summary>
    OtherPort,

    /// <summary>No HTTPS, or an address that browsers do not remember such rules for.</summary>
    NotPossible,
}

internal sealed record HttpsOnlyRule(HttpsOnlyState State, string? Host, string? Header);
