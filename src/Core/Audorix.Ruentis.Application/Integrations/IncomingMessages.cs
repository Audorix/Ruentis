using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Integrations;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Integrations;

public interface IIncomingAddressStore
{
    /// <summary>The addresses of a channel that still work, oldest first (tracked).</summary>
    Task<IReadOnlyList<IncomingAddress>> ListAsync(Guid conversationId, CancellationToken cancellationToken);

    Task<IncomingAddress?> FindBySecretAsync(string secretHash, CancellationToken cancellationToken);

    /// <summary>Notes the use, at most once a minute.</summary>
    Task TouchAsync(Guid addressId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken);

    void Add(IncomingAddress address);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Secret web addresses that let another system post in a channel (Phase 169, ADR-072). The channel's
/// managers make, replace and remove them; the secret is shown once.
/// </summary>
public sealed class IncomingMessageService(
    IIncomingAddressStore store, ConversationService conversations, MessagingService messaging, IVisitorAccounts accounts, AuditService audit,
    IRateCounter limiter, IOptions<IntegrationSettings> settings, TimeProvider time)
{
    public const string SecretPrefix = "rtin_";
    public const int MaxPerChannel = 10;

    public async Task<IReadOnlyList<IncomingAddress>> ListAsync(Guid userId, Guid channelId, CancellationToken cancellationToken)
    {
        await conversations.RequireManagerOfAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
        return await store.ListAsync(channelId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(IncomingAddress Address, string Secret)> CreateAsync(Guid userId, Guid channelId, string? name, CancellationToken cancellationToken)
    {
        var channel = await conversations.RequireManagerOfAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
        ConversationService.RequireNotArchived(channel);
        if ((await store.ListAsync(channelId, cancellationToken).ConfigureAwait(false)).Count >= MaxPerChannel)
        {
            throw new ConflictException("incoming_addresses_limit");
        }

        var now = time.GetUtcNow();
        var address = IncomingAddress.Create(Guid.CreateVersion7(now), channel.OrganizationId!.Value, channelId, Guid.CreateVersion7(now), name, userId, now);
        var secret = NewSecret(address);
        // Creating the account saves the address with it, so neither is left without the other.
        store.Add(address);
        await accounts.CreateAsync(address.SenderUserId, address.Name, "en", cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.IncomingAddressCreated, userId, channel, address, cancellationToken).ConfigureAwait(false);
        return (address, secret);
    }

    public async Task<(IncomingAddress Address, string Secret)> ReplaceAsync(Guid userId, Guid channelId, Guid addressId, CancellationToken cancellationToken)
    {
        var (channel, address) = await RequireAsync(userId, channelId, addressId, cancellationToken).ConfigureAwait(false);
        var secret = NewSecret(address);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.IncomingAddressReplaced, userId, channel, address, cancellationToken).ConfigureAwait(false);
        return (address, secret);
    }

    public async Task RemoveAsync(Guid userId, Guid channelId, Guid addressId, CancellationToken cancellationToken)
    {
        var (channel, address) = await RequireAsync(userId, channelId, addressId, cancellationToken).ConfigureAwait(false);
        address.Remove(time.GetUtcNow());
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.IncomingAddressRemoved, userId, channel, address, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Posts a text for whoever knows the secret. An unknown and a removed address answer alike.</summary>
    public async Task PostAsync(string secret, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (!secret.StartsWith(SecretPrefix, StringComparison.Ordinal) || secret.Length > 100
            || await store.FindBySecretAsync(Hash(secret), cancellationToken).ConfigureAwait(false) is not { } address)
        {
            throw new ResourceNotFoundException("incoming_address_not_found");
        }

        if (!limiter.TryAcquire($"incoming:{address.Id}", settings.Value.IncomingMessagesPerMinute, TimeSpan.FromMinutes(1)))
        {
            throw new TooManyRequestsException();
        }

        await messaging.PostAutomatedAsync(address.SenderUserId, address.ConversationId, text, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var before = (now - TimeSpan.FromMinutes(1)).UtcTicks;
        if (address.LastUsedAtTicks is null || address.LastUsedAtTicks < before)
        {
            await store.TouchAsync(address.Id, now.UtcTicks, before, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string NewSecret(IncomingAddress address)
    {
        var secret = SecretPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        address.UseSecret(Hash(secret), secret[^4..]);
        return secret;
    }

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private async Task<(Conversation Channel, IncomingAddress Address)> RequireAsync(Guid userId, Guid channelId, Guid addressId, CancellationToken cancellationToken)
    {
        var channel = await conversations.RequireManagerOfAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
        var address = (await store.ListAsync(channelId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(a => a.Id == addressId)
            ?? throw new ResourceNotFoundException("incoming_address_not_found");
        return (channel, address);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private Task RecordAsync(string action, Guid userId, Conversation channel, IncomingAddress address, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, userId, "organization", address.OrganizationId.ToString(),
            new Dictionary<string, object?> { ["name"] = address.Name, ["channel"] = channel.Title }, cancellationToken: cancellationToken);
}
