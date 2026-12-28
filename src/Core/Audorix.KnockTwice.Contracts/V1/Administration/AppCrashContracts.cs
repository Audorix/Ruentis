namespace Audorix.KnockTwice.Contracts.V1.Administration;

/// <summary>A crash of the mobile app that the person agreed to report (Phase 146).</summary>
/// <param name="Platform"><c>android</c> or <c>ios</c>.</param>
/// <param name="Screen">The kind of page that was open, such as <c>/conversations/[id]</c>, without ids.</param>
/// <param name="Stack">Where in the app's code it happened. Longer texts are cut.</param>
public sealed record ReportAppCrashRequest(
    string? Platform, string? AppVersion, string? Build, string? OsVersion, string? Device, string? Screen, string? Name, string? Message, string? Stack);

/// <summary>The same crash of the same app build, with the phone of the latest report. Nobody is named.</summary>
public sealed record AppCrashResponse(
    Guid Id, int Count, DateTimeOffset FirstSeenAtUtc, DateTimeOffset LastSeenAtUtc, string Platform, string AppVersion, string Build, string OsVersion, string Device,
    string Screen, string Name, string Message, string Stack);
