namespace Audorix.Ruentis.Domain.Integrations;

/// <summary>
/// A secret web address of a channel (Phase 169): whoever knows it can post there, nothing else. Its
/// messages come from a stand-in account that carries the address's name, so they never look like a person's.
/// </summary>
public sealed class IncomingAddress
{
    public const int NameMaxLength = 80;

    private IncomingAddress(Guid id, Guid organizationId, Guid conversationId, Guid senderUserId, string name, Guid createdByUserId, long createdAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        ConversationId = conversationId;
        SenderUserId = senderUserId;
        Name = name;
        CreatedByUserId = createdByUserId;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid ConversationId { get; private set; }

    /// <summary>The stand-in account the messages come from. It is in no channel and nobody can sign in with it.</summary>
    public Guid SenderUserId { get; private set; }

    /// <summary>Shown as the sender. It cannot be changed, because older messages would change with it.</summary>
    public string Name { get; private set; }

    /// <summary>SHA-256 of the secret, in hexadecimal; null once the address was removed. The secret is random, so it needs no salt.</summary>
    public string? SecretHash { get; private set; }

    /// <summary>The secret's last characters, to tell addresses apart.</summary>
    public string SecretEnding { get; private set; } = string.Empty;

    public Guid CreatedByUserId { get; private set; }

    public long CreatedAtTicks { get; private set; }

    public long? LastUsedAtTicks { get; private set; }

    /// <summary>A removed address stays as a record of its stand-in account, which its messages still need.</summary>
    public long? RemovedAtTicks { get; private set; }

    public static IncomingAddress Create(
        Guid id, Guid organizationId, Guid conversationId, Guid senderUserId, string? name, Guid createdByUserId, DateTimeOffset nowUtc) =>
        new(id, organizationId, conversationId, senderUserId, IntegrationName.Check(name, NameMaxLength), createdByUserId, nowUtc.UtcTicks);

    /// <summary>The previous address stops working at once.</summary>
    public void UseSecret(string hash, string ending) => (SecretHash, SecretEnding) = (hash, ending);

    public void Remove(DateTimeOffset nowUtc) => (SecretHash, RemovedAtTicks) = (null, nowUtc.UtcTicks);
}
