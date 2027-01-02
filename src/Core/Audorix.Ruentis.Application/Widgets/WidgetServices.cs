using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Domain.Attachments;
using Audorix.Ruentis.Domain.Integrations;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Domain.Widgets;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Widgets;

/// <param name="AssistantReady">Phase 176: the chosen assistant works on this server.</param>
public sealed record WidgetView(Widget Widget, IReadOnlyList<UserSummary> Responders, IReadOnlyList<WidgetInstallation>? Installations = null,
    string? AssistantName = null, bool AssistantReady = false)
{
    /// <summary>Phase 57: where the widget was seen, for the origins allowed now.</summary>
    public IReadOnlyList<WidgetInstallation> SeenOn =>
        (Installations ?? []).Where(i => Widget.Origins.Contains(i.Origin, StringComparer.Ordinal)).ToList();
}

/// <summary>A widget together with its signing secret, returned only when the secret is created or replaced.</summary>
public sealed record WidgetWithSecret(WidgetView View, string Secret);

public sealed record WidgetChanges(
    string? Name, string? Title, string? WelcomeMessage, string? AccentColor, WidgetPosition? Position, string? DefaultLanguage, bool? AllowAnonymous,
    IReadOnlyList<string>? AllowedOrigins, bool? Enabled, IReadOnlyList<Guid>? ResponderIds, BusinessHoursChange? BusinessHours = null,
    string? InboundEmail = null, AssistantChange? Assistant = null);

/// <summary>Phase 176. <paramref name="Id"/>: the module, or empty for none. Visitors see <paramref name="Name"/> with a label that it is an assistant.</summary>
/// <param name="Questions">For the organization's own AI assistant (Phase 101); null: they stay.</param>
public sealed record AssistantChange(string? Id, string? Name, IReadOnlyList<string>? Questions = null);

/// <summary>Phase 56. <paramref name="Enabled"/> false: the team answers at any time. Days are English weekday names.</summary>
public sealed record BusinessHoursChange(bool Enabled, string? TimeZone, IReadOnlyList<(string Day, string Opens, string Closes)>? Days);

/// <summary>
/// Widget administration by organization owners and administrators (Phase 10). The signing secret
/// is shown once on creation and on rotation; afterwards only its protected form is stored.
/// Responders must be active members; a widget can only be enabled with an allowed origin and a responder.
/// </summary>
public sealed class WidgetService(
    IWidgetStore store,
    IWidgetSecretProtector protector,
    OrganizationService organizations,
    IOrganizationStore organizationStore,
    IUserDirectory directory,
    AuditService audit,
    IWebsiteAssistants assistants,
    Ai.IWebsiteAgentStore agents,
    Ai.AiService ai,
    Integrations.IBotStore bots,
    IVisitorAccounts accounts,
    TimeProvider time)
{
    /// <summary>The organization's own AI assistant (Phase 101), when an owner allowed it. Null for the agent: nobody has set it up yet.</summary>
    public async Task<(bool Allowed, Domain.Ai.WebsiteAgent? Agent)> FindAgentAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return (await ai.AllowsWebsiteAgentAsync(organizationId, cancellationToken).ConfigureAwait(false), await agents.FindAsync(organizationId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The assistants an owner can choose on this server; none without a module that brings one.</summary>
    public async Task<IReadOnlyList<WebsiteAssistantInfo>> ListAssistantsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return assistants.List();
    }

    public async Task<IReadOnlyList<WidgetView>> ListAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var views = new List<WidgetView>();
        foreach (var widget in await store.ListForOrganizationAsync(organizationId, cancellationToken).ConfigureAwait(false))
        {
            views.Add(await ViewAsync(widget, cancellationToken).ConfigureAwait(false));
        }

        return views;
    }

    public async Task<WidgetView> GetAsync(Guid userId, Guid organizationId, Guid widgetId, CancellationToken cancellationToken)
    {
        var widget = await RequireWidgetAsync(userId, organizationId, widgetId, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(widget, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WidgetWithSecret> CreateAsync(Guid userId, Guid organizationId, string? name, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var secret = NewSecret();
        var now = time.GetUtcNow();
        var widget = Widget.Create(Guid.CreateVersion7(now), organizationId, name ?? string.Empty, userId, protector.Protect(secret), now);
        store.Add(widget);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await store.ReplaceRespondersAsync(widget.Id, [userId], cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync("widgets.created", userId, "widget", widget.Id.ToString(), new Dictionary<string, object?> { ["organization"] = organizationId.ToString() },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return new WidgetWithSecret(await ViewAsync(widget, cancellationToken).ConfigureAwait(false), secret);
    }

    public async Task<WidgetView> UpdateAsync(Guid userId, Guid organizationId, Guid widgetId, WidgetChanges changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var widget = await RequireWidgetAsync(userId, organizationId, widgetId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();

        // Every check runs before anything is written, so a refused change leaves the widget as it was.
        var responders = changes.ResponderIds?.Distinct().ToList();
        foreach (var id in responders ?? [])
        {
            if (await organizationStore.FindMemberAsync(organizationId, id, cancellationToken).ConfigureAwait(false) is not { IsActive: true })
            {
                throw new RequestValidationException("responderIds", "responder_not_member");
            }
        }

        var responderCount = responders?.Count ?? (await store.ListResponderIdsAsync(widgetId, cancellationToken).ConfigureAwait(false)).Count;
        if (changes.Enabled == true && responderCount == 0)
        {
            throw new RequestValidationException("responderIds", "widget_responders_required");
        }

        // The one chosen already may stay, also while its module does not work.
        var assistant = string.IsNullOrWhiteSpace(changes.Assistant?.Id) ? null : changes.Assistant;
        var supervised = assistant?.Id == Domain.Ai.WebsiteAgent.AssistantId;
        if (assistant is not null && assistant.Id != widget.AssistantModule && !await IsReadyAsync(organizationId, assistant.Id!, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("widget_assistant_not_available");
        }

        // Older answers keep the name they were given under, so another name is another account.
        var newBot = assistant is null ? null
            : Bot.CreateAssistant(Guid.CreateVersion7(now), organizationId, widgetId, Guid.CreateVersion7(now), assistant.Name, userId, now, supervised);
        var existingBot = newBot is null ? null : await bots.FindAssistantAsync(widgetId, newBot.Name, supervised, cancellationToken).ConfigureAwait(false);

        // One for the whole organization: a new name or other questions are for all its website chats.
        if (supervised)
        {
            var agent = await agents.FindAsync(organizationId, cancellationToken).ConfigureAwait(false);
            var renamed = agent is not null && agent.Name != newBot!.Name;
            if (agent is null)
            {
                agent = Domain.Ai.WebsiteAgent.Create(organizationId);
                agents.Add(agent);
            }

            agent.Change(newBot!.Name, assistant!.Questions, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            foreach (var other in renamed ? await store.ListForOrganizationAsync(organizationId, cancellationToken).ConfigureAwait(false) : [])
            {
                if (other.Id != widgetId && other.AssistantModule == Domain.Ai.WebsiteAgent.AssistantId
                    && await store.FindAsync(other.Id, cancellationToken).ConfigureAwait(false) is { } tracked)
                {
                    await UseBotAsync(tracked, Domain.Ai.WebsiteAgent.AssistantId, await bots.FindAssistantAsync(other.Id, agent.Name, true, cancellationToken).ConfigureAwait(false),
                        Bot.CreateAssistant(Guid.CreateVersion7(now), organizationId, other.Id, Guid.CreateVersion7(now), agent.Name, userId, now, ai: true), now, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        widget.Update(
            changes.Name ?? widget.Name,
            changes.Title ?? widget.Title,
            changes.WelcomeMessage ?? widget.WelcomeMessage,
            changes.AccentColor ?? widget.AccentColor,
            changes.Position ?? widget.Position,
            changes.DefaultLanguage ?? widget.DefaultLanguage,
            changes.AllowAnonymous ?? widget.AllowAnonymous,
            changes.AllowedOrigins ?? widget.Origins,
            now);

        // Phase 61: "" clears the support address; another widget's address is refused.
        if (changes.InboundEmail is { } inbound)
        {
            var normalized = inbound.Trim().ToLowerInvariant();
            if (normalized.Length > 0
                && await store.FindByInboundEmailAsync(normalized, cancellationToken).ConfigureAwait(false) is { } other && other.Id != widget.Id)
            {
                throw new ConflictException("widget_inbound_email_taken");
            }

            widget.SetInboundEmail(normalized, now);
        }

        if (changes.BusinessHours is { } hours)
        {
            widget.SetBusinessHours(hours.Enabled ? WeeklyHours.Create((hours.Days ?? []).Select(ParseDay)) : null, hours.TimeZone, now);
        }

        if (changes.Enabled is { } enabled)
        {
            widget.SetEnabled(enabled, now);
        }
        else if (responderCount == 0 && widget.Enabled)
        {
            widget.SetEnabled(false, now); // no one left to answer
        }

        if (changes.Assistant is not null)
        {
            await UseBotAsync(widget, assistant?.Id, existingBot, newBot, now, cancellationToken).ConfigureAwait(false);
        }

        if (responders is not null)
        {
            await store.ReplaceRespondersAsync(widgetId, responders, cancellationToken).ConfigureAwait(false); // also saves the widget
        }
        else
        {
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        await audit.RecordAsync("widgets.updated", userId, "widget", widgetId.ToString(),
            changes.Assistant is null ? null : new Dictionary<string, object?> { ["assistant"] = widget.AssistantModule }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return await ViewAsync(widget, cancellationToken).ConfigureAwait(false);
    }

    private async Task UseBotAsync(Widget widget, string? assistantId, Bot? existing, Bot? created, DateTimeOffset now, CancellationToken cancellationToken)
    {
        widget.SetAssistant(assistantId, (existing ?? created)?.UserId, now);
        if (created is not null && existing is null)
        {
            bots.Add(created);
            await accounts.CreateAsync(created.UserId, created.Name, "en", cancellationToken).ConfigureAwait(false); // Also saves the bot and the widget.
        }
    }

    private async Task<bool> IsReadyAsync(Guid organizationId, string assistantId, CancellationToken cancellationToken) =>
        assistantId == Domain.Ai.WebsiteAgent.AssistantId ? await ai.AllowsWebsiteAgentAsync(organizationId, cancellationToken).ConfigureAwait(false) : assistants.List().Any(a => a.Id == assistantId);

    /// <summary>Replaces the signing secret; tokens signed with the old one stop working at once.</summary>
    public async Task<WidgetWithSecret> RotateSecretAsync(Guid userId, Guid organizationId, Guid widgetId, CancellationToken cancellationToken)
    {
        var widget = await RequireWidgetAsync(userId, organizationId, widgetId, cancellationToken).ConfigureAwait(false);
        var secret = NewSecret();
        widget.ReplaceSecret(protector.Protect(secret), time.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync("widgets.secret_rotated", userId, "widget", widgetId.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return new WidgetWithSecret(await ViewAsync(widget, cancellationToken).ConfigureAwait(false), secret);
    }

    private static (DayOfWeek, string, string) ParseDay((string Day, string Opens, string Closes) day) =>
        Enum.TryParse<DayOfWeek>(day.Day, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) && !int.TryParse(day.Day, out _)
            ? (parsed, day.Opens, day.Closes)
            : throw new DomainRuleException("widget_business_hours_invalid", "Days are monday to sunday.");

    private static string NewSecret() => IdentityTokens.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private async Task<WidgetView> ViewAsync(Widget widget, CancellationToken cancellationToken)
    {
        var ids = await store.ListResponderIdsAsync(widget.Id, cancellationToken).ConfigureAwait(false);
        var users = await directory.GetSummariesAsync(ids, cancellationToken).ConfigureAwait(false);
        var installations = await store.ListInstallationsAsync(widget.Id, cancellationToken).ConfigureAwait(false);
        var assistant = widget.AssistantUserId is { } bot ? (await directory.GetSummariesAsync([bot], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(bot) : null;
        return new WidgetView(widget, ids.Where(users.ContainsKey).Select(id => users[id]).OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
            installations, assistant?.DisplayName, widget.AssistantModule is { } module && await IsReadyAsync(widget.OrganizationId, module, cancellationToken).ConfigureAwait(false));
    }

    private async Task RequireManagerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Widget> RequireWidgetAsync(Guid userId, Guid organizationId, Guid widgetId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var widget = await store.FindAsync(widgetId, cancellationToken).ConfigureAwait(false);
        return widget is not null && widget.OrganizationId == organizationId ? widget : throw new ResourceNotFoundException("widget_not_found");
    }
}

/// <summary>Phase 60: a case in a signed-in visitor's list.</summary>
/// <param name="Title">The visitor's first message (shortened), what the case is about from their side.</param>
/// <param name="CanResume">Open or pending, or resolved within the resume window.</param>
public sealed record VisitorCaseListItem(Guid ConversationId, long? CaseNumber, Domain.Conversations.SupportStatus Status, string? Title,
    DateTimeOffset CreatedAtUtc, DateTimeOffset LastActivityAtUtc, bool Current, bool CanResume);

/// <summary>The authenticated visitor behind a session token.</summary>
public sealed record VisitorPrincipal(Guid SessionId, Guid VisitorId, Guid WidgetId, Guid UserId, string DisplayName, bool Identified, bool IsTest = false);

public sealed record VisitorSessionStarted(string Token, DateTimeOffset ExpiresAtUtc, VisitorPrincipal Visitor);

/// <summary>What a visitor sees of its conversation: the history and who answers.</summary>
public sealed record VisitorConversationView(
    Guid? ConversationId, HistoryPage History, IReadOnlyList<UserSummary> Responders, long LastReadSequence, VisitorCaseView? Case = null);

/// <summary>
/// The visitor side of a widget (Phase 10, owner decisions): anonymous sessions (if the widget allows
/// them) or identities signed by the host server; one conversation per visitor, created with the
/// first message; per-address and per-session rate limits; attachments only for identified visitors.
/// Everything a visitor does goes through the same conversation, messaging and attachment rules as
/// signed-in users, with the visitor's stand-in account.
/// </summary>
public sealed class VisitorService(
    IWidgetStore store,
    IWidgetSecretProtector protector,
    IVisitorAccounts accounts,
    ConversationService conversations,
    MessagingService messaging,
    AttachmentService attachments,
    VisitorRateLimiter limiter,
    IWebsiteAssistants assistants,
    Ai.AiService ai,
    IUserDirectory directory,
    TimeProvider time,
    IOptionsSnapshot<WidgetSettings> settings)
{
    private const string NotFound = "widget_not_found";

    /// <summary>A widget visitors may use right now (exists, enabled, feature on).</summary>
    public async Task<Widget> RequirePublicWidgetAsync(Guid widgetId, CancellationToken cancellationToken)
    {
        if (!settings.Value.Enabled)
        {
            throw new ResourceNotFoundException(NotFound);
        }

        var widget = await store.FindAsync(widgetId, cancellationToken).ConfigureAwait(false);
        return widget is { Enabled: true } ? widget : throw new ResourceNotFoundException(NotFound);
    }

    /// <summary>
    /// Starts a visitor session. With <paramref name="identityToken"/> the host server vouches for the
    /// visitor; without it the visitor is anonymous (if allowed). The embedding page's origin, as
    /// reported by the frame, must be one of the widget's origins (browsers also enforce this with
    /// frame-ancestors; this is the abuse-control layer of ADR-024).
    /// </summary>
    public async Task<VisitorSessionStarted> StartSessionAsync(
        Guid widgetId, string? identityToken, string? parentOrigin, string? language, string? remoteAddress, CancellationToken cancellationToken)
    {
        var widget = await RequirePublicWidgetAsync(widgetId, cancellationToken).ConfigureAwait(false);
        if (!widget.AllowsOrigin(parentOrigin))
        {
            throw new ForbiddenException("widget_origin_not_allowed");
        }

        var options = settings.Value;
        var now = time.GetUtcNow();
        var lang = Widget.VisitorLanguage(language);
        Visitor visitor;
        if (!string.IsNullOrWhiteSpace(identityToken))
        {
            var identity = Verify(widget, identityToken, now);
            visitor = await store.FindVisitorBySubjectAsync(widget.Id, identity.Subject, cancellationToken).ConfigureAwait(false) ?? await CreateIdentifiedAsync(widget, identity, lang, now, cancellationToken).ConfigureAwait(false);
            await accounts.ChangeLanguageAsync(visitor.UserId, lang, cancellationToken).ConfigureAwait(false);
            await ApplyAsync(visitor, identity, now, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (!widget.AllowAnonymous)
            {
                throw new UnauthorizedVisitorException("widget_identity_required");
            }

            if (!limiter.TryAcquire($"session:{ClientAddress.Key(remoteAddress)}", options.AnonymousSessionsPerHourPerAddress, TimeSpan.FromHours(1)))
            {
                throw new TooManyRequestsException();
            }

            var userId = Guid.CreateVersion7(now);
            var name = $"Visitor {Convert.ToHexString(RandomNumberGenerator.GetBytes(2))}";
            await accounts.CreateAsync(userId, name, lang, cancellationToken).ConfigureAwait(false);
            visitor = Visitor.CreateAnonymous(Guid.CreateVersion7(now), widget.Id, userId, name, now);
            store.Add(visitor);
        }

        var token = IdentityTokens.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var session = VisitorSession.Start(Guid.CreateVersion7(now), visitor.Id, widget.Id, Hash(token), now, options.SessionLifetime);
        store.Add(session);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new VisitorSessionStarted(token, session.ExpiresAtUtc,
            new VisitorPrincipal(session.Id, visitor.Id, widget.Id, visitor.UserId, visitor.DisplayName, visitor.IsIdentified));
    }

    /// <summary>
    /// Phase 176: a newer token for the same person, so that their name, address and details are right
    /// without a new session.
    /// </summary>
    public async Task RefreshIdentityAsync(VisitorPrincipal principal, string? identityToken, CancellationToken cancellationToken)
    {
        RequireIdentified(principal);
        if (!limiter.TryAcquire($"identity:{principal.VisitorId}", settings.Value.MessagesPerMinute, TimeSpan.FromMinutes(1)))
        {
            throw new TooManyRequestsException();
        }

        var now = time.GetUtcNow();
        var identity = Verify(await RequirePublicWidgetAsync(principal.WidgetId, cancellationToken).ConfigureAwait(false), identityToken, now);
        if (await store.FindVisitorAsync(principal.VisitorId, cancellationToken).ConfigureAwait(false) is not { } visitor || visitor.ExternalSubject != identity.Subject)
        {
            throw new UnauthorizedVisitorException();
        }

        await ApplyAsync(visitor, identity, now, cancellationToken).ConfigureAwait(false);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What the website says about the customer of a case, for people who may read the case.</summary>
    public async Task<Visitor?> FindForStaffAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var item = await conversations.GetSupportCaseAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        return await store.FindVisitorByUserAsync(item.Conversation.CreatedByUserId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The name of the assistant that answers new conversations of this widget first, or null.</summary>
    public async Task<string?> FindAssistantNameAsync(Widget widget, CancellationToken cancellationToken) =>
        await AssistantOfAsync(widget, cancellationToken).ConfigureAwait(false) is { } id ? (await directory.GetSummariesAsync([id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(id)?.DisplayName : null;

    /// <summary>The visitor would rather talk to a person; the assistant does not come back.</summary>
    public async Task<VisitorCaseView> AskForPersonAsync(VisitorPrincipal visitor, CancellationToken cancellationToken)
    {
        var conversationId = await RequireConversationIdAsync(visitor, cancellationToken).ConfigureAwait(false);
        await conversations.HandOverToPeopleAsync(conversationId, cancellationToken).ConfigureAwait(false);
        return await conversations.GetVisitorCaseAsync(visitor.UserId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A module that is gone or does not work cannot answer: people do from the start.</summary>
    private async Task<Guid?> AssistantOfAsync(Widget widget, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(widget);
        return widget.AssistantModule switch
        {
            null => null,
            Domain.Ai.WebsiteAgent.AssistantId => await ai.AllowsWebsiteAgentAsync(widget.OrganizationId, cancellationToken).ConfigureAwait(false) ? widget.AssistantUserId : null,
            var module => assistants.List().Any(a => a.Id == module) ? widget.AssistantUserId : null,
        };
    }

    private VerifiedIdentity Verify(Widget widget, string? identityToken, DateTimeOffset now)
    {
        string secret;
        try
        {
            secret = protector.Unprotect(widget.ProtectedSecret);
        }
        catch (CryptographicException)
        {
            // The server lost the keys it was saved with. The owner has to replace the secret.
            throw new DependencyUnavailableException("widget_secret_unreadable");
        }

        return IdentityTokens.Verify(identityToken, secret, widget.Id, now, settings.Value.IdentityTokenMaxLifetime) ?? throw new UnauthorizedVisitorException();
    }

    private async Task ApplyAsync(Visitor visitor, VerifiedIdentity identity, DateTimeOffset now, CancellationToken cancellationToken)
    {
        visitor.SetDetails(identity.Details);
        if (visitor.DisplayName == identity.Name && visitor.Email == identity.Email)
        {
            return;
        }

        visitor.UpdateIdentity(identity.Name, identity.Email, now);
        await accounts.RenameAsync(visitor.UserId, identity.Name, cancellationToken).ConfigureAwait(false);
        if (await store.FindConversationIdAsync(visitor.WidgetId, visitor.UserId, cancellationToken).ConfigureAwait(false) is { } conversationId
            && await conversations.RequireAccessAsync(visitor.UserId, conversationId, cancellationToken).ConfigureAwait(false) is var (conversation, _))
        {
            conversation.RenameVisitor(identity.Name);
        }
    }

    /// <summary>The name test visitors chat under (Phase 57).</summary>
    public const string TestVisitorName = "Test visitor";

    /// <summary>
    /// Phase 57, install check: the embedded chat loaded on <paramref name="origin"/>. Allowed origins
    /// are recorded (at most every few minutes per origin and server); anything else is ignored.
    /// </summary>
    public async Task ReportPageViewAsync(Widget widget, string? origin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(widget);
        if (widget.MatchOrigin(origin) is not { } allowed
            || !limiter.TryAcquire($"seen:{widget.Id:N}:{allowed}", 1, WidgetInstallation.RefreshInterval))
        {
            return;
        }

        await store.RecordInstallationSeenAsync(widget.Id, allowed, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Phase 57: a session for an owner or administrator to try the widget as a visitor from the widget
    /// settings (the caller checked they manage it). A new anonymous test visitor each time, even when
    /// the widget asks for identified visitors; its conversation is marked as a test. The widget must
    /// be switched on, so the test goes through the same routing and inbox as real visitors.
    /// </summary>
    public async Task<VisitorSessionStarted> StartTestSessionAsync(Widget widget, string? language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(widget);
        if (!settings.Value.Enabled || !widget.Enabled)
        {
            throw new DomainRuleException("widget_test_needs_enabled", "Switch the widget on to try it.");
        }

        var now = time.GetUtcNow();
        var lang = Widget.VisitorLanguage(language);
        var userId = Guid.CreateVersion7(now);
        await accounts.CreateAsync(userId, TestVisitorName, lang, cancellationToken).ConfigureAwait(false);
        var visitor = Visitor.CreateTest(Guid.CreateVersion7(now), widget.Id, userId, TestVisitorName, now);
        store.Add(visitor);
        var token = IdentityTokens.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var session = VisitorSession.Start(Guid.CreateVersion7(now), visitor.Id, widget.Id, Hash(token), now, settings.Value.SessionLifetime);
        store.Add(session);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new VisitorSessionStarted(token, session.ExpiresAtUtc,
            new VisitorPrincipal(session.Id, visitor.Id, widget.Id, visitor.UserId, visitor.DisplayName, false, true));
    }

    /// <summary>The visitor behind a bearer token, or null (unknown, revoked, expired, widget off). Renews the session while used.</summary>
    public async Task<VisitorPrincipal?> AuthenticateAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128 || !settings.Value.Enabled)
        {
            return null;
        }

        var session = await store.FindSessionByHashAsync(Hash(token), cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        if (session is null || !session.IsActive(now))
        {
            return null;
        }

        var widget = await store.FindAsync(session.WidgetId, cancellationToken).ConfigureAwait(false);
        var visitor = await store.FindVisitorAsync(session.VisitorId, cancellationToken).ConfigureAwait(false);
        if (widget is not { Enabled: true } || visitor is null)
        {
            return null;
        }

        if (session.Touch(now, settings.Value.SessionLifetime, settings.Value.SessionTouchInterval))
        {
            visitor.Seen(now);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return new VisitorPrincipal(session.Id, visitor.Id, widget.Id, visitor.UserId, visitor.DisplayName, visitor.IsIdentified, visitor.IsTest);
    }

    /// <summary>Whether a visitor session is still valid (checked on every realtime call).</summary>
    public async Task<bool> IsSessionActiveAsync(Guid sessionId, CancellationToken cancellationToken) =>
        settings.Value.Enabled
        && await store.FindSessionAsync(sessionId, cancellationToken).ConfigureAwait(false) is { } session
        && session.IsActive(time.GetUtcNow())
        && await store.FindAsync(session.WidgetId, cancellationToken).ConfigureAwait(false) is { Enabled: true };

    public async Task EndSessionAsync(VisitorPrincipal visitor, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        var session = await store.FindSessionByHashAsync(Hash(token), cancellationToken).ConfigureAwait(false);
        if (session is not null && session.Id == visitor.SessionId)
        {
            session.Revoke(time.GetUtcNow());
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<VisitorConversationView> GetConversationAsync(VisitorPrincipal visitor, long? beforeSequence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        var id = await store.FindConversationIdAsync(visitor.WidgetId, visitor.UserId, cancellationToken).ConfigureAwait(false);
        if (id is not { } conversationId)
        {
            return new VisitorConversationView(null, new HistoryPage([], null, false), [], 0);
        }

        var history = await conversations.GetHistoryAsync(visitor.UserId, conversationId, beforeSequence, null, cancellationToken).ConfigureAwait(false);
        var detail = await conversations.GetAsync(visitor.UserId, conversationId, cancellationToken).ConfigureAwait(false);
        var supportCase = await conversations.GetVisitorCaseAsync(visitor.UserId, conversationId, cancellationToken).ConfigureAwait(false);
        return new VisitorConversationView(conversationId, history,
            detail.Participants.Where(p => !p.Participant.IsVisitor).Select(p => p.User).ToList(), detail.Summary.Me.LastReadSequence, supportCase);
    }

    /// <summary>
    /// The visitor leaves an address to be answered at by email (Phase 56, offline intake). Needs the
    /// conversation, so the widget sends the message first.
    /// </summary>
    public async Task<VisitorCaseView> SetReplyEmailAsync(VisitorPrincipal visitor, string? email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        var conversationId = await RequireConversationIdAsync(visitor, cancellationToken).ConfigureAwait(false);
        return await conversations.SetVisitorReplyEmailAsync(visitor.UserId, conversationId, email, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a message, starting the visitor's conversation with the first one.</summary>
    public async Task<(HistoryEntryView Message, bool Created)> SendAsync(
        VisitorPrincipal visitor, string? clientMessageId, string? body, IReadOnlyList<Guid>? attachmentIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (!limiter.TryAcquire($"messages:{visitor.SessionId}", settings.Value.MessagesPerMinute, TimeSpan.FromMinutes(1)))
        {
            throw new TooManyRequestsException();
        }

        var conversationId = await EnsureConversationAsync(visitor, cancellationToken).ConfigureAwait(false);
        var result = await messaging.SendAsync(visitor.UserId, conversationId, clientMessageId, body, null, cancellationToken, attachmentIds).ConfigureAwait(false);
        if (result.Created)
        {
            await conversations.ReopenOnVisitorMessageAsync(visitor.UserId, conversationId, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Signed-in (identified) visitors only, owner decision.</summary>
    public async Task<Attachment> UploadAsync(
        VisitorPrincipal visitor, string? fileName, string? contentType, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (!visitor.Identified)
        {
            throw new ForbiddenException("widget_attachments_identified_only");
        }

        var conversationId = await EnsureConversationAsync(visitor, cancellationToken).ConfigureAwait(false);
        return await attachments.UploadAsync(visitor.UserId, conversationId, fileName, contentType, null, content, cancellationToken).ConfigureAwait(false);
    }

    public Task<Guid?> GetConversationIdAsync(VisitorPrincipal visitor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return store.FindConversationIdAsync(visitor.WidgetId, visitor.UserId, cancellationToken);
    }

    public async Task<Guid> RequireConversationIdAsync(VisitorPrincipal visitor, CancellationToken cancellationToken) =>
        await store.FindConversationIdAsync(visitor.WidgetId, visitor.UserId, cancellationToken).ConfigureAwait(false)
        ?? throw new ResourceNotFoundException("conversation_not_found");

    private async Task<Guid> EnsureConversationAsync(VisitorPrincipal visitor, CancellationToken cancellationToken)
    {
        if (await store.FindConversationIdAsync(visitor.WidgetId, visitor.UserId, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        var widget = await RequirePublicWidgetAsync(visitor.WidgetId, cancellationToken).ConfigureAwait(false);
        var responders = await store.ListResponderIdsAsync(widget.Id, cancellationToken).ConfigureAwait(false);
        var conversation = await conversations.CreateWebsiteConversationAsync(widget.OrganizationId, widget.Id, visitor.UserId, visitor.DisplayName, responders, cancellationToken,
            isTest: visitor.IsTest, assistantUserId: await AssistantOfAsync(widget, cancellationToken).ConfigureAwait(false),
            supervised: widget.AssistantModule == Domain.Ai.WebsiteAgent.AssistantId).ConfigureAwait(false);
        await store.SetCurrentConversationAsync(visitor.VisitorId, conversation.Id, cancellationToken).ConfigureAwait(false);
        return conversation.Id;
    }

    // ---- Customer portal (Phase 60): signed-in visitors see and resume their cases --------------------

    public const int CaseTitleLength = 120;

    /// <summary>The signed-in visitor's cases, most recent first.</summary>
    public async Task<IReadOnlyList<VisitorCaseListItem>> ListCasesAsync(VisitorPrincipal visitor, CancellationToken cancellationToken)
    {
        RequireIdentified(visitor);
        var ids = await store.ListConversationIdsAsync(visitor.WidgetId, visitor.UserId, cancellationToken).ConfigureAwait(false);
        var current = await store.FindConversationIdAsync(visitor.WidgetId, visitor.UserId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        return (await conversations.ListVisitorCasesAsync(visitor.UserId, ids, cancellationToken).ConfigureAwait(false))
            .Select(c => new VisitorCaseListItem(c.Conversation.Id, c.Conversation.CaseNumber, c.Conversation.SupportStatus ?? Domain.Conversations.SupportStatus.Open,
                Shorten(c.FirstMessage), c.Conversation.CreatedAtUtc, c.Conversation.LastActivityAtUtc, c.Conversation.Id == current, CanResume(c.Conversation, now)))
            .ToList();
    }

    /// <summary>The public history of one of the signed-in visitor's cases (messages and events; never internal notes).</summary>
    public async Task<HistoryPage> GetCaseHistoryAsync(VisitorPrincipal visitor, Guid conversationId, long? beforeSequence, CancellationToken cancellationToken)
    {
        await RequireOwnCaseAsync(visitor, conversationId, cancellationToken).ConfigureAwait(false);
        return await conversations.GetHistoryAsync(visitor.UserId, conversationId, beforeSequence, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Continues one of the signed-in visitor's cases: it becomes the current conversation, and the
    /// next message reopens it if it was resolved. Resolved cases older than the resume window stay read-only.
    /// </summary>
    public async Task ResumeCaseAsync(VisitorPrincipal visitor, Guid conversationId, CancellationToken cancellationToken)
    {
        await RequireOwnCaseAsync(visitor, conversationId, cancellationToken).ConfigureAwait(false);
        var (conversation, _) = await conversations.RequireAccessAsync(visitor.UserId, conversationId, cancellationToken).ConfigureAwait(false);
        if (!CanResume(conversation, time.GetUtcNow()))
        {
            throw new DomainRuleException("widget_case_not_resumable", "This conversation was resolved too long ago to continue. Start a new one.");
        }

        await store.SetCurrentConversationAsync(visitor.VisitorId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The signed-in visitor's next message starts a new case; earlier cases stay in the list.</summary>
    public async Task StartNewCaseAsync(VisitorPrincipal visitor, CancellationToken cancellationToken)
    {
        RequireIdentified(visitor);
        await store.SetCurrentConversationAsync(visitor.VisitorId, null, cancellationToken).ConfigureAwait(false);
    }

    private bool CanResume(Domain.Conversations.Conversation conversation, DateTimeOffset now) =>
        conversation.SupportStatus != Domain.Conversations.SupportStatus.Closed
        || now - conversation.LastActivityAtUtc <= settings.Value.CaseResumeWindow;

    private async Task RequireOwnCaseAsync(VisitorPrincipal visitor, Guid conversationId, CancellationToken cancellationToken)
    {
        RequireIdentified(visitor);
        var ids = await store.ListConversationIdsAsync(visitor.WidgetId, visitor.UserId, cancellationToken).ConfigureAwait(false);
        if (!ids.Contains(conversationId))
        {
            throw new ResourceNotFoundException("conversation_not_found");
        }
    }

    /// <summary>Only visitors the host vouched for: an anonymous browser session is not enough to show earlier cases.</summary>
    private static void RequireIdentified(VisitorPrincipal visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (!visitor.Identified)
        {
            throw new ForbiddenException("widget_portal_identified_only");
        }
    }

    private static string? Shorten(string? text)
    {
        var line = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length == 0 ? null : line.Length <= CaseTitleLength ? line : string.Concat(line.AsSpan(0, CaseTitleLength - 1), "…");
    }

    private async Task<Visitor> CreateIdentifiedAsync(Widget widget, VerifiedIdentity identity, string language, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var userId = Guid.CreateVersion7(now);
        await accounts.CreateAsync(userId, identity.Name, language, cancellationToken).ConfigureAwait(false);
        var visitor = Visitor.CreateIdentified(Guid.CreateVersion7(now), widget.Id, userId, identity.Subject, identity.Name, identity.Email, now);
        store.Add(visitor);
        return visitor;
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>A visitor credential or identity was missing or invalid (401).</summary>
public sealed class UnauthorizedVisitorException(string code = "widget_identity_invalid") : ApplicationRuleException(code, "The visitor could not be identified.");

/// <summary>A rate limit was reached (429).</summary>
public sealed class TooManyRequestsException() : ApplicationRuleException("too_many_requests", "Too many requests.");
