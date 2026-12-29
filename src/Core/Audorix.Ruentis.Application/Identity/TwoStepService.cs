using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Email;
using Audorix.Ruentis.Application.Sessions;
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

/// <summary>
/// Two-step sign-in with an authenticator app (Phase 155): switching it on and off and new recovery
/// codes. Switching ends the person's other sessions and tells them by email.
/// </summary>
public sealed class TwoStepService(
    ITwoStepCredentials credentials,
    IUserAccountManager accounts,
    IUserProfileStore profiles,
    SessionService sessions,
    IEmailSender email,
    AccountEmailComposer composer,
    IOptions<PublicUrlSettings> urls,
    AuditService audit)
{
    private const int MaxInputLength = 64;

    public Task<TwoStepState> GetAsync(Guid userId, CancellationToken cancellationToken) => credentials.GetAsync(userId, cancellationToken);

    public async Task<TwoStepSetup> BeginSetupAsync(Guid userId, string? password, CancellationToken cancellationToken)
    {
        await RequireOffAsync(userId, cancellationToken).ConfigureAwait(false);
        await RequirePasswordAsync(userId, password, cancellationToken).ConfigureAwait(false);
        var account = await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        return credentials.BeginSetup(userId, account!.Email);
    }

    public async Task<IReadOnlyList<string>> EnableAsync(Guid userId, Guid currentSessionId, string? ticket, string? code, CancellationToken cancellationToken)
    {
        await RequireOffAsync(userId, cancellationToken).ConfigureAwait(false);
        var codes = await credentials.EnableAsync(userId, ticket ?? string.Empty, Shorten(code), cancellationToken).ConfigureAwait(false)
            ?? throw new RequestValidationException("code", "two_step_code_invalid");
        await sessions.RevokeAllAsync(userId, currentSessionId, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.TwoStepEnabled, userId, userId, cancellationToken).ConfigureAwait(false);
        await TellAsync(userId, enabled: true, cancellationToken).ConfigureAwait(false);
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
        await RequireBothAsync(userId, password, code, cancellationToken).ConfigureAwait(false);
        await TurnOffAsync(userId, currentSessionId, userId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// For the operator of the server (<c>turn-off-two-step</c>): someone lost their phone and their
    /// recovery codes. False when it was not on.
    /// </summary>
    public async Task<bool> TurnOffByOperatorAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!(await credentials.GetAsync(userId, cancellationToken).ConfigureAwait(false)).Enabled)
        {
            return false;
        }

        await TurnOffAsync(userId, null, null, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task TurnOffAsync(Guid userId, Guid? keepSessionId, Guid? actorId, CancellationToken cancellationToken)
    {
        await credentials.DisableAsync(userId, cancellationToken).ConfigureAwait(false);
        await sessions.RevokeAllAsync(userId, keepSessionId, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.TwoStepDisabled, actorId, userId, cancellationToken).ConfigureAwait(false);
        await TellAsync(userId, enabled: false, cancellationToken).ConfigureAwait(false);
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

        await RequirePasswordAsync(userId, password, cancellationToken).ConfigureAwait(false);
        switch (await credentials.CheckCodeAsync(userId, Shorten(code), cancellationToken).ConfigureAwait(false))
        {
            case TwoStepCheck.Locked:
                throw new ConflictException("two_step_locked");
            case TwoStepCheck.Wrong:
                throw new RequestValidationException("code", "two_step_code_invalid");
        }
    }

    private async Task RequirePasswordAsync(Guid userId, string? password, CancellationToken cancellationToken)
    {
        var given = password is null || password.Length > AccountService.PasswordMaxLength ? string.Empty : password;
        switch (await credentials.CheckPasswordAsync(userId, given, cancellationToken).ConfigureAwait(false))
        {
            case TwoStepCheck.Locked:
                throw new ConflictException("two_step_locked");
            case TwoStepCheck.Wrong:
                throw new RequestValidationException("password", "password_incorrect");
        }
    }

    private static string Shorten(string? code) => code is null || code.Length > MaxInputLength ? string.Empty : code;

    private Task RecordAsync(string action, Guid? actorId, Guid userId, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, actorId, "user", userId.ToString(), cancellationToken: cancellationToken);

    private async Task TellAsync(Guid userId, bool enabled, CancellationToken cancellationToken)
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
                composer.TwoStepChanged(account.Email, profile.DisplayName, profile.UiLanguage, enabled, new Uri(urls.Value.BaseUri, "account?tab=security")),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EmailDeliveryException)
        {
            // The change itself is done and recorded; without email it still has to work.
        }
    }
}
