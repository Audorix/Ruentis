using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Email;
using Audorix.Ruentis.Application.Sessions;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Identity;

/// <param name="Id">The credential's own id, base64url.</param>
/// <param name="Synced">Kept by a password manager or cloud account, so it works on the person's other devices too.</param>
public sealed record Passkey(string Id, string Name, DateTimeOffset CreatedAtUtc, bool Synced);

/// <param name="OptionsJson">What the browser's <c>navigator.credentials</c> needs.</param>
/// <param name="Ticket">Returned to the server with the browser's answer; works once, for a few minutes.</param>
public sealed record PasskeyRequest(string OptionsJson, string Ticket);

/// <summary>Stores and checks passkeys (implemented by the API on ASP.NET Core Identity).</summary>
public interface IPasskeyCredentials
{
    /// <summary>False where browsers offer no passkeys: the public address is an IP address or has no https.</summary>
    bool Available { get; }

    Task<IReadOnlyList<Passkey>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<PasskeyRequest> BeginAddingAsync(Guid userId, string displayName, CancellationToken cancellationToken);

    /// <summary>Null when the browser's answer does not belong to the ticket or is not valid.</summary>
    Task<Passkey?> AddAsync(Guid userId, string ticket, string credentialJson, string name, CancellationToken cancellationToken);

    /// <summary>False when the person has no such passkey.</summary>
    Task<bool> RenameAsync(Guid userId, string id, string name, CancellationToken cancellationToken);

    Task RemoveAsync(Guid userId, string id, CancellationToken cancellationToken);

    Task<PasskeyRequest> BeginSignInAsync(CancellationToken cancellationToken);

    /// <summary>Whose passkey answered; null when the answer is not valid. The account may still be disabled or locked.</summary>
    Task<Guid?> CheckSignInAsync(string ticket, string credentialJson, CancellationToken cancellationToken);
}

/// <summary>
/// Passkeys and security keys (Phase 158): signing in with a fingerprint, face or hardware key
/// instead of a password and a code. For accounts with a password; whoever signs in with a service
/// uses that service. Adding and removing need the password, and a code with two-step sign-in, and
/// the person is told by email.
/// </summary>
public sealed class PasskeyService(
    IPasskeyCredentials passkeys,
    ITwoStepCredentials credentials,
    IUserAccountManager accounts,
    IUserProfileStore profiles,
    SessionService sessions,
    TwoStepRuleService rules,
    IEmailSender email,
    AccountEmailComposer composer,
    IOptions<PublicUrlSettings> urls,
    AuditService audit)
{
    public const int MaxPerPerson = 20;
    public const int NameMaxLength = 60;

    /// <summary>Far above what any authenticator answers.</summary>
    public const int MaxCredentialLength = 64 * 1024;
    private const int MaxTicketLength = 16 * 1024;

    public Task<IReadOnlyList<Passkey>> ListAsync(Guid userId, CancellationToken cancellationToken) => passkeys.ListAsync(userId, cancellationToken);

    public async Task<PasskeyRequest> BeginAddingAsync(Guid userId, Guid sessionId, string? password, string? code, CancellationToken cancellationToken)
    {
        RequireAvailable();
        await rules.RequireNotHeldBackByPasskeyAsync(userId, sessionId, cancellationToken).ConfigureAwait(false);
        await RequireRoomAsync(userId, cancellationToken).ConfigureAwait(false);
        await RequireProofAsync(userId, password, code, cancellationToken).ConfigureAwait(false);
        var profile = await profiles.FindAsync(userId, cancellationToken).ConfigureAwait(false);
        return await passkeys.BeginAddingAsync(userId, profile?.DisplayName ?? string.Empty, cancellationToken).ConfigureAwait(false);
    }

    /// <param name="fallbackName">Used when the person gave no name, for example "Chrome on Windows".</param>
    public async Task<Passkey> AddAsync(
        Guid userId, Guid sessionId, string? ticket, string? credentialJson, string? name, string fallbackName, CancellationToken cancellationToken)
    {
        await RequireRoomAsync(userId, cancellationToken).ConfigureAwait(false);
        var chosen = string.IsNullOrWhiteSpace(name) ? fallbackName : RequireName(name);
        var added = IsPlausible(ticket, credentialJson)
            ? await passkeys.AddAsync(userId, ticket!, credentialJson!, chosen, cancellationToken).ConfigureAwait(false)
            : null;
        if (added is null)
        {
            throw new ConflictException("passkey_not_added");
        }

        // The person showed both: what they know, and the new key.
        await sessions.ChangeSignInMethodAsync(sessionId, SessionSignInMethod.Passkey, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.PasskeyAdded, userId, cancellationToken).ConfigureAwait(false);
        await TellAsync(userId, added.Name, added: true, cancellationToken).ConfigureAwait(false);
        return added;
    }

    public async Task RenameAsync(Guid userId, string id, string? name, CancellationToken cancellationToken)
    {
        if (!await passkeys.RenameAsync(userId, id, RequireName(name), cancellationToken).ConfigureAwait(false))
        {
            throw new ResourceNotFoundException("passkey_not_found");
        }
    }

    public async Task RemoveAsync(Guid userId, Guid sessionId, string id, string? password, string? code, CancellationToken cancellationToken)
    {
        var all = await passkeys.ListAsync(userId, cancellationToken).ConfigureAwait(false);
        var passkey = all.FirstOrDefault(p => p.Id == id) ?? throw new ResourceNotFoundException("passkey_not_found");
        await rules.RequireNotHeldBackByPasskeyAsync(userId, sessionId, cancellationToken).ConfigureAwait(false);
        if (all.Count == 1 && await rules.IsPasskeyNeededAsync(userId, sessionId, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("passkey_needed");
        }

        await RequireProofAsync(userId, password, code, cancellationToken).ConfigureAwait(false);
        await passkeys.RemoveAsync(userId, id, cancellationToken).ConfigureAwait(false);
        if (all.Count == 1)
        {
            // What the person just showed is what this session stands for now.
            var enabled = (await credentials.GetAsync(userId, cancellationToken).ConfigureAwait(false)).Enabled;
            await sessions.ChangeSignInMethodAsync(sessionId, enabled ? SessionSignInMethod.TwoStep : SessionSignInMethod.Password, cancellationToken).ConfigureAwait(false);
        }

        await RecordAsync(AuditActions.PasskeyRemoved, userId, cancellationToken).ConfigureAwait(false);
        await TellAsync(userId, passkey.Name, added: false, cancellationToken).ConfigureAwait(false);
    }

    public Task<PasskeyRequest> BeginSignInAsync(CancellationToken cancellationToken)
    {
        RequireAvailable();
        return passkeys.BeginSignInAsync(cancellationToken);
    }

    public async Task<Guid?> CheckSignInAsync(string? ticket, string? credentialJson, CancellationToken cancellationToken) =>
        IsPlausible(ticket, credentialJson)
            ? await passkeys.CheckSignInAsync(ticket!, credentialJson!, cancellationToken).ConfigureAwait(false)
            : null;

    private static bool IsPlausible(string? ticket, string? credentialJson) =>
        ticket is { Length: > 0 and <= MaxTicketLength } && credentialJson is { Length: > 0 and <= MaxCredentialLength };

    private static string RequireName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        return trimmed.Length is > 0 and <= NameMaxLength && !trimmed.Any(char.IsControl)
            ? trimmed
            : throw new RequestValidationException("name", "passkey_name_invalid");
    }

    private void RequireAvailable()
    {
        if (!passkeys.Available)
        {
            throw new ConflictException("passkeys_unavailable");
        }
    }

    private async Task RequireRoomAsync(Guid userId, CancellationToken cancellationToken)
    {
        if ((await passkeys.ListAsync(userId, cancellationToken).ConfigureAwait(false)).Count >= MaxPerPerson)
        {
            throw new ConflictException("passkey_limit");
        }
    }

    private async Task RequireProofAsync(Guid userId, string? password, string? code, CancellationToken cancellationToken)
    {
        var state = await credentials.GetAsync(userId, cancellationToken).ConfigureAwait(false);
        if (!state.HasPassword)
        {
            throw new ConflictException("passkey_needs_password");
        }

        await credentials.RequirePasswordAsync(userId, password, cancellationToken).ConfigureAwait(false);
        if (state.Enabled)
        {
            await credentials.RequireCodeAsync(userId, code, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task RecordAsync(string action, Guid userId, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, userId, "user", userId.ToString(), cancellationToken: cancellationToken);

    private async Task TellAsync(Guid userId, string name, bool added, CancellationToken cancellationToken)
    {
        var account = await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        var profile = await profiles.FindAsync(userId, cancellationToken).ConfigureAwait(false);
        if (account is null || profile is null)
        {
            return;
        }

        try
        {
            await email.SendAsync(
                composer.PasskeyChanged(account.Email, profile.DisplayName, profile.UiLanguage, name, added, new Uri(urls.Value.BaseUri, "account?tab=security")),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EmailDeliveryException)
        {
            // The change itself is done and recorded; without email it still has to work.
        }
    }
}
