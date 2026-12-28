using Audorix.KnockTwice.Application.Diagnostics;
using Audorix.KnockTwice.Domain.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Crash reports of the mobile app (Phase 146).</summary>
internal sealed class EfAppCrashStore(ChatXDbContext db) : IAppCrashStore
{
    public async Task<bool> CountAgainAsync(string fingerprint, AppCrashDetails details, long nowTicks, CancellationToken cancellationToken) =>
        await db.AppCrashes.Where(c => c.Fingerprint == fingerprint).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Count, c => c.Count + 1)
            .SetProperty(c => c.LastSeenTicks, nowTicks)
            .SetProperty(c => c.OsVersion, details.OsVersion)
            .SetProperty(c => c.Device, details.Device)
            .SetProperty(c => c.Screen, details.Screen)
            .SetProperty(c => c.Message, details.Message), cancellationToken).ConfigureAwait(false) > 0;

    public async Task<bool> TryAddAsync(AppCrash crash, CancellationToken cancellationToken)
    {
        db.AppCrashes.Add(crash);
        return await db.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AppCrash>> ListAsync(int take, CancellationToken cancellationToken) =>
        await db.AppCrashes.AsNoTracking().OrderByDescending(c => c.LastSeenTicks).ThenBy(c => c.Id).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task TrimAsync(int keep, CancellationToken cancellationToken)
    {
        var extra = await db.AppCrashes.OrderByDescending(c => c.LastSeenTicks).ThenBy(c => c.Id).Skip(keep).Select(c => c.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (extra.Count > 0)
        {
            await db.AppCrashes.Where(c => extra.Contains(c.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<int> DeleteAsync(Guid? id, CancellationToken cancellationToken) =>
        db.AppCrashes.Where(c => id == null || c.Id == id).ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteBeforeAsync(long lastSeenTicks, CancellationToken cancellationToken) =>
        db.AppCrashes.Where(c => c.LastSeenTicks < lastSeenTicks).ExecuteDeleteAsync(cancellationToken);
}

internal sealed class AppCrashConfiguration : IEntityTypeConfiguration<AppCrash>
{
    public void Configure(EntityTypeBuilder<AppCrash> builder)
    {
        builder.ToTable("app_crashes");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Fingerprint).HasMaxLength(AppCrash.FingerprintLength);
        builder.Property(c => c.Platform).HasMaxLength(16);
        builder.Property(c => c.AppVersion).HasMaxLength(AppCrash.ShortMaxLength);
        builder.Property(c => c.Build).HasMaxLength(AppCrash.ShortMaxLength);
        builder.Property(c => c.OsVersion).HasMaxLength(AppCrash.ShortMaxLength);
        builder.Property(c => c.Device).HasMaxLength(AppCrash.ShortMaxLength);
        builder.Property(c => c.Screen).HasMaxLength(AppCrash.ShortMaxLength);
        builder.Property(c => c.Name).HasMaxLength(AppCrash.ShortMaxLength);
        builder.Property(c => c.Message).HasMaxLength(AppCrash.MessageMaxLength);
        builder.Property(c => c.Stack).HasMaxLength(AppCrash.StackMaxLength);
        builder.HasIndex(c => c.Fingerprint).IsUnique();
        builder.HasIndex(c => c.LastSeenTicks);
    }
}
