using System.Security.Claims;
using System.Text.Encodings.Web;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Integrations;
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
            .WithSummary("Adds a bot to a group or channel the caller manages. It reads from then on. It is removed like any other member.");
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
                .Select(b => new AvailableBotResponse(b.Bot.Id, b.Bot.UserId, b.Bot.Name, b.Bot.Description, b.Bot.DirectChats, b.MayAdd)).ToList()))
            .WithSummary("The bots a member can chat with or add to groups and channels they manage.");
        bots.MapPost("", async (Guid organizationId, CreateBotRequest request, HttpContext http, BotService service, CancellationToken ct) =>
        {
            var (bot, key) = await service.CreateAsync(http.User.RequireUserId(), organizationId, request.Name, request.Description, request.ManagersMayAdd, request.DirectChats, ct);
            return TypedResults.Ok(new BotKeyResponse(bot.Id, bot.Name, key));
        }).WithSummary("Makes a bot (owners and administrators). Its key is in this answer only.");
        bots.MapPut("/{botId:guid}", async (Guid organizationId, Guid botId, ChangeBotRequest request, HttpContext http, BotService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.ChangeAsync(
                http.User.RequireUserId(), organizationId, botId, request.Description, request.ManagersMayAdd, request.DirectChats, request.Paused, ct))))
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
            return TypedResults.Ok(new BotSelfResponse(bot.Id, bot.UserId, bot.Name, bot.OrganizationId, bot.State == BotState.Paused));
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
    }

    private static BotMessageResponse ToMessage(BotMessage m) => new(
        m.Entry.Id, m.Entry.ConversationId, Name(m.Type), m.Title, m.Entry.Sequence, new BotAuthorResponse(m.Entry.ActorUserId, m.AuthorDeleted ? null : m.AuthorName),
        m.Entry.Body ?? string.Empty, m.Entry.CreatedAtUtc, m.MentionsBot, m.Entry.ReplyToEntryId, m.Entry.ThreadRootId, m.Entry.Automated,
        m.Files.Select(f => new IntegrationFileResponse(f.Name, f.ContentType, f.Size)).ToList());

    private static BotResponse ToResponse(BotView view) => new(
        view.Bot.Id, view.Bot.UserId, view.Bot.Name, view.Bot.Description, view.Bot.ManagersMayAdd, view.Bot.DirectChats, view.Bot.State == BotState.Paused,
        view.Bot.KeyEnding, view.Rooms, new DateTimeOffset(view.Bot.CreatedAtTicks, TimeSpan.Zero),
        view.Bot.LastUsedAtTicks is { } used ? new DateTimeOffset(used, TimeSpan.Zero) : null);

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
