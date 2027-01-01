using System.Buffers.Text;
using System.Security.Cryptography;

namespace Audorix.Ruentis.Domain.Notifications;

/// <summary>
/// A notification for one phone that goes through the push gateway (Phase 126): Google and Apple see only its number, and the
/// phone fetches the rest here with a key of its own.
/// </summary>
public sealed class PushedNotice
{
    public const int IdMaxLength = 64;

    /// <summary>After this many attempts a notification that Google or Apple does not take is given up.</summary>
    public const int MaxAttempts = 5;

    private PushedNotice(string id, Guid deviceId, Guid? entryId, string protectedContent, long nextAttemptTicks, long expiresAtTicks)
    {
        Id = id;
        DeviceId = deviceId;
        EntryId = entryId;
        ProtectedContent = protectedContent;
        NextAttemptTicks = nextAttemptTicks;
        ExpiresAtTicks = expiresAtTicks;
    }

    /// <summary>Random, and the only thing that leaves this server.</summary>
    public string Id { get; private set; }

    public Guid DeviceId { get; private set; }

    /// <summary>The message it shows, if any: once that is deleted, the notification shows nothing either.</summary>
    public Guid? EntryId { get; private set; }

    /// <summary>What the phone shows, protected with the server's keys.</summary>
    public string ProtectedContent { get; private set; }

    /// <summary>When it is sent (again); 0 once the gateway has it.</summary>
    public long NextAttemptTicks { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>Which run of which server sends it at the moment.</summary>
    public Guid? ClaimedBy { get; private set; }

    public long ExpiresAtTicks { get; private set; }

    public static PushedNotice Create(Guid deviceId, Guid? entryId, string protectedContent, DateTimeOffset nowUtc, TimeSpan lifetime) =>
        new(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24)), deviceId, entryId, protectedContent, nowUtc.UtcTicks, (nowUtc + lifetime).UtcTicks);

    public void Sent()
    {
        NextAttemptTicks = 0;
        ClaimedBy = null;
    }

    /// <summary>Tries again later; false when it is not worth it any more.</summary>
    public bool Retry(DateTimeOffset nowUtc)
    {
        ClaimedBy = null;
        Attempts++;
        NextAttemptTicks = nowUtc.AddSeconds(15 * Math.Pow(4, Attempts - 1)).UtcTicks;
        return Attempts < MaxAttempts && NextAttemptTicks < ExpiresAtTicks;
    }

    /// <summary>The gateway did not get it: this does not count as an attempt.</summary>
    public void Postpone(DateTimeOffset untilUtc)
    {
        ClaimedBy = null;
        NextAttemptTicks = untilUtc.UtcTicks;
    }
}
