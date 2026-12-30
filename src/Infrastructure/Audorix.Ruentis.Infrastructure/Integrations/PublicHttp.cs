using System.Net;

namespace Audorix.Ruentis.Infrastructure.Integrations;

/// <summary>
/// Connections to addresses that people of an organization, or a browser, name (Phase 163): only public ones and only
/// over HTTPS, unless this installation allows its own network. No proxy and no redirects, because the check is made
/// on the address the connection is opened to.
/// </summary>
public static class PublicHttp
{
    public static HttpMessageHandler CreateHandler(bool allowPrivateNetworks)
    {
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            ConnectCallback = (context, ct) => PublicAddresses.ConnectAsync(context.DnsEndPoint, allowPrivateNetworks, ct),
        };
        return allowPrivateNetworks ? sockets : new HttpsOnlyHandler(sockets);
    }

    private sealed class HttpsOnlyHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri?.Scheme == Uri.UriSchemeHttps
                ? base.SendAsync(request, cancellationToken)
                : throw new HttpRequestException("Only HTTPS addresses are allowed.", new AddressNotAllowedException());
    }
}
