using System.Collections.Concurrent;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Identity;

/// <summary>What the rules need to know about a person and the session they use.</summary>
/// <param name="HasPasskey">The person has at least one passkey or security key (Phase 158).</param>
/// <param name="Organizations">The person's organizations that have a rule, whatever its date.</param>
public sealed record TwoStepSubject(
    bool HasPassword, bool Enabled, SessionSignInMethod Method, IReadOnlyList<string> Roles, IReadOnlyList<TwoStepOrganizationRule> Organizations, bool HasPasskey);

public sealed record TwoStepOrganizationRule(Guid OrganizationId, string Name, DateOnly From, bool ProviderAccepted);

/// <summary>Whether an account uses two-step sign-in, as administrators see it.</summary>
public static class TwoStepUse
{
    public const string On = "on";
    public const string Off = "off";

    /// <summary>The account has no password: it uses the second step of its sign-in service.</summary>
    public const string Provider = "provider";

    /// <summary>No codes, but at least one passkey (Phase 158).</summary>
    public const string Passkey = "passkey";

    public static string Describe(bool enabled, bool hasPassword, bool hasPasskey) =>
        enabled ? On : hasPasskey ? Passkey : hasPassword ? Off : Provider;
}

public interface ITwoStepRuleStore
{
    /// <summary>Null when the account or the session does not exist.</summary>
    Task<TwoStepSubject?> FindAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken);

    /// <summary>A <see cref="TwoStepUse"/> value per account.</summary>
    Task<IReadOnlyDictionary<Guid, string>> DescribeUseAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}

/// <summary>What the person has to do to meet the rules.</summary>
public enum TwoStepAction
{
    /// <summary>Switch on two-step sign-in.</summary>
    SetUp,

    /// <summary>It is on, they have a passkey or their sign-in service is enough, but this session was not started that way.</summary>
    SignInAgain,

    /// <summary>The account has no password yet, and their sign-in service is not enough.</summary>
    AddPassword,
}

/// <param name="OrganizationId">Null for the rule for administrators of the installation.</param>
public sealed record UnmetTwoStepRule(Guid? OrganizationId, string? OrganizationName, DateOnly From, bool ProviderAccepted, bool Due);

/// <summary>The rules this session does not meet; at least one.</summary>
public sealed record UnmetTwoStepRules(TwoStepAction Action, IReadOnlyList<UnmetTwoStepRule> Rules)
{
    /// <summary>The person can only reach their own account, and leave the organization.</summary>
    public bool AppBlocked => Rules.Any(r => r is { Due: true, OrganizationId: not null });

    public bool AdministrationBlocked => Rules.Any(r => r is { Due: true, OrganizationId: null });

    public DateOnly From => Rules.Min(r => r.From);
}

/// <summary>
/// Sessions that met every rule moments ago, so requests do not each read the rules. A session that
/// is blocked is never kept, so it opens at once when the person switched on two-step sign-in.
/// </summary>
public sealed class TwoStepRuleCache(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(15);
    private const int MaxEntries = 100_000;
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _open = new();

    public bool IsKnownOpen(Guid sessionId) => _open.TryGetValue(sessionId, out var at) && time.GetUtcNow() - at < Lifetime;

    public void RememberOpen(Guid sessionId)
    {
        if (_open.Count >= MaxEntries)
        {
            _open.Clear();
        }

        _open[sessionId] = time.GetUtcNow();
    }

    /// <summary>A rule changed.</summary>
    public void Clear() => _open.Clear();
}

/// <summary>
/// Who must use two-step sign-in (Phase 156): administrators of the installation, and members of
/// organizations that ask for it, each from a date. A session meets a rule when it was started with a
/// password and a code, with a passkey (Phase 158), or through Google, Microsoft, Apple or an organization's own sign-in where the
/// rule accepts that. From the date on, a session that does not is held back until the person set it up.
/// </summary>
public sealed class TwoStepRuleService(
    ITwoStepRuleStore store,
    IEffectivePermissionReader permissions,
    IOptionsSnapshot<AccountSettings> settings,
    TwoStepRuleCache cache,
    TimeProvider time)
{
    /// <summary>The rules this session does not meet, including those that start later; null when there are none.</summary>
    public async Task<UnmetTwoStepRules?> FindUnmetAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(userId, sessionId, cancellationToken).ConfigureAwait(false) is not { } subject)
        {
            return null;
        }

        var unmet = (await ListRulesAsync(userId, subject, cancellationToken).ConfigureAwait(false))
            .Where(r => !Meets(subject, r.ProviderAccepted)).ToList();
        return unmet.Count == 0 ? null : new UnmetTwoStepRules(NextAction(subject, unmet), unmet);
    }

    /// <summary>The rules that hold this session back now; null when it may go on.</summary>
    public async Task<UnmetTwoStepRules?> FindBlockingAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        if (cache.IsKnownOpen(sessionId))
        {
            return null;
        }

        var unmet = await FindUnmetAsync(userId, sessionId, cancellationToken).ConfigureAwait(false);
        if (unmet is null || !(unmet.AppBlocked || unmet.AdministrationBlocked))
        {
            cache.RememberOpen(sessionId);
            return null;
        }

        return unmet;
    }

    public async Task<bool> IsAppBlockedAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
        await FindBlockingAsync(userId, sessionId, cancellationToken).ConfigureAwait(false) is { AppBlocked: true };

    /// <summary>
    /// A rule holds this session back, and the person has a passkey but no codes: whoever knows only the
    /// password must not get past the rule by setting up a second step of their own.
    /// </summary>
    public async Task RequireNotHeldBackByPasskeyAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(userId, sessionId, cancellationToken).ConfigureAwait(false) is { HasPasskey: true, Enabled: false }
            && await FindBlockingAsync(userId, sessionId, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new Common.ConflictException("passkey_sign_in_first");
        }
    }

    /// <summary>Whether a rule in force would hold this session back without two-step sign-in: then it cannot be switched off.</summary>
    public Task<bool> IsNeededAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
        IsHeldBackAsync(userId, sessionId, s => s with { Enabled = false }, cancellationToken);

    /// <summary>The same for the last passkey. With codes switched on, those are enough.</summary>
    public Task<bool> IsPasskeyNeededAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
        IsHeldBackAsync(userId, sessionId, s => s with { HasPasskey = false, Method = s.Enabled ? SessionSignInMethod.TwoStep : s.Method }, cancellationToken);

    private async Task<bool> IsHeldBackAsync(Guid userId, Guid sessionId, Func<TwoStepSubject, TwoStepSubject> change, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(userId, sessionId, cancellationToken).ConfigureAwait(false) is not { } subject)
        {
            return false;
        }

        return (await ListRulesAsync(userId, subject, cancellationToken).ConfigureAwait(false))
            .Any(r => r.Due && !Meets(change(subject), r.ProviderAccepted));
    }

    /// <summary>
    /// Whoever sets a rule has to meet it first: nobody locks themself out, and it was tried once.
    /// </summary>
    public async Task RequireMeetsAsync(Guid userId, Guid sessionId, bool providerAccepted, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(userId, sessionId, cancellationToken).ConfigureAwait(false) is not { } subject
            || !Meets(subject, providerAccepted))
        {
            throw new Common.ConflictException("two_step_yourself_first");
        }
    }

    public void RulesChanged() => cache.Clear();

    private static bool Meets(TwoStepSubject subject, bool providerAccepted) => subject.Method switch
    {
        SessionSignInMethod.TwoStep => subject.Enabled,
        SessionSignInMethod.Passkey => subject.HasPasskey,
        SessionSignInMethod.Provider => providerAccepted,
        _ => false,
    };

    private static TwoStepAction NextAction(TwoStepSubject subject, IReadOnlyList<UnmetTwoStepRule> unmet) => subject switch
    {
        { Enabled: true } or { HasPasskey: true } => TwoStepAction.SignInAgain,
        { HasPassword: true } => TwoStepAction.SetUp,
        _ => unmet.All(r => r.ProviderAccepted) ? TwoStepAction.SignInAgain : TwoStepAction.AddPassword,
    };

    private async Task<List<UnmetTwoStepRule>> ListRulesAsync(Guid userId, TwoStepSubject subject, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var rules = subject.Organizations
            .Select(o => new UnmetTwoStepRule(o.OrganizationId, o.Name, o.From, o.ProviderAccepted, o.From <= today)).ToList();
        if (settings.Value.AdministratorTwoStepFrom is { } from && await AdministersAsync(userId, subject.Roles, cancellationToken).ConfigureAwait(false))
        {
            rules.Add(new UnmetTwoStepRule(null, null, from, settings.Value.AdministratorTwoStepByProvider, from <= today));
        }

        return rules;
    }

    /// <summary>Any installation permission counts, also of a module and from a custom role. Translating messages is not administration.</summary>
    private async Task<bool> AdministersAsync(Guid userId, IReadOnlyList<string> roles, CancellationToken cancellationToken)
    {
        var scoped = await permissions.GetEffectivePermissionsAsync(userId, cancellationToken).ConfigureAwait(false);
        return Permissions.All.Any(p => p != Permissions.MessagesTranslate
            && Permissions.IsEffectivelyGranted(roles, p, scoped.Allowed, scoped.Denied, scoped.Configured ?? []))
            || scoped.Allowed.Any(p => Permissions.IsOfModule(p) && !scoped.Denied.Contains(p, StringComparer.Ordinal));
    }
}
