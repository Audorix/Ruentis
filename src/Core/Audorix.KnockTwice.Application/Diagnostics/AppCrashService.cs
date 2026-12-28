using System.Security.Cryptography;
using System.Text;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain.Diagnostics;

namespace Audorix.KnockTwice.Application.Diagnostics;

/// <summary>Reported crashes of the mobile app (implemented by Infrastructure).</summary>
public interface IAppCrashStore
{
    /// <summary>Counts the crash once more, with the phone of this report; false when it is not known yet.</summary>
    Task<bool> CountAgainAsync(string fingerprint, AppCrashDetails details, long nowTicks, CancellationToken cancellationToken);

    /// <summary>False when the same crash was stored a moment before.</summary>
    Task<bool> TryAddAsync(AppCrash crash, CancellationToken cancellationToken);

    /// <summary>Latest first.</summary>
    Task<IReadOnlyList<AppCrash>> ListAsync(int take, CancellationToken cancellationToken);

    /// <summary>Keeps the <paramref name="keep"/> latest.</summary>
    Task TrimAsync(int keep, CancellationToken cancellationToken);

    Task<int> DeleteAsync(Guid? id, CancellationToken cancellationToken);

    Task<int> DeleteBeforeAsync(long lastSeenTicks, CancellationToken cancellationToken);
}

/// <summary>
/// Crash reports of the mobile app (Phase 146, ADR-061, owner decisions of 2026-12-28). They go to the
/// person's own server, only after the person agreed. The server does not store who sent one.
/// </summary>
public sealed class AppCrashService(IAppCrashStore crashes, IRateCounter rate, AuditService audit, TimeProvider time)
{
    /// <summary>A crash is erased this long after its last report.</summary>
    public static readonly TimeSpan KeptAfterLastReport = TimeSpan.FromDays(90);

    /// <summary>Different crashes kept at most; the oldest make room.</summary>
    public const int MaxKept = 200;

    private const int MaxPerHour = 20;

    public async Task ReportAsync(Guid userId, AppCrashDetails details, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (!rate.TryAcquire($"app-crashes:{userId:N}", MaxPerHour, TimeSpan.FromHours(1)))
        {
            throw new Widgets.TooManyRequestsException();
        }

        var now = time.GetUtcNow();
        var fingerprint = Fingerprint(details);
        if (await crashes.CountAgainAsync(fingerprint, details, now.UtcTicks, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (await crashes.TryAddAsync(AppCrash.Create(Guid.CreateVersion7(now), fingerprint, details, now), cancellationToken).ConfigureAwait(false))
        {
            await crashes.TrimAsync(MaxKept, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await crashes.CountAgainAsync(fingerprint, details, now.UtcTicks, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<IReadOnlyList<AppCrash>> ListAsync(CancellationToken cancellationToken) => crashes.ListAsync(MaxKept, cancellationToken);

    public async Task DeleteAsync(Guid userId, Guid? crashId, CancellationToken cancellationToken)
    {
        var removed = await crashes.DeleteAsync(crashId, cancellationToken).ConfigureAwait(false);
        if (removed > 0)
        {
            await audit.RecordAsync(AuditActions.AppCrashesDeleted, userId, details: new Dictionary<string, object?> { ["count"] = removed }, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The place in the code names a crash. The message does not count, because it can differ each time;
    /// it is used only when there is no place.
    /// </summary>
    public static string Fingerprint(AppCrashDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var text = string.Join('\u001f', details.Platform, details.AppVersion, details.Build, details.Name, details.Stack.Length > 0 ? details.Stack : details.Message);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
