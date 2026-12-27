using Audorix.KnockTwice.Contracts.V1.Auth;

namespace Audorix.KnockTwice.Api;

/// <summary>
/// What this server tells the mobile app about versions (Phase 135, ADR-060). One app meets servers of
/// many versions, so it asks before it offers something. Change these only by the rules in
/// <c>docs/development/app-versions.md</c>: a server works with the apps of the last 12 months.
/// </summary>
internal static class AppCompatibility
{
    /// <summary>
    /// Rises by one with each release that adds something the app depends on; never falls. The app's list
    /// in <c>mobile/src/versions.ts</c> says what each level brought. 1: Knock Twice 2.0.
    /// </summary>
    internal const int ApiLevel = 1;

    /// <summary>The oldest app this server works with.</summary>
    internal const string MinimumVersion = "1.3.0";

    /// <summary>The oldest app after the next change, to announce it early; null when none is planned.</summary>
    internal const string? NextMinimumVersion = null;

    /// <summary>When <see cref="NextMinimumVersion"/> is planned to apply.</summary>
    internal static readonly DateOnly? NextMinimumFrom;

    internal static AppCompatibilityResponse Describe() => new(ApiLevel, MinimumVersion, NextMinimumVersion, NextMinimumFrom);
}
