using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Integrations;

namespace Audorix.Ruentis.Application.Integrations;

/// <summary>Where an AI assistant may work, as an administrator chose it.</summary>
/// <param name="Knowledge">It reads the organization's approved knowledge.</param>
public sealed record AiLimits(bool Groups, bool Support, bool Knowledge, IReadOnlyCollection<Guid> WorkspaceIds, IReadOnlyCollection<Guid> ChannelIds);

/// <param name="Name">Null when the person who asks may not see the workspace or channel.</param>
public sealed record BotPlaceView(Guid Id, string? Name);

public sealed record BotPlaces(IReadOnlyList<BotPlaceView> Workspaces, IReadOnlyList<BotPlaceView> Channels);

/// <summary>
/// AI assistants (Phase 96, ADR-087): bots that carry the label "AI" and work only in the workspaces,
/// channels and support that administrators chose for them.
/// </summary>
public sealed partial class BotService
{
    public const int MaxPlaces = 50;
    private const int MaxCasesPerRequest = 100;
    private const int MaxNoteKeyLength = 200;

    /// <summary>What an administrator can choose: the organization's workspaces, and the channels they manage.</summary>
    public async Task<(IReadOnlyList<BotPlaceView> Workspaces, IReadOnlyList<ChannelView> Channels)> ListChoosablePlacesAsync(
        Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var workspaces = await organizationStore.ListWorkspacesAsync(organizationId, cancellationToken).ConfigureAwait(false);
        return (workspaces.OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase).Select(w => new BotPlaceView(w.Id, w.Name)).ToList(),
            await conversations.ListManagedChannelsAsync(userId, organizationId, cancellationToken).ConfigureAwait(false));
    }

    // ---- The assistant itself, in support ---

    /// <summary>Support cases, highest number first.</summary>
    public async Task<(IReadOnlyList<Conversation> Cases, long? Before)> ListCasesAsync(Bot bot, SupportStatus? status, long? before, int take, CancellationToken cancellationToken)
    {
        await RequireSupportAsync(bot, cancellationToken).ConfigureAwait(false);
        if (take is < 1 or > MaxCasesPerRequest)
        {
            throw new RequestValidationException("limit", "limit_out_of_range");
        }

        var page = await cases.ListCasesAsync(bot.OrganizationId, status, before ?? long.MaxValue, take + 1, cancellationToken).ConfigureAwait(false);
        var items = page.Take(take).ToList();
        return (items, page.Count > take ? items[^1].CaseNumber : null);
    }

    /// <summary>A case's messages, without the internal notes.</summary>
    public async Task<(Conversation Case, HistoryPage Page)> ListCaseMessagesAsync(Bot bot, Guid caseId, long? before, int? take, CancellationToken cancellationToken)
    {
        var found = await RequireCaseAsync(bot, caseId, cancellationToken).ConfigureAwait(false);
        return (found, await conversations.ListCaseMessagesAsync(found, before, take, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// An internal note for the team. There is no way for an AI assistant to write to the customer: a person does that.
    /// The same <paramref name="clientNoteId"/> again returns the first note.
    /// </summary>
    public async Task<SupportNote> AddCaseNoteAsync(Bot bot, Guid caseId, string? text, string? clientNoteId, CancellationToken cancellationToken)
    {
        var found = await RequireCaseAsync(bot, caseId, cancellationToken).ConfigureAwait(false);
        if (clientNoteId?.Length > MaxNoteKeyLength)
        {
            throw new RequestValidationException("clientNoteId", "value_invalid");
        }

        if (!limiter.TryAcquire($"bot:{bot.Id}", settings.Value.BotMessagesPerMinute, TimeSpan.FromMinutes(1)))
        {
            throw new TooManyRequestsException();
        }

        var id = string.IsNullOrWhiteSpace(clientNoteId) ? Guid.CreateVersion7(time.GetUtcNow())
            : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{bot.Id:N}:{caseId:N}:{clientNoteId}")).AsSpan(0, 16));
        return await conversations.AddAssistantNoteAsync(bot.UserId, found.Id, id, text, cancellationToken).ConfigureAwait(false);
    }

    // ---- The assistant itself, with approved knowledge (Phase 98) ---

    /// <summary>What it may base answers on at this moment, without the texts.</summary>
    public async Task<IReadOnlyList<KnowledgeItem>> ListKnowledgeAsync(Bot bot, CancellationToken cancellationToken)
    {
        await RequireKnowledgeAsync(bot, cancellationToken).ConfigureAwait(false);
        return await knowledge.ListApprovedAsync(bot.OrganizationId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<KnowledgeSource> GetKnowledgeAsync(Bot bot, Guid sourceId, CancellationToken cancellationToken)
    {
        await RequireKnowledgeAsync(bot, cancellationToken).ConfigureAwait(false);
        return await knowledge.FindApprovedAsync(bot.OrganizationId, sourceId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("knowledge_not_found");
    }

    private async Task RequireKnowledgeAsync(Bot bot, CancellationToken cancellationToken)
    {
        RequireActive(bot);
        if (!await store.MayReadKnowledgeAsync(bot.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenException("bot_without_knowledge");
        }
    }

    private async Task<Conversation> RequireCaseAsync(Bot bot, Guid caseId, CancellationToken cancellationToken)
    {
        await RequireSupportAsync(bot, cancellationToken).ConfigureAwait(false);
        return await cases.FindCaseAsync(bot.OrganizationId, caseId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("conversation_not_found");
    }

    private async Task RequireSupportAsync(Bot bot, CancellationToken cancellationToken)
    {
        RequireActive(bot);
        if (!await store.MayHelpSupportAsync(bot.Id, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenException("bot_without_support");
        }
    }

    // ---- Helpers ---

    /// <summary>Saved by the caller. Places it already had need no right to them, whether they stay or go.</summary>
    private async Task LimitAsync(Guid userId, Bot bot, AiLimits? ai, CancellationToken cancellationToken)
    {
        if (ai is null)
        {
            // Its messages stay, and so does their label.
            if (bot.IsAi)
            {
                throw new ConflictException("bot_stays_ai");
            }

            return;
        }

        var (workspaces, channels) = (ai.WorkspaceIds.ToHashSet(), ai.ChannelIds.ToHashSet());
        if (workspaces.Count + channels.Count > MaxPlaces)
        {
            throw new RequestValidationException("channelIds", "bot_places_limit");
        }

        bot.UseAi(ai.Groups, ai.Support, ai.Knowledge);
        var current = (await store.ListPlacesAsync(bot.OrganizationId, cancellationToken).ConfigureAwait(false)).Where(p => p.BotId == bot.Id).ToList();
        foreach (var place in current.Where(p => p.WorkspaceId is { } w ? !workspaces.Contains(w) : !channels.Contains(p.ChannelId!.Value)))
        {
            store.Remove(place);
        }

        var now = time.GetUtcNow();
        var added = workspaces.Except(current.Select(p => p.WorkspaceId).OfType<Guid>()).ToList();
        if (added.Count > 0)
        {
            var known = (await organizationStore.ListWorkspacesAsync(bot.OrganizationId, cancellationToken).ConfigureAwait(false)).Select(w => w.Id).ToHashSet();
            foreach (var id in added)
            {
                store.Add(known.Contains(id) ? BotPlace.Workspace(bot.Id, id, userId, now) : throw new ResourceNotFoundException("workspace_not_found"));
            }
        }

        foreach (var id in channels.Except(current.Select(p => p.ChannelId).OfType<Guid>()).ToList())
        {
            var channel = await conversations.RequireManagerOfAsync(userId, id, cancellationToken).ConfigureAwait(false);
            if (channel.OrganizationId != bot.OrganizationId)
            {
                throw new ResourceNotFoundException("channel_not_found");
            }

            ConversationService.RequireNotArchived(channel);
            store.Add(BotPlace.Channel(bot.Id, id, userId, now));
        }
    }

    private async Task<IReadOnlyList<BotView>> ViewAsync(Guid userId, Guid organizationId, IReadOnlyList<Bot> bots, CancellationToken cancellationToken)
    {
        var rooms = await store.CountRoomsAsync(bots.Select(b => b.UserId).ToList(), cancellationToken).ConfigureAwait(false);
        var places = bots.Any(b => b.IsAi) ? await store.ListPlacesAsync(organizationId, cancellationToken).ConfigureAwait(false) : [];
        var workspaces = places.Any(p => p.WorkspaceId is not null)
            ? (await organizationStore.ListWorkspacesAsync(organizationId, cancellationToken).ConfigureAwait(false)).ToDictionary(w => w.Id, w => w.Name)
            : [];
        var channels = new Dictionary<Guid, string?>();
        foreach (var id in places.Select(p => p.ChannelId).OfType<Guid>().Distinct())
        {
            channels[id] = (await conversations.FindVisibleChannelAsync(userId, id, cancellationToken).ConfigureAwait(false))?.Title;
        }

        return bots.Select(b => new BotView(b, rooms.GetValueOrDefault(b.UserId), !b.IsAi ? null : new BotPlaces(
            places.Where(p => p.BotId == b.Id).Select(p => p.WorkspaceId).OfType<Guid>().Select(id => new BotPlaceView(id, workspaces.GetValueOrDefault(id))).ToList(),
            places.Where(p => p.BotId == b.Id).Select(p => p.ChannelId).OfType<Guid>().Select(id => new BotPlaceView(id, channels[id])).ToList()))).ToList();
    }
}
