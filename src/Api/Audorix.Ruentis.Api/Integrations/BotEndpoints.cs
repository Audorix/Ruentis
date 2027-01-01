using System.Security.Claims;
using System.Text.Encodings.Web;
using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Contracts.V1.Ai;
using Audorix.Ruentis.Contracts.V1.Integrations;
using Audorix.Ruentis.Domain.Integrations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Integrations;

/// <summary>
/// Bots (Phase 170, ADR-073): administrators manage them below <c>/organizations/{id}/bots</c>,
/// managers add them to conversations, and the bots themselves work below <c>/bot</c>.
/// </summary>
internal static class BotEndpoints
{
    public static void AddBots(this IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, BotAuthenticationHandler>(BotAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder().AddPolicy(BotAuthenticationHandler.Policy, p => p.AddAuthenticationSchemes(BotAuthenticationHandler.SchemeName)
            .RequireAuthenticatedUser().RequireClaim(BotAuthenticationHandler.BotClaim));
    }

    public static void MapBotEndpoints(this RouteGroupBuilder v1)
    {
        MapManagement(v1.MapGroup("/organizations/{organizationId:guid}/bots").RequireAuthorization().WithTags("Bots"));
        v1.MapPost("/conversations/{conversationId:guid}/bots", async (Guid conversationId, AddBotRequest request, HttpContext http, BotService service, CancellationToken ct) =>
        {
            await service.AddToConversationAsync(http.User.RequireUserId(), conversationId, request.BotId, ct);
            return TypedResults.NoContent();
        }).RequireAuthorization().WithTags("Bots")
            .WithSummary("Adds a bot to a group or channel the caller manages. It reads from then on. It is removed like any other member. 409 bot_not_allowed_here: an AI assistant, and the place was not chosen for it.");
        v1.MapGet("/conversations/{conversationId:guid}/bots/available", async (Guid conversationId, HttpContext http, BotService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListForConversationAsync(http.User.RequireUserId(), conversationId, ct)).Select(b => ToAvailable(b, true)).ToList()))
            .RequireAuthorization().WithTags("Bots")
            .WithSummary("The bots that can be added to a group or channel the caller manages.");
    }

    /// <summary>Outside the group with antiforgery tokens: only the key in the header allows a request, never a cookie.</summary>
    public static void MapBotApi(this WebApplication app) =>
        MapBot(app.MapGroup("/api/v1/bot").RequireAuthorization(BotAuthenticationHandler.Policy).RequireRateLimiting(IntegrationSetup.RateLimitPolicy).WithTags("Bot API"));

    private static void MapManagement(RouteGroupBuilder bots)
    {
        bots.MapGet("", async (Guid organizationId, HttpContext http, BotService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(http.User.RequireUserId(), organizationId, ct)).Select(ToResponse).ToList()))
            .WithSummary("The organization's bots, without their keys (owners and administrators).");
        bots.MapGet("/available", async (Guid organizationId, HttpContext http, BotService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListForMembersAsync(http.User.RequireUserId(), organizationId, ct))
                .Select(b => ToAvailable(b.Bot, b.MayAdd)).ToList()))
            .WithSummary("The bots a member can chat with or add to groups and channels they manage.");
        bots.MapGet("/places", async (Guid organizationId, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var (workspaces, channels) = await service.ListChoosablePlacesAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.Ok(new ChoosableBotPlacesResponse(
                workspaces.Select(w => new BotPlaceResponse(w.Id, w.Name)).ToList(),
                channels.Select(c => new ChoosableChannelResponse(c.Channel.Id, c.Channel.Title!, c.WorkspaceName)).ToList()));
        }).WithSummary("The workspaces, and the channels you manage, that you can choose for an AI assistant (owners and administrators).");
        bots.MapPost("", async (Guid organizationId, CreateBotRequest request, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var (bot, key) = await service.CreateAsync(http.User.RequireUserId(), organizationId, request.Name, request.Description, request.ManagersMayAdd, request.DirectChats, ToLimits(request.Ai), ct);
            return TypedResults.Ok(new BotKeyResponse(bot.Id, bot.Name, key));
        }).WithSummary("Makes a bot (owners and administrators). Its key is in this answer only.");
        bots.MapPut("/{botId:guid}", async (Guid organizationId, Guid botId, ChangeBotRequest request, HttpContext http, BotService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.ChangeAsync(
                http.User.RequireUserId(), organizationId, botId, request.Description, request.ManagersMayAdd, request.DirectChats, request.Paused, ToLimits(request.Ai), ct))))
            .WithSummary("Changes what a bot is allowed, or pauses or resumes it. This takes effect at once.");
        bots.MapPost("/{botId:guid}/key", async (Guid organizationId, Guid botId, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var (bot, key) = await service.ReplaceKeyAsync(http.User.RequireUserId(), organizationId, botId, ct);
            return TypedResults.Ok(new BotKeyResponse(bot.Id, bot.Name, key));
        }).WithSummary("Makes a new key. The previous one stops working at once.");
        bots.MapDelete("/{botId:guid}", async (Guid organizationId, Guid botId, HttpContext http, BotService service, CancellationToken ct) =>
        {
            await service.WithdrawAsync(http.User.RequireUserId(), organizationId, botId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Withdraws a bot for good: its key stops working and it leaves every group and channel. Its messages stay.");
    }

    private static void MapBot(RouteGroupBuilder api)
    {
        api.MapGet("", (HttpContext http) =>
        {
            var bot = BotAuthenticationHandler.Require(http);
            return TypedResults.Ok(new BotSelfResponse(bot.Id, bot.UserId, bot.Name, bot.OrganizationId, bot.State == BotState.Paused, bot.IsAi, bot is { IsAi: true, Support: true }, bot is { IsAi: true, Knowledge: true }));
        }).WithSummary("The bot the key belongs to, also while it is paused.");
        api.MapGet("/conversations", async (HttpContext http, BotService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListConversationsAsync(BotAuthenticationHandler.Require(http), ct))
                .Select(c => new BotConversationResponse(c.Id, Name(c.Type), c.Title, c.Person, c.ConfirmedSequence)).ToList()))
            .WithSummary("The conversations the bot is in now.");
        api.MapGet("/messages", async (int? limit, int? wait, HttpContext http, BotService service, IHostApplicationLifetime lifetime, CancellationToken ct) =>
        {
            // A waiting request must not hold up a restart of the server.
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.ApplicationStopping);
            IReadOnlyList<BotMessage> messages;
            try
            {
                messages = await service.GetMessagesAsync(BotAuthenticationHandler.Require(http), limit ?? 50, wait ?? 0, stop.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                messages = [];
            }

            return TypedResults.Ok(new BotMessagesResponse(messages.Select(ToMessage).ToList()));
        }).WithSummary("Messages the bot has not confirmed yet, oldest first in each conversation: limit (1-100, default 50), wait (up to 25 seconds for the next one). Without the bot's own and other bots' messages.");
        api.MapPost("/conversations/{conversationId:guid}/confirm", async (
            Guid conversationId, ConfirmBotMessagesRequest request, HttpContext http, BotService service, CancellationToken ct) =>
        {
            await service.ConfirmAsync(BotAuthenticationHandler.Require(http), conversationId, request.Sequence, ct);
            return TypedResults.NoContent();
        }).WithSummary("Confirms everything in the conversation up to the sequence. It is not delivered again, and people see it as read.");
        api.MapPost("/conversations/{conversationId:guid}/messages", async (
            Guid conversationId, SendBotMessageRequest request, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var (message, _) = await service.SendAsync(BotAuthenticationHandler.Require(http), conversationId, request.Text, request.ClientMessageId, request.ReplyToId,
                request.ThreadId, request.MentionUserIds, ct);
            return TypedResults.Ok(new SentBotMessageResponse(message.Entry.Id, message.Entry.ConversationId, message.Entry.Sequence, message.Entry.CreatedAtUtc));
        }).WithSummary("Sends a message as the bot, optionally as a reply or in a thread. @everyone notifies nobody extra.");
        MapSupport(api.MapGroup("/cases"));
        MapKnowledge(api.MapGroup("/knowledge"));
    }

    /// <summary>Phase 98. Asked anew for every answer, so that a source that was withdrawn is in none of them.</summary>
    private static void MapKnowledge(RouteGroupBuilder api)
    {
        api.MapGet("", async (HttpContext http, BotService service, CancellationToken ct) =>
            TypedResults.Ok(new BotKnowledgeResponse((await service.ListKnowledgeAsync(BotAuthenticationHandler.Require(http), ct))
                .Select(s => new BotKnowledgeItemResponse(s.Id, Ai.KnowledgeSetup.Name(s.Kind), s.Title, s.Address, new DateTimeOffset(s.ChangedAtTicks, TimeSpan.Zero))).ToList())))
            .WithSummary("For an AI assistant with approved knowledge: what it may base answers on now, without the texts. Ask before each answer and forget what is no longer in it.");
        api.MapGet("/{sourceId:guid}", async (Guid sourceId, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var source = await service.GetKnowledgeAsync(BotAuthenticationHandler.Require(http), sourceId, ct);
            return TypedResults.Ok(new BotKnowledgeTextResponse(
                source.Id, Ai.KnowledgeSetup.Name(source.Kind), source.Title, source.Address, new DateTimeOffset(source.ChangedAtTicks, TimeSpan.Zero), source.Text));
        }).WithSummary("One of them with its text. 404 knowledge_not_found: it was withdrawn, or its page is gone.");
    }

    /// <summary>Phase 96. There is no way here to write to the customer.</summary>
    private static void MapSupport(RouteGroupBuilder api)
    {
        api.MapGet("", async (string? status, long? before, int? limit, HttpContext http, BotService service, IUserDirectory directory, CancellationToken ct) =>
        {
            var (cases, next) = await service.ListCasesAsync(BotAuthenticationHandler.Require(http), IntegrationEndpoints.ParseStatus(status), before, limit ?? 50, ct);
            return TypedResults.Ok(new IntegrationCasesResponse(await IntegrationEndpoints.ToCasesAsync(cases, directory, ct), next));
        }).WithSummary("For an AI assistant with support: cases, highest number first: status (open/pending/closed/all), limit (1-100), before (nextBefore of the previous page).");
        api.MapGet("/{caseId:guid}/messages", async (Guid caseId, long? before, int? limit, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var (found, page) = await service.ListCaseMessagesAsync(BotAuthenticationHandler.Require(http), caseId, before, limit, ct);
            return TypedResults.Ok(IntegrationEndpoints.ToMessages(found, page));
        }).WithSummary("A case's messages, oldest first within the page; start with the newest page and go back with before. Internal notes are never included.");
        api.MapPost("/{caseId:guid}/notes", async (Guid caseId, AddCaseNoteRequest request, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var note = await service.AddCaseNoteAsync(BotAuthenticationHandler.Require(http), caseId, request.Text, request.ClientNoteId, ct);
            return TypedResults.Ok(new AddedCaseNoteResponse(note.Id, note.ConversationId, note.CreatedAtUtc));
        }).WithSummary("Adds an internal note for the team, up to 4,000 characters. The customer never sees it.");
    }

    private static BotMessageResponse ToMessage(BotMessage m) => new(
        m.Entry.Id, m.Entry.ConversationId, Name(m.Type), m.Title, m.Entry.Sequence, new BotAuthorResponse(m.Entry.ActorUserId, m.AuthorDeleted ? null : m.AuthorName),
        m.Entry.Body ?? string.Empty, m.Entry.CreatedAtUtc, m.MentionsBot, m.Entry.ReplyToEntryId, m.Entry.ThreadRootId, m.Entry.Automated,
        m.Files.Select(f => new IntegrationFileResponse(f.Name, f.ContentType, f.Size)).ToList());

    private static BotResponse ToResponse(BotView view) => new(
        view.Bot.Id, view.Bot.UserId, view.Bot.Name, view.Bot.Description, view.Bot.ManagersMayAdd, view.Bot.DirectChats, view.Bot.State == BotState.Paused,
        view.Bot.KeyEnding, view.Rooms, new DateTimeOffset(view.Bot.CreatedAtTicks, TimeSpan.Zero),
        view.Bot.LastUsedAtTicks is { } used ? new DateTimeOffset(used, TimeSpan.Zero) : null,
        view.Places is not { } places ? null : new BotAiResponse(view.Bot.Groups, view.Bot.Support,
            places.Workspaces.Select(p => new BotPlaceResponse(p.Id, p.Name)).ToList(), places.Channels.Select(p => new BotPlaceResponse(p.Id, p.Name)).ToList(), view.Bot.Knowledge));

    private static AvailableBotResponse ToAvailable(Bot bot, bool mayAdd) => new(bot.Id, bot.UserId, bot.Name, bot.Description, bot.DirectChats, mayAdd, bot.IsAi);

    private static AiLimits? ToLimits(AiLimitsContract? ai) => ai is null ? null : new AiLimits(ai.Groups, ai.Support, ai.Knowledge, ai.WorkspaceIds ?? [], ai.ChannelIds ?? []);

    private static string Name(Domain.Conversations.ConversationType type) => type.ToString().ToLowerInvariant();
}

/// <summary>
/// A bot's key in <c>Authorization: Bearer</c>. It opens the endpoints below <c>/api/v1/bot</c> only:
/// all others ask for a person's sign-in, a visitor's session or a service account.
/// </summary>
internal sealed class BotAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Bot";
    public const string Policy = "bot";
    public const string BotClaim = "ruentis:bot";
    private const string BotItem = "ruentis.bot";

    public static Bot Require(HttpContext context) =>
        context.Items[BotItem] as Bot ?? throw new InvalidOperationException("The endpoint does not require a bot.");

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var service = Context.RequestServices.GetRequiredService<BotService>();
        if (await service.AuthenticateAsync(header["Bearer ".Length..].Trim(), Context.RequestAborted).ConfigureAwait(false) is not { } bot)
        {
            return AuthenticateResult.Fail("The key is not valid.");
        }

        Context.Items[BotItem] = bot;
        // No user identifier: nothing that works for a person can take this for one.
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(BotClaim, bot.Id.ToString())], SchemeName)), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}
