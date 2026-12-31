using System.Globalization;
using System.Security.Cryptography;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Identity;

/// <summary>
/// Keeps the second step with the account's Identity tokens, so deleting an account removes it too.
/// The key and the recovery codes are encrypted. Every change goes through the account's concurrency
/// stamp: of two requests with the same code, only one succeeds.
/// </summary>
internal sealed class IdentityTwoStepCredentials(
    UserManager<RuentisUser> users,
    RuentisDbContext db,
    IDataProtectionProvider protection,
    TimeProvider time) : ITwoStepCredentials
{
    private const string Store = "Ruentis.TwoStep";
    private const string KeyName = "key";
    private const string StepName = "last_step";
    private const string CodesName = "recovery_codes";
    private const int RecoveryCodeCount = 10;

    // Without characters that look alike.
    private const string RecoveryAlphabet = "23456789BCDFGHJKMNPQRTVWXY";
    private static readonly TimeSpan SetupLifetime = TimeSpan.FromMinutes(15);

    private readonly IDataProtector _stored = protection.CreateProtector("Audorix.Ruentis.TwoStep.Stored.v1");
    private readonly IDataProtector _setup = protection.CreateProtector("Audorix.Ruentis.TwoStep.Setup.v1");

    public async Task<TwoStepState> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId).ConfigureAwait(false);
        var left = user.TwoFactorEnabled ? (await ReadCodesAsync(user).ConfigureAwait(false)).Count : 0;
        return new TwoStepState(user.PasswordHash is not null, user.TwoFactorEnabled, left);
    }

    public async Task<TwoStepCheck> CheckPasswordAsync(Guid userId, string password, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId).ConfigureAwait(false);
        if (await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return TwoStepCheck.Locked;
        }

        return password.Length > 0 && await users.CheckPasswordAsync(user, password).ConfigureAwait(false)
            ? TwoStepCheck.Accepted
            : await FailAsync(user).ConfigureAwait(false);
    }

    public async Task<TwoStepCheck> CheckCodeAsync(Guid userId, string code, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId).ConfigureAwait(false);
        if (await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return TwoStepCheck.Locked;
        }

        var given = Normalize(code);
        var isAppCode = given.Length == 6 && given.All(char.IsAsciiDigit);
        var accepted = user.TwoFactorEnabled && given.Length > 0
            && (isAppCode ? await UseAppCodeAsync(user, given).ConfigureAwait(false) : await UseRecoveryCodeAsync(user, given).ConfigureAwait(false));
        if (!accepted)
        {
            return await FailAsync(user).ConfigureAwait(false);
        }

        // A request that lost with the same code may have counted its failure meanwhile. The code was accepted all the same.
        Saved(await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false));
        return isAppCode ? TwoStepCheck.Accepted : TwoStepCheck.AcceptedRecoveryCode;
    }

    public TwoStepSetup BeginSetup(Guid userId, string email)
    {
        var bytes = RandomNumberGenerator.GetBytes(TotpCodes.KeyBytes);
        var key = TotpCodes.ToBase32(bytes);
        var address = $"otpauth://totp/Ruentis:{Uri.EscapeDataString(email)}?secret={key}&issuer=Ruentis";
        var until = (time.GetUtcNow() + SetupLifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new TwoStepSetup(key, address, _setup.Protect($"{userId:N}|{until}|{Convert.ToBase64String(bytes)}"));
    }

    public async Task<IReadOnlyList<string>?> EnableAsync(Guid userId, string ticket, string code, CancellationToken cancellationToken)
    {
        var key = ReadTicket(userId, ticket) ?? throw new ConflictException("two_step_setup_expired");
        if (TotpCodes.FindStep(key, Normalize(code), time.GetUtcNow()) is not { } step)
        {
            return null;
        }

        var user = await RequireAsync(userId).ConfigureAwait(false);
        var codes = CreateCodes();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        Ensure(await users.SetAuthenticationTokenAsync(user, Store, KeyName, _stored.Protect(Convert.ToBase64String(key))).ConfigureAwait(false));
        Ensure(await users.SetAuthenticationTokenAsync(user, Store, StepName, step.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false));
        Ensure(await WriteCodesAsync(user, codes).ConfigureAwait(false));
        Ensure(await users.SetTwoFactorEnabledAsync(user, true).ConfigureAwait(false));
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return codes.Select(Display).ToList();
    }

    public async Task<IReadOnlyList<string>> ReplaceRecoveryCodesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId).ConfigureAwait(false);
        var codes = CreateCodes();
        Ensure(await WriteCodesAsync(user, codes).ConfigureAwait(false));
        return codes.Select(Display).ToList();
    }

    public async Task DisableAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(userId).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        Ensure(await users.SetTwoFactorEnabledAsync(user, false).ConfigureAwait(false));
        foreach (var name in new[] { KeyName, StepName, CodesName })
        {
            Ensure(await users.RemoveAuthenticationTokenAsync(user, Store, name).ConfigureAwait(false));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> UseAppCodeAsync(RuentisUser user, string code)
    {
        if (await ReadAsync(user, KeyName).ConfigureAwait(false) is not { } key
            || TotpCodes.FindStep(Convert.FromBase64String(key), code, time.GetUtcNow()) is not { } step)
        {
            return false;
        }

        // A code seen over someone's shoulder does not work again, nor does an older one.
        var last = await users.GetAuthenticationTokenAsync(user, Store, StepName).ConfigureAwait(false);
        return (last is null || step > long.Parse(last, CultureInfo.InvariantCulture))
            && Saved(await users.SetAuthenticationTokenAsync(user, Store, StepName, step.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false));
    }

    private async Task<bool> UseRecoveryCodeAsync(RuentisUser user, string code)
    {
        var codes = await ReadCodesAsync(user).ConfigureAwait(false);
        return codes.Remove(code) && Saved(await WriteCodesAsync(user, codes).ConfigureAwait(false));
    }

    private async Task<TwoStepCheck> FailAsync(RuentisUser user)
    {
        // Read again: a request that lost against another one holds outdated values.
        var current = await RequireAsync(user.Id).ConfigureAwait(false);
        Saved(await users.AccessFailedAsync(current).ConfigureAwait(false));
        return await users.IsLockedOutAsync(current).ConfigureAwait(false) ? TwoStepCheck.Locked : TwoStepCheck.Wrong;
    }

    /// <summary>False when another request changed the account first; its values must not be saved later by accident.</summary>
    private bool Saved(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            db.ChangeTracker.Clear();
        }

        return result.Succeeded;
    }

    private void Ensure(IdentityResult result)
    {
        if (!Saved(result))
        {
            throw new ConflictException("conflict");
        }
    }

    private async Task<List<string>> ReadCodesAsync(RuentisUser user) =>
        (await ReadAsync(user, CodesName).ConfigureAwait(false))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList() ?? [];

    private Task<IdentityResult> WriteCodesAsync(RuentisUser user, IEnumerable<string> codes) =>
        users.SetAuthenticationTokenAsync(user, Store, CodesName, _stored.Protect(string.Join(' ', codes)));

    private async Task<string?> ReadAsync(RuentisUser user, string name)
    {
        try
        {
            return await users.GetAuthenticationTokenAsync(user, Store, name).ConfigureAwait(false) is { } value ? _stored.Unprotect(value) : null;
        }
        catch (CryptographicException)
        {
            // The installation's keys were lost: no code can match. The operator can turn it off.
            return null;
        }
    }

    private byte[]? ReadTicket(Guid userId, string ticket)
    {
        try
        {
            var parts = _setup.Unprotect(ticket).Split('|');
            return parts[0] == userId.ToString("N") && long.Parse(parts[1], CultureInfo.InvariantCulture) > time.GetUtcNow().ToUnixTimeSeconds()
                ? Convert.FromBase64String(parts[2])
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static List<string> CreateCodes() =>
        Enumerable.Range(0, RecoveryCodeCount).Select(_ => RandomNumberGenerator.GetString(RecoveryAlphabet, 10)).ToList();

    private static string Display(string code) => $"{code[..5]}-{code[5..]}";

    private static string Normalize(string code) => string.Concat(code.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    private async Task<RuentisUser> RequireAsync(Guid userId) =>
        await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The user does not exist.");
}
