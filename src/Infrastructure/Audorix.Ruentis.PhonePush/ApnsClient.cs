using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Application.Notifications;
using Microsoft.Extensions.Logging;

namespace Audorix.Ruentis.PhonePush;

/// <summary>
/// The Apple Push Notification service for iOS over HTTP/2, with token-based authentication (ES256). The provider token
/// is cached and renewed before Apple refuses it.
/// </summary>
public sealed class ApnsClient(IHttpClientFactory clients, TimeProvider time, ILogger<ApnsClient> logger) : IDisposable
{
    public const string HttpClientName = "apns";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim gate = new(1, 1);
    private (string Source, string Token, DateTimeOffset RenewAt)? cache;

    /// <param name="replaces">A later notification with the same text replaces this one.</param>
    public Task<PushOutcome> SendAsync(ApnsSettings options, string token, IReadOnlyDictionary<string, object> body, string? replaces, TimeSpan? lifetime,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        return PhonePushServices.TryAsync(() => SendCoreAsync(options, token, body, replaces, lifetime, cancellationToken), "Apple", logger, cancellationToken);
    }

    private async Task<PushOutcome> SendCoreAsync(ApnsSettings options, string token, IReadOnlyDictionary<string, object> body, string? replaces, TimeSpan? lifetime,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var jwt = await ApnsTokenAsync(options, attempt > 0, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.ServiceUrl}/3/device/{token}")
            {
                Content = JsonContent.Create(body, options: Json),
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("bearer", jwt);
            request.Headers.Add("apns-topic", options.BundleId);
            request.Headers.Add("apns-push-type", "alert");
            request.Headers.Add("apns-priority", "10");
            if (lifetime is { } limit)
            {
                request.Headers.Add("apns-expiration", time.GetUtcNow().Add(limit).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            }

            if (replaces is not null)
            {
                request.Headers.Add("apns-collapse-id", PhonePushServices.Collapse(replaces));
            }

            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return PushOutcome.Delivered;
            }

            var reason = await ReasonAsync(response, cancellationToken).ConfigureAwait(false);
            if (reason == "ExpiredProviderToken" && attempt == 0)
            {
                continue;
            }

            if (response.StatusCode == HttpStatusCode.Gone || reason is "BadDeviceToken" or "Unregistered" or "DeviceTokenNotForTopic")
            {
                return PushOutcome.Gone;
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                logger.LogWarning("Apple refused the server's push credentials ({Reason}). Check Notifications:Apns.", reason);
            }

            return PushOutcome.Failed;
        }
    }

    private static async Task<string?> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return document.RootElement.TryGetProperty("reason", out var reason) ? reason.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The provider token: an ES256 JWT, renewed every 50 minutes (Apple accepts 20 to 60).</summary>
    private async Task<string> ApnsTokenAsync(ApnsSettings options, bool renew, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            var source = $"{options.TeamId}|{options.KeyId}|{options.KeyFile}|{options.Key?.Length}";
            if (!renew && cache is { } cached && cached.Source == source && now < cached.RenewAt)
            {
                return cached.Token;
            }

            var pem = !string.IsNullOrWhiteSpace(options.KeyFile) ? await File.ReadAllTextAsync(options.KeyFile, cancellationToken).ConfigureAwait(false) : options.Key!;
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            var header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { alg = "ES256", kid = options.KeyId }));
            var claims = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { iss = options.TeamId, iat = now.ToUnixTimeSeconds() }));
            var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            cache = (source, $"{header}.{claims}.{Base64Url.EncodeToString(signature)}", now + TimeSpan.FromMinutes(50));
            return cache.Value.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();
}
