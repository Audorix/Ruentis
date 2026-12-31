using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Integrations;

namespace Audorix.Ruentis.Application.Integrations;

/// <param name="Name">Null when the person who asks may not see the channel.</param>
public sealed record AccountChannel(Guid Id, string? Name, bool Archived);

/// <summary>
/// Channels where service accounts may post (Phase 177, ADR-078). Administrators choose among the
/// channels they manage; whoever manages a channel sees the accounts there and can stop them.
/// </summary>
public sealed partial class IntegrationService
{
    public const int MaxChannelsPerAccount = 50;

    /// <summary>The channels of each account.</summary>
    public async Task<ILookup<Guid, AccountChannel>> ListAccountChannelsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var links = await store.ListAccountChannelsAsync(organizationId, null, cancellationToken).ConfigureAwait(false);
        var channels = new Dictionary<Guid, AccountChannel>();
        foreach (var id in links.Select(l => l.ConversationId).Distinct())
        {
            var channel = await conversations.FindVisibleChannelAsync(userId, id, cancellationToken).ConfigureAwait(false);
            channels[id] = new AccountChannel(id, channel?.Title, channel?.ArchivedAtUtc is not null);
        }

        return links.ToLookup(l => l.AccountId, l => channels[l.ConversationId]);
    }

    /// <summary>The channels the person can choose.</summary>
    public async Task<IReadOnlyList<ChannelView>> ListChoosableChannelsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await conversations.ListManagedChannelsAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Replaces the account's channels. Those it already had need no right to the channel, whether they stay or go.</summary>
    public async Task<ServiceAccount> SetAccountChannelsAsync(
        Guid userId, Guid organizationId, Guid accountId, IReadOnlyCollection<Guid> channelIds, CancellationToken cancellationToken)
    {
        var account = await RequireAccountAsync(userId, organizationId, accountId, cancellationToken).ConfigureAwait(false);
        await SaveChannelsAsync(userId, account, channelIds, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.ServiceAccountChannelsChanged, userId, organizationId, account.Name, cancellationToken, channels: channelIds.Distinct().Count())
            .ConfigureAwait(false);
        return account;
    }

    // ---- Managers of a channel ---

    public async Task<IReadOnlyList<ServiceAccount>> ListChannelAccountsAsync(Guid userId, Guid channelId, CancellationToken cancellationToken)
    {
        var channel = await conversations.RequireManagerOfAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
        var organizationId = channel.OrganizationId!.Value;
        var ids = (await store.ListAccountChannelsAsync(organizationId, channelId, cancellationToken).ConfigureAwait(false)).Select(l => l.AccountId).ToHashSet();
        return ids.Count == 0 ? [] : (await store.ListAccountsAsync(organizationId, cancellationToken).ConfigureAwait(false)).Where(a => ids.Contains(a.Id)).ToList();
    }

    /// <summary>The account can no longer post there; its other channels stay.</summary>
    public async Task RemoveFromChannelAsync(Guid userId, Guid channelId, Guid accountId, CancellationToken cancellationToken)
    {
        var account = (await ListChannelAccountsAsync(userId, channelId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(a => a.Id == accountId)
            ?? throw new ResourceNotFoundException("service_account_not_found");
        foreach (var link in (await store.ListAccountChannelsAsync(account.OrganizationId, channelId, cancellationToken).ConfigureAwait(false)).Where(l => l.AccountId == accountId))
        {
            store.Remove(link);
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
        var channel = await conversations.RequireManagerOfAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.ServiceAccountChannelsChanged, userId, account.OrganizationId, account.Name, cancellationToken, stoppedIn: channel.Title).ConfigureAwait(false);
    }

    // ---- The service account itself ---

    public Task<IReadOnlyList<Conversation>> ListPostableChannelsAsync(ServiceAccount account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        return store.ListPostableChannelsAsync(account.Id, cancellationToken);
    }

    /// <summary>
    /// Posts a text. The same <paramref name="clientMessageId"/> again returns the first message. A channel
    /// that was not chosen, is gone or does not exist answers alike.
    /// </summary>
    public async Task<(ConversationEvent Message, bool Created)> PostAsync(
        ServiceAccount account, Guid channelId, string? text, string? clientMessageId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (account.SenderUserId is not { } sender || !await store.MayPostAsync(account.Id, channelId, cancellationToken).ConfigureAwait(false))
        {
            throw new ResourceNotFoundException("channel_not_found");
        }

        if (!limiter.TryAcquire($"service-account:{account.Id}", settings.Value.IncomingMessagesPerMinute, TimeSpan.FromMinutes(1)))
        {
            throw new TooManyRequestsException();
        }

        return await messaging.PostAutomatedAsync(sender, channelId, text ?? string.Empty, cancellationToken, clientMessageId).ConfigureAwait(false);
    }

    private async Task SaveChannelsAsync(Guid userId, ServiceAccount account, IReadOnlyCollection<Guid> channelIds, CancellationToken cancellationToken)
    {
        var wanted = channelIds.ToHashSet();
        if (wanted.Count > MaxChannelsPerAccount)
        {
            throw new RequestValidationException("channelIds", "too_many_channels");
        }

        var current = (await store.ListAccountChannelsAsync(account.OrganizationId, null, cancellationToken).ConfigureAwait(false)).Where(l => l.AccountId == account.Id).ToList();
        foreach (var link in current.Where(l => !wanted.Contains(l.ConversationId)))
        {
            store.Remove(link);
        }

        var now = time.GetUtcNow();
        foreach (var id in wanted.Except(current.Select(l => l.ConversationId)).ToList())
        {
            var channel = await conversations.RequireManagerOfAsync(userId, id, cancellationToken).ConfigureAwait(false);
            if (channel.OrganizationId != account.OrganizationId)
            {
                throw new ResourceNotFoundException("channel_not_found");
            }

            ConversationService.RequireNotArchived(channel);
            store.Add(new ServiceAccountChannel(account.Id, id, userId, now.UtcTicks));
        }

        if (wanted.Count > 0 && account.SenderUserId is null)
        {
            var sender = Guid.CreateVersion7(now);
            account.PostAs(sender);
            // Creating the account of the sender saves everything else with it.
            await accounts.CreateAsync(sender, account.Name, "en", cancellationToken).ConfigureAwait(false);
            return;
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }
}
