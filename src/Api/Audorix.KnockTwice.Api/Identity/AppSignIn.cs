using System.Security.Cryptography;
using System.Text;
using Audorix.KnockTwice.Application.Common;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace Audorix.KnockTwice.Api.Identity;

/// <summary>Who signed in through the phone's browser, and with what.</summary>
internal sealed record AppSignInTicket(Guid UserId, string Provider);

/// <summary>
/// Hands a sign-in made in the phone's browser to the mobile app (Phase 134, ADR-059). The app
/// starts the browser with the SHA-256 of a secret only it knows. After the provider answered, the
/// browser gets no session: it is sent back to the app with a code, which the app exchanges
/// together with the secret for its own session. The code is encrypted, works once and for two
/// minutes, and is worthless to anyone who intercepts it without the secret.
/// </summary>
internal sealed class AppSignIn(IDataProtectionProvider protection, IRateCounter counter, TimeProvider time)
{
    /// <summary>The app's own address scheme (mobile/app.config.ts).</summary>
    public const string ReturnAddress = "knocktwice://signed-in";

    /// <summary>Marks a sign-in that was started by the app, for failures reported by a provider.</summary>
    public const string PropertyName = "knocktwice.app";

    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(2);

    private const int Sha256Base64UrlLength = 43;
    private const int MaxVerifierLength = 128;
    private const int MaxCodeLength = 2048;

    private readonly IDataProtector _protector = protection.CreateProtector("Audorix.KnockTwice.AppSignIn.v1");

    /// <summary>A challenge is exactly one SHA-256 in base64url.</summary>
    public static bool IsChallenge(string? value) =>
        value is { Length: Sha256Base64UrlLength } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static string FailureAddress(string code) => QueryHelpers.AddQueryString(ReturnAddress, "error", code);

    public string SuccessAddress(Guid userId, string provider, string challenge) =>
        QueryHelpers.AddQueryString(ReturnAddress, "code", CreateCode(userId, provider, challenge));

    internal string CreateCode(Guid userId, string provider, string challenge)
    {
        var expires = time.GetUtcNow().Add(CodeLifetime).ToUnixTimeSeconds();
        var id = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        return _protector.Protect($"{userId:N}|{provider}|{challenge}|{expires}|{id}");
    }

    /// <summary>The ticket behind a code, or null when it is unknown, expired, already used or not the caller's.</summary>
    public AppSignInTicket? Redeem(string? code, string? verifier)
    {
        if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength || string.IsNullOrEmpty(verifier) || verifier.Length > MaxVerifierLength)
        {
            return null;
        }

        string[] parts;
        try
        {
            parts = _protector.Unprotect(code).Split('|');
        }
        catch (CryptographicException)
        {
            return null;
        }

        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.UTF8.GetBytes(verifier)));
        if (parts.Length != 5
            || !Guid.TryParseExact(parts[0], "N", out var userId)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[2]), Encoding.ASCII.GetBytes(challenge))
            || !long.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out var expires)
            || time.GetUtcNow().ToUnixTimeSeconds() >= expires
            // Shared by all instances with scale-out, so a code works once on any of them.
            || !counter.TryAcquire($"app-sign-in:{parts[4]}", 1, CodeLifetime * 2))
        {
            return null;
        }

        return new AppSignInTicket(userId, parts[1]);
    }
}
