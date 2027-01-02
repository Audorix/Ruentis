using System.Text;
using Audorix.Ruentis.Domain.Installations;
using Audorix.Ruentis.Domain.Sessions;
using Audorix.Ruentis.Domain.Users;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>
/// The shared logical model, including ASP.NET Core Identity tables and Data Protection keys.
/// Provider-specific concerns (migrations, column types) live in
/// <c>Audorix.Ruentis.Persistence.Sqlite</c> and <c>Audorix.Ruentis.Persistence.PostgreSql</c>.
/// All tables, columns, keys and indexes use lower-case snake_case names on both providers.
/// </summary>
public sealed class RuentisDbContext(DbContextOptions<RuentisDbContext> options)
    : IdentityDbContext<RuentisUser, RuentisRole, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Installation> Installations => Set<Installation>();

    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();

    public DbSet<Domain.Users.ProfileLink> ProfileLinks => Set<Domain.Users.ProfileLink>();

    public DbSet<UserSession> UserSessions => Set<UserSession>();

    public DbSet<UserDevice> UserDevices => Set<UserDevice>();

    public DbSet<Domain.Organizations.Organization> Organizations => Set<Domain.Organizations.Organization>();

    public DbSet<Domain.Organizations.VerifiedOrganizationDomain> OrganizationDomains => Set<Domain.Organizations.VerifiedOrganizationDomain>();

    public DbSet<Domain.Organizations.OrganizationMember> OrganizationMembers => Set<Domain.Organizations.OrganizationMember>();

    public DbSet<Domain.Organizations.OrganizationInvitation> OrganizationInvitations => Set<Domain.Organizations.OrganizationInvitation>();

    public DbSet<Domain.Organizations.Workspace> Workspaces => Set<Domain.Organizations.Workspace>();

    public DbSet<Domain.Organizations.WorkspaceMember> WorkspaceMembers => Set<Domain.Organizations.WorkspaceMember>();

    public DbSet<Domain.Organizations.Team> Teams => Set<Domain.Organizations.Team>();

    public DbSet<Domain.Organizations.TeamMember> TeamMembers => Set<Domain.Organizations.TeamMember>();

    public DbSet<Domain.Organizations.ChannelTeam> ChannelTeams => Set<Domain.Organizations.ChannelTeam>();

    public DbSet<Domain.Organizations.OrganizationGuest> OrganizationGuests => Set<Domain.Organizations.OrganizationGuest>();

    public DbSet<Domain.Organizations.GuestInvitation> GuestInvitations => Set<Domain.Organizations.GuestInvitation>();

    public DbSet<Domain.Contacts.Contact> Contacts => Set<Domain.Contacts.Contact>();

    public DbSet<Domain.Contacts.ContactRequest> ContactRequests => Set<Domain.Contacts.ContactRequest>();

    public DbSet<Domain.Contacts.UserBlock> UserBlocks => Set<Domain.Contacts.UserBlock>();

    public DbSet<Domain.Conversations.Conversation> Conversations => Set<Domain.Conversations.Conversation>();

    public DbSet<SupportRoutingOutboxItem> SupportRoutingOutbox => Set<SupportRoutingOutboxItem>();

    public DbSet<AttachmentStorageMigrationJob> AttachmentStorageMigrationJobs => Set<AttachmentStorageMigrationJob>();

    public DbSet<AttachmentStorageMigrationFile> AttachmentStorageMigrationFiles => Set<AttachmentStorageMigrationFile>();



    public DbSet<Domain.Conversations.ConversationParticipant> ConversationParticipants => Set<Domain.Conversations.ConversationParticipant>();

    public DbSet<Domain.Conversations.ConversationEvent> ConversationEvents => Set<Domain.Conversations.ConversationEvent>();

    /// <summary>Phase 92: what is said in voice notes.</summary>
    public DbSet<Domain.Attachments.AttachmentTranscript> AttachmentTranscripts => Set<Domain.Attachments.AttachmentTranscript>();
    public DbSet<Domain.Attachments.RecordingNotes> RecordingNotes => Set<Domain.Attachments.RecordingNotes>();

    public DbSet<StoredMessageTranslation> MessageTranslations => Set<StoredMessageTranslation>();

    public DbSet<Domain.Conversations.SupportNote> SupportNotes => Set<Domain.Conversations.SupportNote>();

    /// <summary>Phase 58: an organization's saved replies for support.</summary>
    public DbSet<Domain.Conversations.SavedReply> SavedReplies => Set<Domain.Conversations.SavedReply>();

    /// <summary>Phase 61: team replies waiting to be emailed.</summary>
    public DbSet<Domain.Conversations.SupportEmailOutbox> SupportEmailOutbox => Set<Domain.Conversations.SupportEmailOutbox>();

    public DbSet<Application.Messaging.OutboxMessage> OutboxMessages => Set<Application.Messaging.OutboxMessage>();

    public DbSet<Domain.Conversations.ConversationExport> ConversationExports => Set<Domain.Conversations.ConversationExport>();

    public DbSet<Domain.Organizations.OrganizationDrive> OrganizationDrives => Set<Domain.Organizations.OrganizationDrive>();

    public DbSet<Domain.Organizations.OrganizationFileStore> OrganizationFileStores => Set<Domain.Organizations.OrganizationFileStore>();

    // Phase 87: reported backups and restore checks.
    public DbSet<Domain.Recovery.RecoveryReport> RecoveryReports => Set<Domain.Recovery.RecoveryReport>();

    public DbSet<Domain.Diagnostics.AppCrash> AppCrashes => Set<Domain.Diagnostics.AppCrash>();

    // Phase 86: ticketing systems and the tickets of support cases.
    public DbSet<Domain.Tickets.TicketConnection> TicketConnections => Set<Domain.Tickets.TicketConnection>();

    // Phase 131: reported messages and people.
    public DbSet<Domain.Moderation.AbuseReport> AbuseReports => Set<Domain.Moderation.AbuseReport>();

    public DbSet<Domain.Ai.AiSetting> AiSettings => Set<Domain.Ai.AiSetting>();

    public DbSet<Domain.Ai.KnowledgeSource> KnowledgeSources => Set<Domain.Ai.KnowledgeSource>();

    public DbSet<Domain.Ai.KnowledgeTestQuestion> KnowledgeTestQuestions => Set<Domain.Ai.KnowledgeTestQuestion>();

    public DbSet<Domain.Ai.KnowledgeTestRun> KnowledgeTestRuns => Set<Domain.Ai.KnowledgeTestRun>();

    public DbSet<Domain.Ai.WebsiteAgent> WebsiteAgents => Set<Domain.Ai.WebsiteAgent>();

    public DbSet<Domain.Ai.ProposedAnswer> ProposedAnswers => Set<Domain.Ai.ProposedAnswer>();

    public DbSet<Domain.Ai.KnowledgeTestResult> KnowledgeTestResults => Set<Domain.Ai.KnowledgeTestResult>();

    public DbSet<Domain.Ai.SupportReport> SupportReports => Set<Domain.Ai.SupportReport>();

    public DbSet<Domain.Ai.SupportReportCase> SupportReportCases => Set<Domain.Ai.SupportReportCase>();

    public DbSet<Domain.Ai.SupportReportTopic> SupportReportTopics => Set<Domain.Ai.SupportReportTopic>();

    public DbSet<Domain.Ai.AiUsage> AiUsage => Set<Domain.Ai.AiUsage>();

    public DbSet<Domain.Ai.AiJob> AiJobs => Set<Domain.Ai.AiJob>();

    public DbSet<Domain.Ai.AiJobAudio> AiJobAudio => Set<Domain.Ai.AiJobAudio>();

    public DbSet<Domain.Tickets.ExternalTicket> ExternalTickets => Set<Domain.Tickets.ExternalTicket>();

    public DbSet<Domain.Tickets.TicketUpdate> TicketUpdates => Set<Domain.Tickets.TicketUpdate>();

    // Phases 164 and 165: the organization's directory, its people and its groups.
    public DbSet<Domain.Organizations.OrganizationDirectory> OrganizationDirectories => Set<Domain.Organizations.OrganizationDirectory>();

    public DbSet<Domain.Organizations.DirectoryPerson> DirectoryPeople => Set<Domain.Organizations.DirectoryPerson>();

    public DbSet<Domain.Organizations.DirectoryGroup> DirectoryGroups => Set<Domain.Organizations.DirectoryGroup>();

    public DbSet<Domain.Organizations.DirectoryGroupMember> DirectoryGroupMembers => Set<Domain.Organizations.DirectoryGroupMember>();

    public DbSet<Domain.Organizations.DirectoryGroupWorkspace> DirectoryGroupWorkspaces => Set<Domain.Organizations.DirectoryGroupWorkspace>();

    public DbSet<Domain.Organizations.DirectoryGrant> DirectoryGrants => Set<Domain.Organizations.DirectoryGrant>();

    // Phase 85: service accounts, webhooks and their deliveries.
    public DbSet<Domain.Integrations.ServiceAccount> ServiceAccounts => Set<Domain.Integrations.ServiceAccount>();

    public DbSet<Domain.Integrations.ServiceAccountChannel> ServiceAccountChannels => Set<Domain.Integrations.ServiceAccountChannel>();

    public DbSet<Domain.Integrations.IncomingAddress> IncomingAddresses => Set<Domain.Integrations.IncomingAddress>();

    public DbSet<Domain.Integrations.Bot> Bots => Set<Domain.Integrations.Bot>();

    public DbSet<Domain.Integrations.BotPlace> BotPlaces => Set<Domain.Integrations.BotPlace>();

    public DbSet<Domain.Integrations.Webhook> Webhooks => Set<Domain.Integrations.Webhook>();

    public DbSet<Domain.Integrations.WebhookDelivery> WebhookDeliveries => Set<Domain.Integrations.WebhookDelivery>();

    public DbSet<Domain.Integrations.SupportEventItem> SupportEvents => Set<Domain.Integrations.SupportEventItem>();

    // Phase 84: moving documents between storages, and leftover files.
    public DbSet<Domain.Organizations.OrganizationFileMove> OrganizationFileMoves => Set<Domain.Organizations.OrganizationFileMove>();

    public DbSet<Domain.Organizations.StoredFileRemoval> StoredFileRemovals => Set<Domain.Organizations.StoredFileRemoval>();

    public DbSet<Domain.Organizations.DriveConnection> DriveConnections => Set<Domain.Organizations.DriveConnection>();

    public DbSet<Domain.Conversations.WorkspaceImport> WorkspaceImports => Set<Domain.Conversations.WorkspaceImport>();

    public DbSet<Domain.Conversations.ImportedChannel> ImportedChannels => Set<Domain.Conversations.ImportedChannel>();

    public DbSet<Domain.Conversations.ImportedPerson> ImportedPeople => Set<Domain.Conversations.ImportedPerson>();

    /// <summary>Phase 78: the text of deleted messages that can still be restored.</summary>
    public DbSet<Domain.Conversations.DeletedMessage> DeletedMessages => Set<Domain.Conversations.DeletedMessage>();

    public DbSet<Domain.Attachments.Attachment> Attachments => Set<Domain.Attachments.Attachment>();

    public DbSet<Domain.Administration.AuditEntry> AuditEntries => Set<Domain.Administration.AuditEntry>();

    public DbSet<Domain.Administration.InstallationSetting> InstallationSettings => Set<Domain.Administration.InstallationSetting>();

    public DbSet<Domain.Authorization.AccessRole> AccessRoles => Set<Domain.Authorization.AccessRole>();

    public DbSet<Domain.Authorization.AccessRoleGrant> AccessRolePermissions => Set<Domain.Authorization.AccessRoleGrant>();

    public DbSet<Domain.Authorization.AccessGroup> AccessGroups => Set<Domain.Authorization.AccessGroup>();

    public DbSet<Domain.Authorization.AccessGroupMember> AccessGroupMembers => Set<Domain.Authorization.AccessGroupMember>();

    public DbSet<Domain.Authorization.AccessRoleGroupAssignment> AccessRoleGroupAssignments => Set<Domain.Authorization.AccessRoleGroupAssignment>();

    public DbSet<Domain.Widgets.Widget> Widgets => Set<Domain.Widgets.Widget>();

    public DbSet<Domain.Widgets.WidgetResponder> WidgetResponders => Set<Domain.Widgets.WidgetResponder>();

    public DbSet<Domain.Widgets.Visitor> Visitors => Set<Domain.Widgets.Visitor>();

    public DbSet<Domain.Widgets.VisitorSession> VisitorSessions => Set<Domain.Widgets.VisitorSession>();

    /// <summary>Phase 57: where each widget was seen loading.</summary>
    public DbSet<Domain.Widgets.WidgetInstallation> WidgetInstallations => Set<Domain.Widgets.WidgetInstallation>();

    /// <summary>Data Protection key ring, shared by all API instances using this database.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>
    /// Shadow property of history entries: the creation time as UTC ticks (Phase 13), so message
    /// retention can compare ages in the database on SQLite as well. Set on insert.
    /// </summary>
    public const string CreatedAtTicks = "CreatedAtTicks";

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AssignCaseNumbersAsync(sync: true, CancellationToken.None).GetAwaiter().GetResult();
        StampCreationTicks();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await AssignCaseNumbersAsync(sync: false, cancellationToken).ConfigureAwait(false);
        StampCreationTicks();
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gives new website conversations their case number (Phase 56). The organization's counter is
    /// raised with one atomic UPDATE … RETURNING per organization, outside the save, so concurrent
    /// saves never get the same number; a save that then fails leaves a gap, which is harmless.
    /// An organization added in the same save takes its numbers from its own (new) counter.
    /// </summary>
    private async Task AssignCaseNumbersAsync(bool sync, CancellationToken cancellationToken)
    {
        var groups = ChangeTracker.Entries<Domain.Conversations.Conversation>()
            .Where(e => e.State == EntityState.Added && e.Entity.Type == Domain.Conversations.ConversationType.Website
                && e.Entity.OrganizationId is not null && e.Entity.CaseNumber is null)
            .Select(e => e.Entity)
            .GroupBy(c => c.OrganizationId!.Value)
            .ToList();
        foreach (var group in groups)
        {
            var count = group.Count();
            long first;
            var added = ChangeTracker.Entries<Domain.Organizations.Organization>()
                .FirstOrDefault(e => e.State == EntityState.Added && e.Entity.Id == group.Key);
            if (added is not null)
            {
                first = added.Entity.ReserveSupportCaseNumbers(count);
            }
            else
            {
                var query = Database.SqlQuery<long>(
                    $"UPDATE organizations SET support_case_counter = support_case_counter + {count} WHERE id = {group.Key} RETURNING support_case_counter AS \"Value\"");
                var last = sync ? query.AsEnumerable().ToList() : await query.ToListAsync(cancellationToken).ConfigureAwait(false);
                if (last.Count != 1)
                {
                    continue; // the organization is gone; the save fails on its foreign key
                }

                first = last[0] - count + 1;
            }

            foreach (var conversation in group.OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Id))
            {
                conversation.AssignCaseNumber(first++);
            }
        }
    }

    public DbSet<Search.SearchQueueItem> SearchQueue => Set<Search.SearchQueueItem>();

    public DbSet<Search.MessageSearchRow> MessageSearch => Set<Search.MessageSearchRow>();

    public DbSet<Domain.Conversations.MessageReaction> MessageReactions => Set<Domain.Conversations.MessageReaction>();

    public DbSet<Domain.Conversations.ThreadFollow> ThreadFollows => Set<Domain.Conversations.ThreadFollow>();

    public DbSet<Domain.Conversations.MessageMention> MessageMentions => Set<Domain.Conversations.MessageMention>();

    public DbSet<Domain.Conversations.MessagePin> MessagePins => Set<Domain.Conversations.MessagePin>();

    /// <summary>Phase 71: files pinned in their conversation.</summary>
    public DbSet<Domain.Conversations.FilePin> FilePins => Set<Domain.Conversations.FilePin>();

    public DbSet<Domain.Conversations.SavedMessage> SavedMessages => Set<Domain.Conversations.SavedMessage>();

    /// <summary>Phase 70: saved search filters, one person's each.</summary>
    public DbSet<SavedSearch> SavedSearches => Set<SavedSearch>();

    public DbSet<Domain.Conversations.MessageDraft> MessageDrafts => Set<Domain.Conversations.MessageDraft>();

    public DbSet<Domain.Conversations.AssistantTurn> AssistantTurns => Set<Domain.Conversations.AssistantTurn>();

    public DbSet<Domain.Recurring.RecurringTask> RecurringTasks => Set<Domain.Recurring.RecurringTask>();

    public DbSet<Domain.Recurring.RecurringRun> RecurringRuns => Set<Domain.Recurring.RecurringRun>();

    public DbSet<Domain.Conversations.ScheduledMessage> ScheduledMessages => Set<Domain.Conversations.ScheduledMessage>();

    public DbSet<Domain.Conversations.ScheduledMessageFile> ScheduledMessageFiles => Set<Domain.Conversations.ScheduledMessageFile>();

    public DbSet<Domain.Conversations.Reminder> Reminders => Set<Domain.Conversations.Reminder>();

    public DbSet<Notifications.PushQueueItem> PushQueue => Set<Notifications.PushQueueItem>();

    public DbSet<ChangeLogItem> ChangeLog => Set<ChangeLogItem>();

    public DbSet<Notifications.WebPushKeys> WebPushKeys => Set<Notifications.WebPushKeys>();

    public DbSet<Domain.Notifications.PushSubscription> PushSubscriptions => Set<Domain.Notifications.PushSubscription>();

    public DbSet<Domain.Notifications.NativePushDevice> NativePushDevices => Set<Domain.Notifications.NativePushDevice>();

    public DbSet<Domain.Notifications.PushedNotice> PushedNotices => Set<Domain.Notifications.PushedNotice>();

    public DbSet<Notifications.PushGatewayRegistration> PushGatewayRegistrations => Set<Notifications.PushGatewayRegistration>();

    /// <summary>
    /// Creation ticks for new history entries, and a search queue row (Phase 14) for every message
    /// that is created, edited or deleted, in the same transaction as the change.
    /// </summary>
    private void StampCreationTicks()
    {
        var queued = new List<Search.SearchQueueItem>();
        var pushes = new List<Notifications.PushQueueItem>();
        var supportRouting = new List<SupportRoutingOutboxItem>();
        var supportEvents = new List<Domain.Integrations.SupportEventItem>();
        var changes = new Dictionary<Guid, ChangeLogItem>();
        var now = DateTimeOffset.UtcNow;

        // Route work is an outbox event in the same save/transaction as a support case change.
        // Demo imports and unrelated conversations do not create routing work.
        foreach (var entry in ChangeTracker.Entries<Domain.Conversations.Conversation>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)
                || entry.Entity.Type != Domain.Conversations.ConversationType.Website
                || entry.Entity.OrganizationId is not { } organizationId)
            {
                continue;
            }

            supportRouting.Add(new SupportRoutingOutboxItem
            {
                Id = Guid.CreateVersion7(now),
                OrganizationId = organizationId,
                ConversationId = entry.Entity.Id,
                EventType = entry.State == EntityState.Added ? SupportRoutingOutboxItem.Created : StartedWaiting(entry) ? SupportRoutingOutboxItem.Waiting : SupportRoutingOutboxItem.Changed,
                EnqueuedAtUtc = now,
                EnqueuedAtTicks = now.UtcTicks,
                AvailableAtUtc = now,
                AvailableAtTicks = now.UtcTicks,
            });

            // Phase 85: what webhooks report, with the case as it is after this change.
            if (!entry.Entity.IsDemo)
            {
                foreach (var type in ChangedIn(entry))
                {
                    supportEvents.Add(Domain.Integrations.SupportEventItem.Record(type, entry.Entity, InOrder()));
                }

                foreach (var message in ChangeTracker.Entries<Domain.Conversations.ConversationEvent>()
                    .Where(m => m.State == EntityState.Added && m.Entity.IsMessage && m.Entity.ConversationId == entry.Entity.Id))
                {
                    supportEvents.Add(Domain.Integrations.SupportEventItem.Record(Domain.Integrations.WebhookEvents.MessageAdded, entry.Entity, InOrder(), message.Entity));
                }

                // Events of one save are reported in this order: a case before its first message.
                DateTimeOffset InOrder() => now.AddTicks(supportEvents.Count);
            }
        }

        // Change log (Phase 22): every new or changed history entry, and entries whose reactions
        // changed, so reconnecting clients can catch up. Old history (demo data) is not logged.
        void Changed(Guid conversationId, Guid entryId) =>
            changes.TryAdd(entryId, new ChangeLogItem { ConversationId = conversationId, EntryId = entryId, RecordedTicks = now.UtcTicks });

        foreach (var entry in ChangeTracker.Entries<Domain.Attachments.AttachmentTranscript>().Where(t => t.State is EntityState.Added or EntityState.Modified))
        {
            Changed(entry.Entity.ConversationId, entry.Entity.MessageId);
            if (entry.State == EntityState.Modified)
            {
                // Phase 94: an approved text is found by search; it may have been approved, corrected or taken back.
                queued.Add(new Search.SearchQueueItem { EntryId = entry.Entity.MessageId, ConversationId = entry.Entity.ConversationId, EnqueuedAtTicks = now.UtcTicks });
            }
        }

        foreach (var notes in ChangeTracker.Entries<Domain.Attachments.RecordingNotes>().Where(n => n.State is EntityState.Added or EntityState.Modified && n.Entity.WasShared))
        {
            Changed(notes.Entity.ConversationId, notes.Entity.MessageId);
        }

        foreach (var entry in ChangeTracker.Entries<Domain.Conversations.ConversationEvent>())
        {
            if (entry.State == EntityState.Modified || (entry.State == EntityState.Added && now - entry.Entity.CreatedAtUtc < TimeSpan.FromMinutes(5)))
            {
                Changed(entry.Entity.ConversationId, entry.Entity.Id);
            }

            if (entry.State == EntityState.Added)
            {
                entry.Property(CreatedAtTicks).CurrentValue = entry.Entity.CreatedAtUtc.UtcTicks;

                // New messages are pushed (Phase 15), and support assignments (Phase 66); demo data
                // loads old history and is not pushed.
                if ((entry.Entity.IsMessage || entry.Entity.Kind == Domain.Conversations.ConversationEventKind.Assigned) && DateTimeOffset.UtcNow - entry.Entity.CreatedAtUtc < TimeSpan.FromMinutes(5))
                {
                    pushes.Add(new Notifications.PushQueueItem { EntryId = entry.Entity.Id, EnqueuedAtTicks = DateTimeOffset.UtcNow.UtcTicks });
                }
            }

            if (entry.Entity.IsMessage && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                queued.Add(new Search.SearchQueueItem
                {
                    EntryId = entry.Entity.Id,
                    ConversationId = entry.Entity.ConversationId,
                    EnqueuedAtTicks = DateTimeOffset.UtcNow.UtcTicks,
                });
            }
        }

        // Phase 130: a contact request is pushed like a message.
        foreach (var entry in ChangeTracker.Entries<Domain.Contacts.ContactRequest>()
            .Where(r => r.State == EntityState.Added && now - r.Entity.CreatedAtUtc < TimeSpan.FromMinutes(5)))
        {
            pushes.Add(new Notifications.PushQueueItem { EntryId = entry.Entity.Id, EnqueuedAtTicks = now.UtcTicks });
        }

        // Phase 136: so are invitations to an organization, or to a partner room as a guest.
        foreach (var (id, createdAt) in ChangeTracker.Entries<Domain.Organizations.OrganizationInvitation>().Where(i => i.State == EntityState.Added).Select(i => (i.Entity.Id, i.Entity.CreatedAtUtc))
            .Concat(ChangeTracker.Entries<Domain.Organizations.GuestInvitation>().Where(i => i.State == EntityState.Added).Select(i => (i.Entity.Id, i.Entity.CreatedAtUtc))))
        {
            if (now - createdAt < TimeSpan.FromMinutes(5))
            {
                pushes.Add(new Notifications.PushQueueItem { EntryId = id, EnqueuedAtTicks = now.UtcTicks });
            }
        }

        // Linking attachments changes the indexed text (file names) of a message added in the same save.
        foreach (var entry in ChangeTracker.Entries<Domain.Attachments.Attachment>())
        {
            if (entry.State == EntityState.Modified && entry.Entity.MessageEntryId is { } messageId && queued.All(q => q.EntryId != messageId))
            {
                queued.Add(new Search.SearchQueueItem
                {
                    EntryId = messageId,
                    ConversationId = entry.Entity.ConversationId,
                    EnqueuedAtTicks = DateTimeOffset.UtcNow.UtcTicks,
                });
            }
        }

        foreach (var entry in ChangeTracker.Entries<Domain.Conversations.MessageReaction>())
        {
            if (entry.State is EntityState.Added or EntityState.Deleted)
            {
                Changed(entry.Entity.ConversationId, entry.Entity.EntryId);
            }
        }

        SearchQueue.AddRange(queued);
        PushQueue.AddRange(pushes);
        SupportRoutingOutbox.AddRange(supportRouting);
        SupportEvents.AddRange(supportEvents);
        ChangeLog.AddRange(changes.Values);
    }

    private static bool StartedWaiting(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Domain.Conversations.Conversation> entry) =>
        entry.Entity.WaitsForAgent
        && (entry.Property(c => c.SupportStatus).OriginalValue != Domain.Conversations.SupportStatus.Open || entry.Property(c => c.AssignedToUserId).OriginalValue is not null
            || entry.Property(c => c.AssistantUserId).OriginalValue is not null);

    private static IEnumerable<string> ChangedIn(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Domain.Conversations.Conversation> entry)
    {
        if (entry.State == EntityState.Added)
        {
            yield return Domain.Integrations.WebhookEvents.CaseCreated;
            yield break;
        }

        if (Differs(c => c.SupportStatus))
        {
            yield return Domain.Integrations.WebhookEvents.CaseStatusChanged;
        }

        if (Differs(c => c.AssignedToUserId))
        {
            yield return Domain.Integrations.WebhookEvents.CaseAssigned;
        }

        if (Differs(c => c.SupportPriority))
        {
            yield return Domain.Integrations.WebhookEvents.CasePriorityChanged;
        }

        if (Differs(c => c.SupportTags))
        {
            yield return Domain.Integrations.WebhookEvents.CaseTagsChanged;
        }

        bool Differs<T>(System.Linq.Expressions.Expression<Func<Domain.Conversations.Conversation, T>> property)
        {
            var value = entry.Property(property);
            return value.IsModified && !EqualityComparer<T>.Default.Equals(value.OriginalValue, value.CurrentValue);
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);

        builder.Entity<RuentisUser>().ToTable("users");
        builder.Entity<RuentisRole>().ToTable("roles");
        builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<Microsoft.AspNetCore.Identity.IdentityRoleClaim<Guid>>().ToTable("role_claims");
        // Phase 158. The framework only maps passkeys itself from "schema version 3", which also changes other tables.
        builder.Entity<Microsoft.AspNetCore.Identity.IdentityUserPasskey<Guid>>(passkey =>
        {
            passkey.ToTable("user_passkeys");
            passkey.HasKey(p => p.CredentialId);
            passkey.Property(p => p.CredentialId).HasMaxLength(1024);
            passkey.OwnsOne(p => p.Data).ToJson("data");
            passkey.HasOne<RuentisUser>().WithMany().HasForeignKey(p => p.UserId).IsRequired();
        });
        builder.Entity<DataProtectionKey>().ToTable("data_protection_keys");

        builder.ApplyConfigurationsFromAssembly(typeof(RuentisDbContext).Assembly);
        ApplySnakeCaseNames(builder);
    }

    private static void ApplySnakeCaseNames(ModelBuilder builder)
    {
        // What is kept as JSON inside a column (passkeys) has no table or columns of its own.
        foreach (var entity in builder.Model.GetEntityTypes().Where(e => !e.IsMappedToJson()))
        {
            if (entity.GetTableName() is { } table)
            {
                entity.SetTableName(ToSnakeCase(table));
            }

            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(ToSnakeCase(property.GetColumnName()));
            }

            foreach (var key in entity.GetKeys())
            {
                key.SetName(ToSnakeCase(key.GetName()!));
            }

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                foreignKey.SetConstraintName(ToSnakeCase(foreignKey.GetConstraintName()!));
            }

            foreach (var index in entity.GetIndexes())
            {
                index.SetDatabaseName(ToSnakeCase(index.GetDatabaseName()!));
            }
        }
    }

    internal static string ToSnakeCase(string name)
    {
        var result = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                var previous = i > 0 ? name[i - 1] : '\0';
                var next = i + 1 < name.Length ? name[i + 1] : '\0';
                var boundary = i > 0 && previous != '_' &&
                    (char.IsLower(previous) || char.IsDigit(previous) || (char.IsUpper(previous) && char.IsLower(next)));
                if (boundary)
                {
                    result.Append('_');
                }

                result.Append(char.ToLowerInvariant(c));
            }
            else
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }
}
