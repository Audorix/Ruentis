using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Diagnostics;

/// <summary>
/// A crash of the mobile app that people agreed to report (Phase 146, ADR-061). The same crash of the
/// same app build is kept once, with a count and the phone of the latest report. Who reported it is
/// never stored.
/// </summary>
public sealed class AppCrash
{
    public const int ShortMaxLength = 80;
    public const int MessageMaxLength = 500;
    public const int StackMaxLength = 8000;
    public const int FingerprintLength = 64;

    private AppCrash(Guid id, string fingerprint, long firstSeenTicks)
    {
        Id = id;
        Fingerprint = fingerprint;
        FirstSeenTicks = firstSeenTicks;
        LastSeenTicks = firstSeenTicks;
        Count = 1;
    }

    public Guid Id { get; private set; }

    /// <summary>The same for the same crash of the same build; unique.</summary>
    public string Fingerprint { get; private set; }

    public int Count { get; private set; }

    public long FirstSeenTicks { get; private set; }

    public long LastSeenTicks { get; private set; }

    /// <summary><c>android</c> or <c>ios</c>.</summary>
    public string Platform { get; private set; } = string.Empty;

    public string AppVersion { get; private set; } = string.Empty;

    /// <summary>Which build it was: the readable places in the code come from that build's source map.</summary>
    public string Build { get; private set; } = string.Empty;

    public string OsVersion { get; private set; } = string.Empty;

    public string Device { get; private set; } = string.Empty;

    /// <summary>The kind of page that was open, without the ids of the chat or person.</summary>
    public string Screen { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Message { get; private set; } = string.Empty;

    public string Stack { get; private set; } = string.Empty;

    public static AppCrash Create(Guid id, string fingerprint, AppCrashDetails details, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(details);
        return new AppCrash(Require.Id(id), fingerprint, Require.Utc(nowUtc).UtcTicks)
        {
            Platform = details.Platform,
            AppVersion = details.AppVersion,
            Build = details.Build,
            OsVersion = details.OsVersion,
            Device = details.Device,
            Screen = details.Screen,
            Name = details.Name,
            Message = details.Message,
            Stack = details.Stack,
        };
    }
}

/// <summary>What a report says, cut to the stored lengths and without control characters.</summary>
public sealed record AppCrashDetails(
    string Platform, string AppVersion, string Build, string OsVersion, string Device, string Screen, string Name, string Message, string Stack)
{
    public static AppCrashDetails Clean(
        string platform, string? appVersion, string? build, string? osVersion, string? device, string? screen, string? name, string? message, string? stack) =>
        new(platform, Line(appVersion), Line(build), Line(osVersion), Line(device), Line(screen), Line(name), Line(message, AppCrash.MessageMaxLength),
            Cut(string.Concat((stack ?? string.Empty).Where(c => c == '\n' || !char.IsControl(c))), AppCrash.StackMaxLength));

    private static string Line(string? text, int length = AppCrash.ShortMaxLength) =>
        Cut(string.Concat((text ?? string.Empty).Select(c => char.IsControl(c) ? ' ' : c)), length);

    private static string Cut(string text, int length)
    {
        text = text.Trim();
        if (text.Length <= length)
        {
            return text;
        }

        // Never half of an emoji: PostgreSQL refuses it.
        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }
}
