using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Identity;

/// <summary>
/// Sign in with Apple (Phase 134): an Apple developer account's Services ID and a key made for it.
/// Apple has no fixed client secret; it is a short-lived token signed with the key.
/// </summary>
public sealed class AppleProviderSettings
{
    /// <summary>The Services ID, for example <c>org.example.chat.signin</c>.</summary>
    public string? ClientId { get; set; }

    public string? TeamId { get; set; }

    public string? KeyId { get; set; }

    /// <summary>The contents of the <c>.p8</c> file; line breaks may be written as <c>\n</c>.</summary>
    public string? PrivateKey { get; set; }

    private string?[] Values => [ClientId, TeamId, KeyId, PrivateKey];

    public bool IsEnabled => Values.All(v => !string.IsNullOrWhiteSpace(v));

    internal bool IsPartiallyConfigured => !IsEnabled && Values.Any(v => !string.IsNullOrWhiteSpace(v));

    internal bool HasUsableKey
    {
        get
        {
            try
            {
                using var key = OpenKey();
                return key.KeySize == 256;
            }
            catch (Exception exception) when (exception is ArgumentException or CryptographicException or FormatException)
            {
                return false;
            }
        }
    }

    internal ECDsa OpenKey()
    {
        var text = PrivateKey!.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
        var key = ECDsa.Create();
        try
        {
            if (text.StartsWith("-----", StringComparison.Ordinal))
            {
                key.ImportFromPem(text);
            }
            else
            {
                key.ImportPkcs8PrivateKey(Convert.FromBase64String(text), out _);
            }

            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }
}

internal static class AppleSignIn
{
    public const string Issuer = "https://appleid.apple.com";
    public const string RefreshTokenName = "refresh_token";
    private const string TokenProtection = "Audorix.KnockTwice.Apple.RefreshToken.v1";
    private static readonly TimeSpan SecretLifetime = TimeSpan.FromMinutes(5);

    public static void Configure(OpenIdConnectOptions options, AppleProviderSettings settings)
    {
        options.Authority = Issuer;
        options.ClientId = settings.ClientId;
        options.CallbackPath = ExternalProviders.Apple.CallbackPath;
        options.SignInScheme = IdentityConstants.ExternalScheme;
        options.ResponseType = "code";
        options.ResponseMode = "form_post"; // Apple's condition for asking for the name and address.
        options.UsePkce = false;
        options.SaveTokens = false;
        options.GetClaimsFromUserInfoEndpoint = false;
        options.MapInboundClaims = false;
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("name");
        options.Scope.Add("email");
        options.Events = new OpenIdConnectEvents
        {
            OnAuthorizationCodeReceived = context =>
            {
                var time = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                context.TokenEndpointRequest!.ClientSecret = CreateClientSecret(settings, time.GetUtcNow());
                return Task.CompletedTask;
            },
            OnTokenValidated = context =>
            {
                AddClaims(context);
                if (context.TokenEndpointResponse?.RefreshToken is { Length: > 0 } refreshToken)
                {
                    // Travels in the encrypted ten-minute external cookie, to be kept with the account.
                    context.Properties!.StoreTokens([new AuthenticationToken { Name = RefreshTokenName, Value = refreshToken }]);
                }

                return Task.CompletedTask;
            },
            OnRemoteFailure = ExternalSignInFailure.HandleAsync,
            OnAccessDenied = ExternalSignInFailure.HandleDeniedAsync,
        };
    }

    /// <summary>The client secret Apple expects: a token signed with the key of the developer account.</summary>
    internal static string CreateClientSecret(AppleProviderSettings settings, DateTimeOffset now)
    {
        var header = Encode(new Dictionary<string, object> { ["alg"] = "ES256", ["kid"] = settings.KeyId! });
        var payload = Encode(new Dictionary<string, object>
        {
            ["iss"] = settings.TeamId!,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.Add(SecretLifetime).ToUnixTimeSeconds(),
            ["aud"] = Issuer,
            ["sub"] = settings.ClientId!,
        });
        using var key = settings.OpenKey();
        var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{payload}"), HashAlgorithmName.SHA256);
        return $"{header}.{payload}.{WebEncoders.Base64UrlEncode(signature)}";
    }

    /// <summary>Keeps the token with which Apple's permission is withdrawn when the account is deleted.</summary>
    public static async Task KeepRefreshTokenAsync(
        UserManager<ChatXUser> users, ChatXUser user, ExternalLoginInfo info, IDataProtectionProvider protection)
    {
        var token = info.AuthenticationTokens?.FirstOrDefault(t => t.Name == RefreshTokenName)?.Value;
        if (info.LoginProvider == ExternalProviders.Apple.Scheme && !string.IsNullOrEmpty(token))
        {
            await users.SetAuthenticationTokenAsync(
                user, ExternalProviders.Apple.Scheme, RefreshTokenName, protection.CreateProtector(TokenProtection).Protect(token)).ConfigureAwait(false);
        }
    }

    internal static string? Unprotect(IDataProtectionProvider protection, string stored)
    {
        try
        {
            return protection.CreateProtector(TokenProtection).Unprotect(stored);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static void AddClaims(TokenValidatedContext context)
    {
        var principal = context.Principal!;
        var identity = (ClaimsIdentity)principal.Identity!;
        if (principal.FindFirstValue("sub") is { } subject)
        {
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, subject));
        }

        // Apple sends email_verified as a boolean or as text.
        if (principal.FindFirstValue("email") is { } email
            && string.Equals(principal.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase))
        {
            identity.AddClaim(new Claim(ClaimTypes.Email, email));
        }

        if (ReadName(context.ProtocolMessage?.GetParameter("user")) is { } name)
        {
            identity.AddClaim(new Claim(ClaimTypes.Name, name));
        }
    }

    /// <summary>The name comes beside the token, unsigned and only the first time: a suggestion for the display name.</summary>
    internal static string? ReadName(string? user)
    {
        if (string.IsNullOrEmpty(user) || user.Length > 2000)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(user);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string? Part(string key) => name.TryGetProperty(key, out var part) && part.ValueKind == JsonValueKind.String ? part.GetString()?.Trim() : null;
            var full = string.Join(' ', new[] { Part("firstName"), Part("lastName") }.Where(p => !string.IsNullOrEmpty(p)));
            return full.Length == 0 ? null : full;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Encode(Dictionary<string, object> values) => WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(values));
}

/// <summary>
/// Withdraws the permission at Apple when an account is deleted, as Apple asks of apps that offer
/// its sign-in. The deletion itself never waits for Apple or fails because of it.
/// </summary>
internal sealed partial class AppleAccessRevoker(
    IHttpClientFactory clients,
    UserManager<ChatXUser> users,
    IDataProtectionProvider protection,
    IOptions<ExternalAuthenticationSettings> settings,
    TimeProvider time,
    ILogger<AppleAccessRevoker> logger) : IExternalAccessRevoker
{
    public const string HttpClientName = "apple-sign-in";

    public async Task RevokeAsync(Guid userId, CancellationToken cancellationToken)
    {
        var apple = settings.Value.Apple;
        if (!apple.IsEnabled || await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false) is not { } user)
        {
            return;
        }

        var stored = await users.GetAuthenticationTokenAsync(user, ExternalProviders.Apple.Scheme, AppleSignIn.RefreshTokenName).ConfigureAwait(false);
        if (stored is null || AppleSignIn.Unprotect(protection, stored) is not { } token)
        {
            return;
        }

        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = apple.ClientId!,
                ["client_secret"] = AppleSignIn.CreateClientSecret(apple, time.GetUtcNow()),
                ["token"] = token,
                ["token_type_hint"] = "refresh_token",
            });
            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.PostAsync(new Uri($"{AppleSignIn.Issuer}/auth/revoke"), content, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LogRefused(logger, (int)response.StatusCode);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogUnreachable(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Apple refused to withdraw the sign-in permission of a deleted account (status {Status}).")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Apple could not be reached to withdraw the sign-in permission of a deleted account.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception);
}

/// <summary>A provider reported a failure, or the person cancelled there: back to where the sign-in started.</summary>
internal static class ExternalSignInFailure
{
    public static Task HandleAsync(RemoteFailureContext context)
    {
        var denied = context.Failure?.Data["error"] as string is "access_denied" or "user_cancelled_authorize";
        return RedirectAsync(context, context.Properties, denied ? "external_sign_in_cancelled" : "external_sign_in_failed");
    }

    public static Task HandleDeniedAsync(AccessDeniedContext context) =>
        RedirectAsync(context, context.Properties, "external_sign_in_cancelled");

    private static Task RedirectAsync(HandleRequestContext<RemoteAuthenticationOptions> context, AuthenticationProperties? properties, string code)
    {
        var app = properties?.Items.ContainsKey(AppSignIn.PropertyName) == true;
        context.Response.Redirect(app
            ? AppSignIn.FailureAddress(code)
            : context.HttpContext.RequestServices.GetRequiredService<IOptions<PublicUrlSettings>>().Value.Link("sign-in", ("error", code)).AbsoluteUri);
        context.HandleResponse();
        return Task.CompletedTask;
    }
}
