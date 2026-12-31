using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Audorix.Ruentis.Application.Notifications;
using Microsoft.Extensions.Logging;

namespace Audorix.Ruentis.PhonePush;

/// <summary>
/// Firebase Cloud Messaging HTTP v1 for Android, with an OAuth 2.0 access token from a service account (RS256). Uses
/// only the platform's HTTP and crypto. The access token is cached and renewed before it expires.
/// </summary>
public sealed class FcmClient(IHttpClientFactory clients, TimeProvider time, ILogger<FcmClient> logger) : IDisposable
{
    public const string HttpClientName = "fcm";

    private const string FcmScope = "https://www.googleapis.com/auth/firebase.messaging";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly SemaphoreSlim gate = new(1, 1);
    private (string Source, string Token, DateTimeOffset RenewAt)? cache;

    /// <param name="replaces">A later notification with the same text replaces this one while the phone is out of reach.</param>
    public Task<PushOutcome> SendAsync(FcmSettings options, string token, IReadOnlyDictionary<string, string> data, string? replaces, TimeSpan? lifetime,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        return PhonePushServices.TryAsync(() => SendCoreAsync(options, token, data, replaces, lifetime, cancellationToken), "Google", logger, cancellationToken);
    }

    private async Task<PushOutcome> SendCoreAsync(FcmSettings options, string token, IReadOnlyDictionary<string, string> data, string? replaces, TimeSpan? lifetime,
        CancellationToken cancellationToken)
    {
        var account = ServiceAccount.Read(options);
        var android = new Dictionary<string, string> { ["priority"] = "HIGH" };
        if (replaces is not null)
        {
            android["collapse_key"] = PhonePushServices.Collapse(replaces);
        }

        if (lifetime is { } time)
        {
            android["ttl"] = string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalSeconds}s");
        }

        var message = new { message = new { token, data, android } };

        for (var attempt = 0; ; attempt++)
        {
            var access = await FcmAccessTokenAsync(account, attempt > 0, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.Endpoint.TrimEnd('/')}/v1/projects/{Uri.EscapeDataString(account.ProjectId)}/messages:send")
            {
                Content = JsonContent.Create(message, options: Json),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return PushOutcome.Delivered;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                continue; // the access token was revoked or expired early: get a new one once
            }

            var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            // The app was uninstalled or the token replaced; a malformed token is also final.
            if (response.StatusCode == HttpStatusCode.NotFound || error.Contains("UNREGISTERED", StringComparison.Ordinal)
                || (response.StatusCode == HttpStatusCode.BadRequest && error.Contains("registration token", StringComparison.OrdinalIgnoreCase)))
            {
                return PushOutcome.Gone;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                logger.LogWarning("Firebase Cloud Messaging refused the server's credentials ({Status}). Check Notifications:Fcm.", (int)response.StatusCode);
            }

            return PushOutcome.Failed;
        }
    }

    private async Task<string> FcmAccessTokenAsync(ServiceAccount account, bool renew, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            if (!renew && cache is { } cached && cached.Source == account.ClientEmail + account.TokenUri && now < cached.RenewAt)
            {
                return cached.Token;
            }

            var assertion = account.Assertion(FcmScope, now);
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion,
            });
            using var response = await clients.CreateClient(HttpClientName).PostAsync(account.TokenUri, form, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Google refused the Firebase service account ({Status}). Check Notifications:Fcm.", (int)response.StatusCode);
                throw new HttpRequestException("The access token request failed.", null, response.StatusCode);
            }

            var body = await response.Content.ReadFromJsonAsync<AccessTokenResponse>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new JsonException("Empty access token response.");
            var lifetime = TimeSpan.FromSeconds(Math.Clamp(body.ExpiresIn ?? 3600, 60, 3600));
            cache = (account.ClientEmail + account.TokenUri, body.AccessToken ?? throw new JsonException("No access token."), now + lifetime - TimeSpan.FromMinutes(5));
            return cache.Value.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    private sealed record AccessTokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int? ExpiresIn);

    /// <summary>The parts of a Google service account key file that are used.</summary>
    private sealed record ServiceAccount(string ProjectId, string ClientEmail, string PrivateKey, string TokenUri)
    {
        public static ServiceAccount Read(FcmSettings options)
        {
            var text = !string.IsNullOrWhiteSpace(options.ServiceAccountFile) ? File.ReadAllText(options.ServiceAccountFile) : options.ServiceAccountJson
                ?? throw new InvalidOperationException("No Firebase service account is configured.");
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            string Get(string name) => root.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } s
                ? s
                : throw new InvalidOperationException($"The Firebase service account has no {name}.");
            var tokenUri = root.TryGetProperty("token_uri", out var uri) && uri.GetString() is { Length: > 0 } u ? u : "https://oauth2.googleapis.com/token";
            return new ServiceAccount(Get("project_id"), Get("client_email"), Get("private_key"), tokenUri);
        }

        /// <summary>The signed JWT exchanged for an access token (RFC 7523), valid for an hour.</summary>
        public string Assertion(string scope, DateTimeOffset now)
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(PrivateKey);
            var header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
            var claims = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new
            {
                iss = ClientEmail,
                scope,
                aud = TokenUri,
                iat = now.ToUnixTimeSeconds(),
                exp = now.AddHours(1).ToUnixTimeSeconds(),
            }));
            var signature = rsa.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return $"{header}.{claims}.{Base64Url.EncodeToString(signature)}";
        }
    }

    public void Dispose() => gate.Dispose();
}
