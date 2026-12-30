using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Email;
using Audorix.Ruentis.Application.Sessions;
using Audorix.Ruentis.Domain.Sessions;
using Audorix.Ruentis.Application.Users;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Identity;

/// <param name="HasPassword">Accounts that only sign in with a provider use the second step of that provider.</param>
public sealed record TwoStepState(bool HasPassword, bool Enabled, int RecoveryCodesLeft);

/// <param name="Key">For typing into the authenticator app; also part of <paramref name="Address"/>.</param>
/// <param name="Address">The <c>otpauth://</c> address the QR code holds.</param>
/// <param name="Ticket">Returned to the server with the first code. Nothing is stored before that.</param>
public sealed record TwoStepSetup(string Key, string Address, string Ticket);

public enum TwoStepCheck
{
    Accepted,
    AcceptedRecoveryCode,
    Wrong,

    /// <summary>Too many wrong attempts: the account is locked for a while.</summary>
    Locked,
}

/// <summary>Stores and checks the second step (implemented by Infrastructure on ASP.NET Core Identity).</summary>
public interface ITwoStepCredentials
{
    Task<TwoStepState> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Checks the password; wrong ones count towards locking the account.</summary>
    Task<TwoStepCheck> CheckPasswordAsync(Guid userId, string password, CancellationToken cancellationToken);

    /// <summary>
    /// Checks a code from the authenticator app or a recovery code. Each works once; wrong ones count
    /// towards locking the account.
    /// </summary>
    Task<TwoStepCheck> CheckCodeAsync(Guid userId, string code, CancellationToken cancellationToken);

    TwoStepSetup BeginSetup(Guid userId, string email);

    /// <summary>Switches it on when the code belongs to the ticket's key. Returns the recovery codes; null for a wrong code.</summary>
    Task<IReadOnlyList<string>?> EnableAsync(Guid userId, string ticket, string code, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> ReplaceRecoveryCodesAsync(Guid userId, CancellationToken cancellationToken);

    Task DisableAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>The password or a code before a change to how someone signs in.</summary>
internal static class TwoStepProof
{
    private const int MaxInputLength = 64;

    public static async Task RequirePasswordAsync(
        this ITwoStepCredentials credentials, Guid userId, string? password, CancellationToken cancellationToken, string field = "password")
    {
        var given = password is null || password.Length > AccountService.PasswordMaxLength ? string.Empty : password;
        switch (await credentials.CheckPasswordAsync(userId, given, cancellationToken).ConfigureAwait(false))
        {
            case TwoStepCheck.Locked:
                throw new ConflictException("two_step_locked");
            case TwoStepCheck.Wrong:
                throw new RequestValidationException(field, "password_incorrect");
        }
    }

    public static async Task RequireCodeAsync(this ITwoStepCredentials credentials, Guid userId, string? code, CancellationToken cancellationToken)
    {
        switch (await credentials.CheckCodeAsync(userId, Shorten(code), cancellationToken).ConfigureAwait(false))
        {
            case TwoStepCheck.Locked:
                throw new ConflictException("two_step_locked");
            case TwoStepCheck.Wrong:
                throw new RequestValidationException("code", "two_step_code_invalid");
        }
    }

    public static string Shorten(string? code) => code is null || code.Length > MaxInputLength ? string.Empty : code;
}

/// <summary>
/// Two-step sign-in with an authenticator app (Phase 155): switching it on and off and new recovery
/// codes. Switching ends the person's other sessions and tells them by email.
/// </summary>
public sealed class TwoStepService(
    ITwoStepCredentials credentials,
    IPasskeyCredentials passkeys,
    IUserAccountManager accounts,
    IUserProfileStore profiles,
    SessionService sessions,
    DeviceService devices,
    TwoStepRuleService rules,
    IEmailSender email,
    AccountEmailComposer composer,
    IOptions<PublicUrlSettings> urls,
    AuditService audit)
{
    public Task<TwoStepState> GetAsync(Guid userId, CancellationToken cancellationToken) => credentials.GetAsync(userId, cancellationToken);

    public async Task<TwoStepSetup> BeginSetupAsync(Guid userId, Guid currentSessionId, string? password, CancellationToken cancellationToken)
    {
        await RequireOffAsync(userId, cancellationToken).ConfigureAwait(false);
        await rules.RequireNotHeldBackByPasskeyAsync(userId, currentSessionId, cancellationToken).ConfigureAwait(false);
        await credentials.RequirePasswordAsync(userId, password, cancellationToken).ConfigureAwait(false);
        var account = await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        return credentials.BeginSetup(userId, account!.Email);
    }

    public async Task<IReadOnlyList<string>> EnableAsync(Guid userId, Guid currentSessionId, string? ticket, string? code, CancellationToken cancellationToken)
    {
        await RequireOffAsync(userId, cancellationToken).ConfigureAwait(false);
        var codes = await credentials.EnableAsync(userId, ticket ?? string.Empty, TwoStepProof.Shorten(code), cancellationToken).ConfigureAwait(false)
            ?? throw new RequestValidationException("code", "two_step_code_invalid");
        await sessions.ChangeSignInMethodAsync(currentSessionId, SessionSignInMethod.TwoStep, cancellationToken, keepPasskey: true).ConfigureAwait(false);
        await sessions.RevokeAllAsync(userId, currentSessionId, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.TwoStepEnabled, userId, userId, cancellationToken).ConfigureAwait(false);
        await TellAsync(userId, TwoStepChange.On, cancellationToken).ConfigureAwait(false);
        return codes;
    }

    public async Task<IReadOnlyList<string>> ReplaceRecoveryCodesAsync(Guid userId, string? password, string? code, CancellationToken cancellationToken)
    {
        await RequireBothAsync(userId, password, code, cancellationToken).ConfigureAwait(false);
        var codes = await credentials.ReplaceRecoveryCodesAsync(userId, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.TwoStepRecoveryCodesReplaced, userId, userId, cancellationToken).ConfigureAwait(false);
        return codes;
    }

    public async Task DisableAsync(Guid userId, Guid currentSessionId, string? password, string? code, CancellationToken cancellationToken)
    {
        if (await rules.IsNeededAsync(userId, currentSessionId, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("two_step_needed");
        }

        await RequireBothAsync(userId, password, code, cancellationToken).ConfigureAwait(false);
        await TurnOffAsync(userId, currentSessionId, userId, AuditActions.TwoStepDisabled, cancellationToken).ConfigureAwait(false);
        await sessions.ChangeSignInMethodAsync(currentSessionId, SessionSignInMethod.Password, cancellationToken, keepPasskey: true).ConfigureAwait(false);
    }

    /// <summary>
    /// For the operator of the server (<c>turn-off-two-step</c>): someone lost their phone and their
    /// recovery codes. Removes their passkeys too. False when there was neither.
    /// </summary>
    public async Task<bool> TurnOffByOperatorAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!await HasSecondStepAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await RemovePasskeysAsync(userId, cancellationToken).ConfigureAwait(false);
        await TurnOffAsync(userId, null, null, AuditActions.TwoStepDisabled, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// For an administrator helping someone who lost their phone (Phase 156) or passkeys (Phase 158): both
    /// are removed. A rule still applies: the person sets it up again after signing in with their password.
    /// </summary>
    public async Task ResetByAdministratorAsync(Guid actorId, Guid userId, CancellationToken cancellationToken)
    {
        if (!await HasSecondStepAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("two_step_not_on");
        }

        await RemovePasskeysAsync(userId, cancellationToken).ConfigureAwait(false);
        await TurnOffAsync(userId, null, actorId, AuditActions.UserTwoStepReset, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> HasSecondStepAsync(Guid userId, CancellationToken cancellationToken) =>
        (await credentials.GetAsync(userId, cancellationToken).ConfigureAwait(false)).Enabled
        || (await passkeys.ListAsync(userId, cancellationToken).ConfigureAwait(false)).Count > 0;

    private async Task RemovePasskeysAsync(Guid userId, CancellationToken cancellationToken)
    {
        foreach (var passkey in await passkeys.ListAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            await passkeys.RemoveAsync(userId, passkey.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task TurnOffAsync(Guid userId, Guid? keepSessionId, Guid? actorId, string action, CancellationToken cancellationToken)
    {
        await credentials.DisableAsync(userId, cancellationToken).ConfigureAwait(false);
        await sessions.RevokeAllAsync(userId, keepSessionId, cancellationToken).ConfigureAwait(false);
        // Also this one: when it is switched on again, the first sign-in asks for a code.
        await devices.ForgetAllAsync(userId, null, cancellationToken).ConfigureAwait(false);
        await RecordAsync(action, actorId, userId, cancellationToken).ConfigureAwait(false);
        await TellAsync(userId, action == AuditActions.UserTwoStepReset ? TwoStepChange.ResetByAdministrator : TwoStepChange.Off, cancellationToken).ConfigureAwait(false);
    }

    private async Task RequireOffAsync(Guid userId, CancellationToken cancellationToken)
    {
        var state = await credentials.GetAsync(userId, cancellationToken).ConfigureAwait(false);
        if (!state.HasPassword)
        {
            throw new ConflictException("two_step_needs_password");
        }

        if (state.Enabled)
        {
            throw new ConflictException("two_step_already_on");
        }
    }

    private async Task RequireBothAsync(Guid userId, string? password, string? code, CancellationToken cancellationToken)
    {
        if (!(await credentials.GetAsync(userId, cancellationToken).ConfigureAwait(false)).Enabled)
        {
            throw new ConflictException("two_step_not_on");
        }

        await credentials.RequirePasswordAsync(userId, password, cancellationToken).ConfigureAwait(false);
        await credentials.RequireCodeAsync(userId, code, cancellationToken).ConfigureAwait(false);
    }

    private Task RecordAsync(string action, Guid? actorId, Guid userId, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, actorId, "user", userId.ToString(), cancellationToken: cancellationToken);

    private async Task TellAsync(Guid userId, TwoStepChange change, CancellationToken cancellationToken)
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
                composer.TwoStepChanged(account.Email, profile.DisplayName, profile.UiLanguage, change, new Uri(urls.Value.BaseUri, "account?tab=security")),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EmailDeliveryException)
        {
            // The change itself is done and recorded; without email it still has to work.
        }
    }
}
