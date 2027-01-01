using Audorix.Ruentis.Domain.Notifications;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Notifications;

/// <summary>A new message to push (Phase 15), added in the same transaction as the message.</summary>
public sealed class PushQueueItem
{
    public long Id { get; set; }

    /// <summary>The message or assignment, a contact request (Phase 130), an invitation (Phase 136) or a waiting support case (Phase 141): ids are unique across them.</summary>
    public Guid EntryId { get; set; }

    public long EnqueuedAtTicks { get; set; }
}

/// <summary>The installation's VAPID key pair (Phase 15); the private key is protected with Data Protection.</summary>
public sealed class WebPushKeys
{
    public int Id { get; set; }

    public string PublicKey { get; set; } = string.Empty;

    public string ProtectedPrivateKey { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }
}

internal sealed class PushQueueItemConfiguration : IEntityTypeConfiguration<PushQueueItem>
{
    public void Configure(EntityTypeBuilder<PushQueueItem> builder)
    {
        builder.ToTable("push_queue");
        builder.HasKey(q => q.Id);
        builder.Property(q => q.Id).ValueGeneratedOnAdd();
    }
}

internal sealed class WebPushKeysConfiguration : IEntityTypeConfiguration<WebPushKeys>
{
    public void Configure(EntityTypeBuilder<WebPushKeys> builder)
    {
        builder.ToTable("web_push_keys", t => t.HasCheckConstraint("ck_web_push_keys_single", "id = 1"));
        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).ValueGeneratedNever();
        builder.Property(k => k.PublicKey).HasMaxLength(200).IsRequired();
        builder.Property(k => k.ProtectedPrivateKey).HasMaxLength(2000).IsRequired();
    }
}

internal sealed class PushSubscriptionConfiguration : IEntityTypeConfiguration<PushSubscription>
{
    public void Configure(EntityTypeBuilder<PushSubscription> builder)
    {
        builder.ToTable("push_subscriptions");
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Endpoint).HasMaxLength(PushSubscription.EndpointMaxLength).IsRequired();
        builder.Property(s => s.P256dh).HasMaxLength(PushSubscription.KeyMaxLength).IsRequired();
        builder.Property(s => s.Auth).HasMaxLength(PushSubscription.KeyMaxLength).IsRequired();
        builder.HasIndex(s => s.Endpoint).IsUnique();
        builder.HasIndex(s => s.UserId);
        builder.HasOne<RuentisUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class NativePushDeviceConfiguration : IEntityTypeConfiguration<NativePushDevice>
{
    public void Configure(EntityTypeBuilder<NativePushDevice> builder)
    {
        builder.ToTable("native_push_devices", t => t.HasCheckConstraint("ck_native_push_devices_platform", "platform IN ('android', 'ios')"));
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Platform).HasMaxLength(10).IsRequired();
        builder.Property(d => d.Token).HasMaxLength(NativePushDevice.TokenMaxLength).IsRequired();
        builder.Property(d => d.KeyHash).HasMaxLength(64);
        builder.HasIndex(d => d.Token).IsUnique();
        builder.HasIndex(d => d.UserId);
        builder.HasOne<RuentisUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PushedNoticeConfiguration : IEntityTypeConfiguration<PushedNotice>
{
    public void Configure(EntityTypeBuilder<PushedNotice> builder)
    {
        builder.ToTable("pushed_notices");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).HasMaxLength(PushedNotice.IdMaxLength).ValueGeneratedNever();
        builder.Property(n => n.ProtectedContent).IsRequired();
        builder.HasIndex(n => n.DeviceId);
        builder.HasIndex(n => n.NextAttemptTicks);
        builder.HasIndex(n => n.ExpiresAtTicks);
        builder.HasOne<NativePushDevice>().WithMany().HasForeignKey(n => n.DeviceId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PushGatewayRegistrationConfiguration : IEntityTypeConfiguration<PushGatewayRegistration>
{
    public void Configure(EntityTypeBuilder<PushGatewayRegistration> builder)
    {
        builder.ToTable("push_gateway_registration", t => t.HasCheckConstraint("ck_push_gateway_registration_single", "id = 1"));
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Address).HasMaxLength(300).IsRequired();
        builder.Property(r => r.ServerId).HasMaxLength(64).IsRequired();
        builder.Property(r => r.ProtectedKey).HasMaxLength(2000).IsRequired();
        builder.Property(r => r.Problem).HasMaxLength(50);
    }
}
