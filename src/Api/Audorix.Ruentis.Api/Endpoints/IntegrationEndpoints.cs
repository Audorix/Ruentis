using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Api.Integrations;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Contracts.V1.Integrations;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Integrations;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Audorix.Ruentis.Api.Endpoints;

/// <summary>
/// Phase 85: owners and administrators manage service accounts and webhooks below
/// <c>/organizations/{id}</c>; service accounts read support cases and, since Phase 177, post in
/// chosen channels below <c>/integration</c>.
/// </summary>
internal static class IntegrationEndpoints
{
    private const int MaxCases = 100;

    public static RouteGroupBuilder MapIntegrationEndpoints(this RouteGroupBuilder v1)
    {
        MapAccounts(v1.MapGroup("/organizations/{organizationId:guid}/service-accounts").RequireAuthorization().WithTags("Integrations"));
        MapWebhooks(v1.MapGroup("/organizations/{organizationId:guid}/webhooks").RequireAuthorization().WithTags("Integrations"));
        MapCases(v1.MapGroup("/integration").RequireAuthorization(ServiceAccountAuthenticationHandler.CasesPolicy)
            .RequireRateLimiting(IntegrationSetup.RateLimitPolicy).WithTags("Integration API"));
        var channel = v1.MapGroup("/channels/{channelId:guid}/service-accounts").RequireAuthorization().WithTags("Channels");
        channel.MapGet("", async (Guid channelId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListChannelAccountsAsync(http.User.RequireUserId(), channelId, ct))
                .Select(a => new ChannelServiceAccountResponse(a.Id, a.Name, Time(a.LastUsedAtTicks))).ToList()))
            .WithSummary("The service accounts that may post in the channel (managers).");
        channel.MapDelete("/{accountId:guid}", async (Guid channelId, Guid accountId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.RemoveFromChannelAsync(http.User.RequireUserId(), channelId, accountId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Stops a service account from posting in the channel (managers). Its messages and other channels stay.");
        return v1;
    }

    /// <summary>Outside the group with antiforgery tokens: another system signs in with its key, never with a cookie.</summary>
    public static void MapIntegrationPosting(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1/integration/channels").RequireAuthorization(ServiceAccountAuthenticationHandler.AccountPolicy)
            .RequireRateLimiting(IntegrationSetup.RateLimitPolicy).WithTags("Integration API");
        api.MapGet("", async (HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListPostableChannelsAsync(ServiceAccountAuthenticationHandler.Require(http), ct))
                .Select(c => new IntegrationChannelResponse(c.Id, c.Title!)).ToList()))
            .WithSummary("The channels where the service account may post, by name, without archived ones.");
        api.MapPost("/{channelId:guid}/messages", async Task<Results<Created<PostedChannelMessageResponse>, Ok<PostedChannelMessageResponse>>> (
            Guid channelId, PostChannelMessageRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var (message, created) = await service.PostAsync(ServiceAccountAuthenticationHandler.Require(http), channelId, request.Text, request.ClientMessageId, ct);
            var answer = new PostedChannelMessageResponse(message.Id, message.ConversationId, message.Sequence, message.CreatedAtUtc);
            return created ? TypedResults.Created((string?)null, answer) : TypedResults.Ok(answer);
        }).WithSummary("Posts a message in a chosen channel: 201, or 200 with the first message when the clientMessageId was used before. It carries the account's name and is marked as automatic; @everyone and names stay text.");
    }

    private static void MapAccounts(RouteGroupBuilder accounts)
    {
        accounts.MapGet("", async (Guid organizationId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var channels = await service.ListAccountChannelsAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.Ok((await service.ListAccountsAsync(http.User.RequireUserId(), organizationId, ct)).Select(a => ToAccount(a, channels[a.Id])).ToList());
        })
            .WithSummary("The organization's service accounts, without their keys (owners and administrators).");
        accounts.MapPost("", async (Guid organizationId, CreateServiceAccountRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var (account, key) = await service.CreateAccountAsync(http.User.RequireUserId(), organizationId, request.Name, request.ReadCases, request.ReadMessages, request.ChannelIds ?? [], request.ExpiresInDays, ct);
            return TypedResults.Ok(new ServiceAccountKeyResponse(await ToAccountAsync(http, service, account, ct), key));
        }).WithSummary("Creates a service account that can read support cases, post in chosen channels, or both. Its key is in this answer only.");
        accounts.MapGet("/channels", async (Guid organizationId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListChoosableChannelsAsync(http.User.RequireUserId(), organizationId, ct))
                .Select(c => new ChoosableChannelResponse(c.Channel.Id, c.Channel.Title!, c.WorkspaceName)).ToList()))
            .WithSummary("The channels you manage, where you can let a service account post.");
        accounts.MapPut("/{accountId:guid}/channels", async (
            Guid organizationId, Guid accountId, SetServiceAccountChannelsRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var channelIds = request.ChannelIds ?? throw new RequestValidationException("channelIds", "value_invalid");
            var account = await service.SetAccountChannelsAsync(http.User.RequireUserId(), organizationId, accountId, channelIds, ct);
            return TypedResults.Ok(await ToAccountAsync(http, service, account, ct));
        }).WithSummary("Replaces the channels where a service account may post. You must manage each channel you add.");
        accounts.MapPost("/{accountId:guid}/key", async (
            Guid organizationId, Guid accountId, ReplaceServiceAccountKeyRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var (account, key) = await service.ReplaceKeyAsync(http.User.RequireUserId(), organizationId, accountId, request.ExpiresInDays, ct);
            return TypedResults.Ok(new ServiceAccountKeyResponse(await ToAccountAsync(http, service, account, ct), key));
        }).WithSummary("Makes a new key. The previous one stops working at once.");
        accounts.MapDelete("/{accountId:guid}", async (Guid organizationId, Guid accountId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.RemoveAccountAsync(http.User.RequireUserId(), organizationId, accountId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes a service account. Its key stops working at once.");
    }

    private static void MapWebhooks(RouteGroupBuilder webhooks)
    {
        webhooks.MapGet("", async (Guid organizationId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(await ListAsync(http, service, organizationId, ct)))
            .WithSummary("The organization's webhooks, without their secrets (owners and administrators).");
        webhooks.MapPost("", async (Guid organizationId, SaveWebhookRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var (webhook, secret) = await service.CreateWebhookAsync(http.User.RequireUserId(), organizationId, request.Name, request.Url, request.Events, ct);
            return TypedResults.Ok(new WebhookSecretResponse(webhook.Id, secret));
        }).WithSummary("Creates a webhook. The secret that signs its deliveries is in this answer only.");
        webhooks.MapPut("/{webhookId:guid}", async (Guid organizationId, Guid webhookId, SaveWebhookRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.ChangeWebhookAsync(http.User.RequireUserId(), organizationId, webhookId, request.Name, request.Url, request.Events, request.Active ?? true, ct);
            return TypedResults.Ok(await ListAsync(http, service, organizationId, ct));
        }).WithSummary("Changes a webhook, or switches it on or off. Events while it is off are not recorded.");
        webhooks.MapPost("/{webhookId:guid}/secret", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(new WebhookSecretResponse(webhookId, await service.ReplaceSecretAsync(http.User.RequireUserId(), organizationId, webhookId, ct))))
            .WithSummary("Makes a new secret. Deliveries are signed with both for one day.");
        webhooks.MapDelete("/{webhookId:guid}", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.RemoveWebhookAsync(http.User.RequireUserId(), organizationId, webhookId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes a webhook with its delivery history.");
        webhooks.MapPost("/{webhookId:guid}/test", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.TestWebhookAsync(http.User.RequireUserId(), organizationId, webhookId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Sends a webhook.test event. The result is in the delivery history.");
        webhooks.MapGet("/{webhookId:guid}/deliveries", async (
            Guid organizationId, Guid webhookId, string? state, int? skip, int? take, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            WebhookDeliveryState? only = state?.Trim().ToLowerInvariant() switch
            {
                null or "" or "all" => null,
                "pending" => WebhookDeliveryState.Pending,
                "delivered" => WebhookDeliveryState.Delivered,
                "failed" => WebhookDeliveryState.Failed,
                _ => throw new RequestValidationException("state", "value_invalid"),
            };
            var page = await service.ListDeliveriesAsync(http.User.RequireUserId(), organizationId, webhookId, only, skip ?? 0, take ?? 20, ct);
            return TypedResults.Ok(new WebhookDeliveriesResponse(page.Items.Select(ToDelivery).ToList(), page.Total));
        }).WithSummary("The delivery history, newest first: state (pending/delivered/failed/all), skip and take (1-50).");
        webhooks.MapPost("/{webhookId:guid}/deliveries/{deliveryId:guid}/replay", async (
            Guid organizationId, Guid webhookId, Guid deliveryId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(new WebhookReplayResponse(await service.ReplayAsync(http.User.RequireUserId(), organizationId, webhookId, deliveryId, ct))))
            .WithSummary("Sends one delivery again, with the same event id and content.");
        webhooks.MapPost("/{webhookId:guid}/replay", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(new WebhookReplayResponse(await service.ReplayAsync(http.User.RequireUserId(), organizationId, webhookId, null, ct))))
            .WithSummary("Sends all failed deliveries again.");
    }

    private static void MapCases(RouteGroupBuilder api)
    {
        api.MapGet("/cases", async (string? status, long? before, int? limit, HttpContext http, IIntegrationStore store, IUserDirectory directory, CancellationToken ct) =>
        {
            var only = ParseStatus(status);
            var size = limit ?? 50;
            if (size is < 1 or > MaxCases)
            {
                throw new RequestValidationException("limit", "limit_out_of_range");
            }

            var page = await store.ListCasesAsync(ServiceAccountAuthenticationHandler.Require(http).OrganizationId, only, before ?? long.MaxValue, size + 1, ct);
            var items = page.Take(size).ToList();
            return TypedResults.Ok(new IntegrationCasesResponse(await ToCasesAsync(items, directory, ct), page.Count > size ? items[^1].CaseNumber : null));
        }).WithSummary("Support cases, highest number first: status (open/pending/closed/all), limit (1-100), before (nextBefore of the previous page).");
        api.MapGet("/cases/{caseId:guid}", async (Guid caseId, HttpContext http, IIntegrationStore store, IUserDirectory directory, CancellationToken ct) =>
            TypedResults.Ok((await ToCasesAsync([await RequireCaseAsync(store, http, caseId, ct)], directory, ct))[0]))
            .WithSummary("One support case.");
        api.MapGet("/cases/{caseId:guid}/messages", async (
            Guid caseId, long? before, int? limit, HttpContext http, IIntegrationStore store, ConversationService conversations, CancellationToken ct) =>
        {
            var found = await RequireCaseAsync(store, http, caseId, ct);
            var page = await conversations.ListCaseMessagesAsync(found, before, limit, ct);
            return TypedResults.Ok(ToMessages(found, page));
        }).RequireAuthorization(ServiceAccountAuthenticationHandler.MessagesPolicy)
            .WithSummary("A case's messages, oldest first within the page; start with the newest page and go back with before. Needs the right to read messages. Private notes are never included.");
    }

    private static async Task<Conversation> RequireCaseAsync(IIntegrationStore store, HttpContext http, Guid caseId, CancellationToken ct) =>
        await store.FindCaseAsync(ServiceAccountAuthenticationHandler.Require(http).OrganizationId, caseId, ct) ?? throw new ResourceNotFoundException("conversation_not_found");

    internal static SupportStatus? ParseStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        null or "" or "all" => null,
        "open" => SupportStatus.Open,
        "pending" => SupportStatus.Pending,
        "closed" => SupportStatus.Closed,
        _ => throw new RequestValidationException("status", "value_invalid"),
    };

    internal static IntegrationMessagesResponse ToMessages(Conversation found, HistoryPage page) => new(page.Items.Select(m => new IntegrationMessageResponse(
        m.Entry.Id, m.Entry.Sequence, m.Entry.ActorUserId == found.CreatedByUserId ? "customer" : "team", m.Actor?.DisplayName,
        m.Entry.IsDeleted ? null : m.Entry.Body, m.Entry.IsDeleted, m.Entry.CreatedAtUtc, m.Entry.EditedAtUtc,
        m.Entry.IsDeleted ? [] : (m.Attachments ?? []).Select(a => new IntegrationFileResponse(a.FileName, a.ContentType, a.Size)).ToList())).ToList(), page.NextBeforeSequence);

    internal static async Task<IReadOnlyList<IntegrationCaseResponse>> ToCasesAsync(IReadOnlyList<Conversation> cases, IUserDirectory directory, CancellationToken ct)
    {
        var people = await directory.GetSummariesAsync(cases.Select(c => c.AssignedToUserId).OfType<Guid>().Distinct().ToList(), ct);
        return cases.Select(c => new IntegrationCaseResponse(c.Id, c.CaseNumber!.Value, Name(c.SupportStatus ?? SupportStatus.Open), Name(c.SupportPriority), c.Tags, c.Subject,
            c.Title, c.ReplyEmail, c.AssignedToUserId is { } a && people.GetValueOrDefault(a) is { } person ? new IntegrationPersonResponse(a, person.DisplayName) : null,
            c.WidgetId, c.IsTest, c.CreatedAtUtc, c.LastActivityAtUtc, c.FirstResponseAtUtc)).ToList();
    }

    private static async Task<IReadOnlyList<WebhookResponse>> ListAsync(HttpContext http, IntegrationService service, Guid organizationId, CancellationToken ct) =>
        (await service.ListWebhooksAsync(http.User.RequireUserId(), organizationId, ct)).Select(v => new WebhookResponse(v.Webhook.Id, v.Webhook.Name, v.Webhook.Address,
            v.Webhook.EventList, v.Webhook.IsActive, v.Webhook.Failures, v.Counts.Pending, v.Counts.Failed, Time(v.Counts.LastDeliveredTicks), Time(v.Webhook.CreatedAtTicks)!.Value)).ToList();

    private static async Task<ServiceAccountResponse> ToAccountAsync(HttpContext http, IntegrationService service, ServiceAccount account, CancellationToken ct) =>
        ToAccount(account, (await service.ListAccountChannelsAsync(http.User.RequireUserId(), account.OrganizationId, ct))[account.Id]);

    private static ServiceAccountResponse ToAccount(ServiceAccount a, IEnumerable<AccountChannel> channels) => new(a.Id, a.Name, a.Rights.HasFlag(ServiceAccountRights.ReadMessages), a.KeyEnding,
        Time(a.CreatedAtTicks)!.Value, Time(a.ExpiresAtTicks), Time(a.LastUsedAtTicks), a.Rights.HasFlag(ServiceAccountRights.ReadCases),
        channels.Select(c => new ServiceAccountChannelResponse(c.Id, c.Name, c.Archived)).ToList());

    private static WebhookDeliveryResponse ToDelivery(WebhookDelivery d) => new(d.Id, d.EventId, d.EventType, Name(d.State), d.Attempts, d.LastStatus, d.LastError, d.Payload,
        Time(d.CreatedAtTicks)!.Value, Time(d.LastAttemptTicks), d.State == WebhookDeliveryState.Pending ? Time(d.NextAttemptTicks) : null);

    private static DateTimeOffset? Time(long? ticks) => ticks is { } t ? new DateTimeOffset(t, TimeSpan.Zero) : null;

    private static string Name<T>(T value)
        where T : struct, Enum => value.ToString().ToLowerInvariant();
}
