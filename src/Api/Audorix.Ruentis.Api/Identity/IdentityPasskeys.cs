using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Identity;

/// <summary>
/// Passkeys on ASP.NET Core Identity (Phase 158, ADR-063), which checks what the browser answers. What the
/// server has to remember between the question and the answer travels in an encrypted ticket that
/// works once, for five minutes, and only for what it was issued for.
/// </summary>
internal sealed class IdentityPasskeys(
    UserManager<RuentisUser> users,
    IPasskeyHandler<RuentisUser> handler,
    IHttpContextAccessor http,
    IOptions<PublicUrlSettings> urls,
    IDataProtectionProvider protection,
    IRateCounter counter,
    TimeProvider time) : IPasskeyCredentials
{
    private const string Adding = "add";
    private const string SigningIn = "sign-in";
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(5);

    private readonly IDataProtector _tickets = protection.CreateProtector("Audorix.Ruentis.Passkey.Ticket.v1");

    public bool Available => urls.Value.PasskeyDomain is not null;

    private HttpContext Context => http.HttpContext ?? throw new InvalidOperationException("Passkeys are checked within a request.");

    /// <summary>A passkey belongs to the public address; what the server's own host name is does not matter.</summary>
    public static void Configure(IdentityPasskeyOptions options, PublicUrlSettings urls)
    {
        options.ServerDomain = urls.PasskeyDomain;
        options.AuthenticatorTimeout = TicketLifetime;
        // The finger, face or PIN makes it a second step; without that, a stolen key would be enough.
        options.UserVerificationRequirement = "required";
        // Kept on the key together with the account, so nobody has to type an email address first.
        options.ResidentKeyRequirement = "required";
        var origin = new Uri(urls.BaseUri.GetLeftPart(UriPartial.Authority));
        options.ValidateOrigin = context => ValueTask.FromResult(
            !context.CrossOrigin && Uri.TryCreate(context.Origin, UriKind.Absolute, out var given)
            && Uri.Compare(given, origin, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0);
    }

    public async Task<IReadOnlyList<Passkey>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        (await users.GetPasskeysAsync(await RequireAsync(userId).ConfigureAwait(false)).ConfigureAwait(false))
        .OrderBy(p => p.CreatedAt).Select(Describe).ToList();

    public async Task<PasskeyRequest> BeginAddingAsync(Guid userId, string displayName, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId).ConfigureAwait(false);
        var entity = new PasskeyUserEntity { Id = user.Id.ToString(), Name = user.Email!, DisplayName = displayName };
        var options = await handler.MakeCreationOptionsAsync(entity, Context).ConfigureAwait(false);
        return new PasskeyRequest(options.CreationOptionsJson, CreateTicket(Adding, userId, options.AttestationState));
    }

    public async Task<Passkey?> AddAsync(Guid userId, string ticket, string credentialJson, string name, CancellationToken cancellationToken)
    {
        if (!TryUseTicket(Adding, userId, ticket, out var state))
        {
            return null;
        }

        var result = await handler.PerformAttestationAsync(
            new PasskeyAttestationContext { HttpContext = Context, CredentialJson = credentialJson, AttestationState = state }).ConfigureAwait(false);
        if (!result.Succeeded || result.UserEntity.Id != userId.ToString())
        {
            return null;
        }

        result.Passkey.Name = name;
        var saved = await users.AddOrUpdatePasskeyAsync(await RequireAsync(userId).ConfigureAwait(false), result.Passkey).ConfigureAwait(false);
        return saved.Succeeded ? Describe(result.Passkey) : null;
    }

    public async Task<bool> RenameAsync(Guid userId, string id, string name, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId).ConfigureAwait(false);
        if (ReadId(id) is not { } credentialId || await users.GetPasskeyAsync(user, credentialId).ConfigureAwait(false) is not { } passkey)
        {
            return false;
        }

        passkey.Name = name;
        Ensure(await users.AddOrUpdatePasskeyAsync(user, passkey).ConfigureAwait(false));
        return true;
    }

    public async Task RemoveAsync(Guid userId, string id, CancellationToken cancellationToken)
    {
        if (ReadId(id) is { } credentialId)
        {
            Ensure(await users.RemovePasskeyAsync(await RequireAsync(userId).ConfigureAwait(false), credentialId).ConfigureAwait(false));
        }
    }

    public async Task<PasskeyRequest> BeginSignInAsync(CancellationToken cancellationToken)
    {
        // For nobody in particular: the answer must not depend on whether an account exists.
        var options = await handler.MakeRequestOptionsAsync(null, Context).ConfigureAwait(false);
        return new PasskeyRequest(options.RequestOptionsJson, CreateTicket(SigningIn, Guid.Empty, options.AssertionState));
    }

    public async Task<Guid?> CheckSignInAsync(string ticket, string credentialJson, CancellationToken cancellationToken)
    {
        if (!TryUseTicket(SigningIn, Guid.Empty, ticket, out var state))
        {
            return null;
        }

        var result = await handler.PerformAssertionAsync(
            new PasskeyAssertionContext { HttpContext = Context, CredentialJson = credentialJson, AssertionState = state }).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return null;
        }

        // Keeps the key's counter: a copied hardware key falls behind and is refused.
        var saved = await users.AddOrUpdatePasskeyAsync(result.User, result.Passkey).ConfigureAwait(false);
        return saved.Succeeded ? result.User.Id : null;
    }

    private string CreateTicket(string purpose, Guid userId, string? state)
    {
        var until = (time.GetUtcNow() + TicketLifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var id = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
        return _tickets.Protect($"{purpose}|{userId:N}|{until}|{id}|{Convert.ToBase64String(Encoding.UTF8.GetBytes(state ?? string.Empty))}");
    }

    private bool TryUseTicket(string purpose, Guid userId, string ticket, out string state)
    {
        state = string.Empty;
        string[] parts;
        try
        {
            parts = _tickets.Unprotect(ticket).Split('|');
        }
        catch (CryptographicException)
        {
            return false;
        }

        if (parts.Length != 5 || parts[0] != purpose || parts[1] != userId.ToString("N")
            || long.Parse(parts[2], CultureInfo.InvariantCulture) <= time.GetUtcNow().ToUnixTimeSeconds()
            // Shared by all instances with scale-out.
            || !counter.TryAcquire($"passkey:{parts[3]}", 1, TicketLifetime * 2))
        {
            return false;
        }

        state = Encoding.UTF8.GetString(Convert.FromBase64String(parts[4]));
        return true;
    }

    private static byte[]? ReadId(string id) => Base64Url.IsValid(id) ? Base64Url.DecodeFromChars(id) : null;

    private static Passkey Describe(UserPasskeyInfo passkey) =>
        new(Base64Url.EncodeToString(passkey.CredentialId), passkey.Name ?? string.Empty, passkey.CreatedAt, passkey.IsBackedUp);

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new ConflictException("conflict");
        }
    }

    private async Task<RuentisUser> RequireAsync(Guid userId) =>
        await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false) ?? throw new InvalidOperationException("The user does not exist.");
}
