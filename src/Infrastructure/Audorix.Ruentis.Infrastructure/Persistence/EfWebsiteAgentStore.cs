using System.Text.Json;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>The AI assistant of each organization for its website chats, and what it proposes to the team (Phase 101).</summary>
internal sealed class EfWebsiteAgentStore(RuentisDbContext db) : IWebsiteAgentStore
{
    public Task<WebsiteAgent?> FindAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.WebsiteAgents.FirstOrDefaultAsync(a => a.OrganizationId == organizationId, cancellationToken);

    public void Add(WebsiteAgent agent) => db.WebsiteAgents.Add(agent);

    public Task<ProposedAnswer?> FindAnswerAsync(Guid conversationId, CancellationToken cancellationToken) =>
        db.ProposedAnswers.AsNoTracking().FirstOrDefaultAsync(a => a.ConversationId == conversationId, cancellationToken);

    public async Task<bool> ProposeAsync(ProposedAnswer answer, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await db.ProposedAnswers.Where(a => a.ConversationId == answer.ConversationId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            if (!await db.Conversations.AnyAsync(c => c.Id == answer.ConversationId && c.SupervisedAssistantId != null, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            var entry = db.ProposedAnswers.Add(answer);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            entry.State = EntityState.Detached;
            return true;
        }
    }

    public async Task<bool> RemoveAnswerAsync(Guid conversationId, Guid answerId, CancellationToken cancellationToken) =>
        await db.ProposedAnswers.Where(a => a.ConversationId == conversationId && a.Id == answerId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) > 0;
}

internal sealed class WebsiteAgentConfiguration : IEntityTypeConfiguration<WebsiteAgent>
{
    public void Configure(EntityTypeBuilder<WebsiteAgent> builder)
    {
        builder.ToTable("website_agents");
        builder.HasKey(a => a.OrganizationId);
        builder.Property(a => a.OrganizationId).ValueGeneratedNever();
        builder.Property(a => a.Name).HasMaxLength(Domain.Integrations.Bot.NameMaxLength);
        builder.Property(a => a.Language).HasMaxLength(8);
        builder.Property(a => a.Questions).HasConversion(
            q => JsonSerializer.Serialize(q, JsonSerializerOptions.Default), q => JsonSerializer.Deserialize<List<string>>(q, JsonSerializerOptions.Default)!,
            new ValueComparer<IReadOnlyList<string>>((a, b) => a!.SequenceEqual(b!), q => q.Count, q => q.ToList()));
        builder.HasOne<Organization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ProposedAnswerConfiguration : IEntityTypeConfiguration<ProposedAnswer>
{
    public void Configure(EntityTypeBuilder<ProposedAnswer> builder)
    {
        builder.ToTable("proposed_answers");
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Missing).HasMaxLength(ProposedAnswer.MissingMaxLength);
        builder.HasIndex(a => a.ConversationId).IsUnique();
        builder.HasOne<Conversation>().WithMany().HasForeignKey(a => a.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}
