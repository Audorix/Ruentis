using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Integrations;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Bots and what they may read (Phase 170).</summary>
internal sealed class EfBotStore(RuentisDbContext db) : IBotStore
{
    public async Task<IReadOnlyList<Bot>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.Bots.Where(b => b.OrganizationId == organizationId && b.State != BotState.Withdrawn && b.WidgetId == null)
            .OrderBy(b => b.CreatedAtTicks).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<Bot?> FindByKeyAsync(string keyHash, CancellationToken cancellationToken) =>
        db.Bots.AsNoTracking().FirstOrDefaultAsync(b => b.KeyHash == keyHash, cancellationToken);

    public Task<Bot?> FindByUserAsync(Guid botUserId, CancellationToken cancellationToken) =>
        db.Bots.AsNoTracking().FirstOrDefaultAsync(b => b.UserId == botUserId, cancellationToken);

    public Task<Bot?> FindAssistantAsync(Guid widgetId, string name, bool ai, CancellationToken cancellationToken) =>
        db.Bots.AsNoTracking().FirstOrDefaultAsync(b => b.WidgetId == widgetId && b.Name == name && b.IsAi == ai, cancellationToken);

    public Task<bool> MayUseAsync(Guid botUserId, Guid conversationId, CancellationToken cancellationToken) =>
        Usable(botUserId).AnyAsync(u => u.Conversation.Id == conversationId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, int>> CountRoomsAsync(IReadOnlyCollection<Guid> botUserIds, CancellationToken cancellationToken) =>
        await Rooms().Where(p => botUserIds.Contains(p.UserId)).GroupBy(p => p.UserId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Guid>> ListRoomsAsync(Guid botUserId, CancellationToken cancellationToken) =>
        await Rooms().Where(p => p.UserId == botUserId).Select(p => p.ConversationId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<BotConversation>> ListConversationsAsync(Guid botUserId, CancellationToken cancellationToken)
    {
        var rows = await Usable(botUserId)
            .Select(u => new
            {
                u.Conversation.Id,
                u.Conversation.Type,
                u.Conversation.Title,
                u.Participant.LastReadSequence,
                Person = u.Conversation.Type != ConversationType.Direct ? null
                    : (from p in db.ConversationParticipants
                       where p.ConversationId == u.Conversation.Id && p.UserId != botUserId
                       join profile in db.UserProfiles on p.UserId equals profile.UserId
                       select profile.DisplayName).FirstOrDefault(),
            }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.OrderBy(r => r.Id).Select(r => new BotConversation(r.Id, r.Type, r.Title, r.Person, r.LastReadSequence)).ToList();
    }

    public async Task<IReadOnlyList<BotMessage>> ListMessagesAsync(Guid botUserId, int take, CancellationToken cancellationToken)
    {
        // Positions, not times, decide what is new: they have no gaps and never arrive late.
        var waiting = await Usable(botUserId)
            .Where(u => u.Conversation.LastSequence > u.Participant.LastReadSequence && db.ConversationEvents.Any(e =>
                e.ConversationId == u.Conversation.Id && e.Sequence > u.Participant.LastReadSequence && e.Sequence >= u.Participant.VisibleFromSequence
                && e.Kind == ConversationEventKind.Message && e.DeletedAtUtc == null && !db.Bots.Any(b => b.UserId == e.ActorUserId)))
            .Select(u => u.Conversation.Id).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (waiting.Count == 0)
        {
            return [];
        }

        // A share for each, so that a busy channel does not hold up the others.
        var share = Math.Max(1, take / waiting.Count);
        var found = new List<(ConversationEvent Entry, ConversationType Type, string? Title)>();
        foreach (var conversationId in waiting)
        {
            // Asks again whether the bot may read here: it is the same question as at the send.
            var rows = await (
                from u in Usable(botUserId)
                where u.Conversation.Id == conversationId
                join e in db.ConversationEvents.AsNoTracking() on u.Conversation.Id equals e.ConversationId
                where e.Sequence > u.Participant.LastReadSequence && e.Sequence >= u.Participant.VisibleFromSequence
                    && e.Kind == ConversationEventKind.Message && e.DeletedAtUtc == null && !db.Bots.Any(b => b.UserId == e.ActorUserId)
                orderby e.Sequence
                select new { Entry = e, u.Conversation.Type, u.Conversation.Title }).Take(share).ToListAsync(cancellationToken).ConfigureAwait(false);
            found.AddRange(rows.Select(r => (r.Entry, r.Type, (string?)r.Title)));
        }

        var ids = found.Select(f => f.Entry.Id).ToList();
        var authors = found.Select(f => f.Entry.ActorUserId).Distinct().ToList();
        var profiles = await db.UserProfiles.AsNoTracking().Where(p => authors.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, cancellationToken).ConfigureAwait(false);
        var mentions = await db.MessageMentions.AsNoTracking().Where(m => ids.Contains(m.EntryId) && m.UserId == botUserId)
            .Select(m => m.EntryId).ToHashSetAsync(cancellationToken).ConfigureAwait(false);
        var files = (await db.Attachments.AsNoTracking().Where(a => a.MessageEntryId != null && ids.Contains(a.MessageEntryId.Value))
            .Select(a => new { a.Id, MessageId = a.MessageEntryId!.Value, a.FileName, a.ContentType, a.Size }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .OrderBy(a => a.Id).ToLookup(a => a.MessageId, a => new BotFile(a.FileName, a.ContentType, a.Size));
        return found.Select(f => new BotMessage(f.Entry, f.Type, f.Title, profiles.GetValueOrDefault(f.Entry.ActorUserId)?.DisplayName,
            profiles.GetValueOrDefault(f.Entry.ActorUserId)?.IsDeleted ?? true, mentions.Contains(f.Entry.Id), files[f.Entry.Id].ToList())).ToList();
    }

    public Task TouchAsync(Guid botId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken) =>
        db.Bots.Where(b => b.Id == botId && (b.LastUsedAtTicks == null || b.LastUsedAtTicks < ifBeforeTicks))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.LastUsedAtTicks, nowTicks), cancellationToken);

    public void Add(Bot bot) => db.Bots.Add(bot);

    public async Task<IReadOnlyList<BotPlace>> ListPlacesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await (from p in db.BotPlaces
               join b in db.Bots on p.BotId equals b.Id
               where b.OrganizationId == organizationId
               orderby p.AddedAtTicks, p.Id
               select p).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<bool> MayWorkInAsync(Guid botId, Guid conversationId, CancellationToken cancellationToken) =>
        Allowed().AnyAsync(a => a.BotId == botId && a.ConversationId == conversationId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListRoomsOutsideAsync(Guid botId, CancellationToken cancellationToken) =>
        await (from r in Rooms()
               join b in db.Bots on r.UserId equals b.UserId
               where b.Id == botId && !Allowed().Any(a => a.BotId == b.Id && a.ConversationId == r.ConversationId)
               select r.ConversationId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<bool> MayHelpSupportAsync(Guid botId, CancellationToken cancellationToken) =>
        db.Bots.AnyAsync(b => b.Id == botId && b.IsAi && b.Support && b.State == BotState.Active, cancellationToken);

    public Task<bool> MayReadKnowledgeAsync(Guid botId, CancellationToken cancellationToken) =>
        db.Bots.AnyAsync(b => b.Id == botId && b.IsAi && b.Knowledge && b.State == BotState.Active, cancellationToken);

    public void Add(BotPlace place) => db.BotPlaces.Add(place);

    public void Remove(BotPlace place) => db.BotPlaces.Remove(place);

    public async Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    /// <summary>
    /// The one rule for what a bot may read and write: it is active, takes part, and the conversation
    /// is a group, a channel or an allowed direct chat of its own organization. An assistant (Phase 176)
    /// has only the website conversations it answers now, so it stops the moment a person takes over.
    /// An AI assistant (Phase 96) has only the places chosen for it, so taking one away works at once.
    /// </summary>
    private IQueryable<UsableConversation> Usable(Guid botUserId) =>
        from b in db.Bots.AsNoTracking()
        where b.UserId == botUserId && b.State == BotState.Active
        join p in db.ConversationParticipants.AsNoTracking() on b.UserId equals p.UserId
        where p.IsBot && p.Status == ParticipantStatus.Active
        join c in db.Conversations.AsNoTracking() on p.ConversationId equals c.Id
        where c.OrganizationId == b.OrganizationId
            && (((c.Type == ConversationType.Group || c.Type == ConversationType.Channel) && Allowed().Any(a => a.BotId == b.Id && a.ConversationId == c.Id)) || (c.Type == ConversationType.Direct && b.DirectChats)
                || (c.Type == ConversationType.Website && (c.AssistantUserId == b.UserId || c.SupervisedAssistantId == b.UserId)))
        select new UsableConversation { Participant = p, Conversation = c };

    /// <summary>Groups and channels where a bot may be: an AI assistant only where administrators chose, others everywhere in their organization.</summary>
    private IQueryable<AllowedRoom> Allowed() =>
        from b in db.Bots.AsNoTracking()
        join c in db.Conversations.AsNoTracking() on b.OrganizationId equals c.OrganizationId
        where (c.Type == ConversationType.Group && (!b.IsAi || b.Groups))
            || (c.Type == ConversationType.Channel && (!b.IsAi || db.BotPlaces.Any(p => p.BotId == b.Id && (p.ChannelId == c.Id || p.WorkspaceId == c.WorkspaceId))))
        select new AllowedRoom { BotId = b.Id, ConversationId = c.Id };

    private IQueryable<ConversationParticipant> Rooms() =>
        from p in db.ConversationParticipants.AsNoTracking()
        where p.IsBot && p.Status == ParticipantStatus.Active
        join c in db.Conversations.AsNoTracking() on p.ConversationId equals c.Id
        where c.Type != ConversationType.Direct
        select p;

    private sealed class AllowedRoom
    {
        public required Guid BotId { get; init; }

        public required Guid ConversationId { get; init; }
    }

    private sealed class UsableConversation
    {
        public required ConversationParticipant Participant { get; init; }

        public required Conversation Conversation { get; init; }
    }
}

internal sealed class BotConfiguration : IEntityTypeConfiguration<Bot>
{
    public void Configure(EntityTypeBuilder<Bot> builder)
    {
        builder.ToTable("bots");
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.Property(b => b.Name).HasMaxLength(Bot.NameMaxLength);
        builder.Property(b => b.Description).HasMaxLength(Bot.DescriptionMaxLength);
        builder.Property(b => b.KeyHash).HasMaxLength(64);
        builder.Property(b => b.KeyEnding).HasMaxLength(8);
        builder.HasIndex(b => b.KeyHash).IsUnique();
        builder.HasIndex(b => b.UserId).IsUnique();
        builder.HasIndex(b => new { b.WidgetId, b.Name, b.IsAi }).IsUnique();
        builder.HasIndex(b => b.OrganizationId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(b => b.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class BotPlaceConfiguration : IEntityTypeConfiguration<BotPlace>
{
    public void Configure(EntityTypeBuilder<BotPlace> builder)
    {
        builder.ToTable("bot_places");
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasIndex(p => new { p.BotId, p.WorkspaceId }).IsUnique();
        builder.HasIndex(p => new { p.BotId, p.ChannelId }).IsUnique();
        builder.HasOne<Bot>().WithMany().HasForeignKey(p => p.BotId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Workspace>().WithMany().HasForeignKey(p => p.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(p => p.ChannelId).OnDelete(DeleteBehavior.Cascade);
    }
}
