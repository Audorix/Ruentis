using System.Threading.RateLimiting;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Notifications;
using Audorix.Ruentis.Contracts.V1.Notifications;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Notifications;

/// <summary>Notifications (Phase 15): push subscription endpoints (browsers, and phones since Phase 74) and the dispatcher.</summary>
internal static class NotificationSetup
{
    private const string PhoneRateLimitPolicy = "phone-notifications";
    private const string PhoneKeyHeader = "X-Ruentis-Phone-Key";

    /// <summary>For each address. All phones of an office can share one, and a message in a channel wakes them together.</summary>
    private const int PhoneRequestsPerMinute = 3000;

    public static IServiceCollection AddRuentisNotificationDispatch(this IServiceCollection services)
    {
        services.AddHostedService<NotificationDispatchService>();
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(PhoneRateLimitPolicy, context =>
        {
            var address = Application.Common.ClientAddress.Key(context.Connection.RemoteIpAddress) ?? "unknown";
            var counter = context.RequestServices.GetRequiredService<IRateCounter>();
            return RateLimitPartition.Get($"phone|{address}", _ => new ScaleOut.CounterRateLimiter(counter, $"phone:{address}", PhoneRequestsPerMinute, TimeSpan.FromMinutes(1)));
        }));
        return services;
    }

    public static RouteGroupBuilder MapNotificationEndpoints(this RouteGroupBuilder v1)
    {
        var push = v1.MapGroup("/notifications/push").RequireAuthorization().WithTags("Notifications");
        push.MapGet(string.Empty, async (NotificationService notifications, CancellationToken ct) =>
        {
            var key = await notifications.GetPublicKeyAsync(ct);
            return TypedResults.Ok(new PushConfigurationResponse(key is not null, key));
        }).WithSummary("Whether Web Push is available, and the VAPID public key browsers subscribe with.");
        push.MapPost("/subscriptions", async (PushSubscriptionRequest request, HttpContext http, NotificationService notifications, CancellationToken ct) =>
        {
            await notifications.SubscribeAsync(http.User.RequireUserId(), http.User.RequireSessionId(), request.Endpoint, request.Keys?.P256dh, request.Keys?.Auth, ct);
            return TypedResults.NoContent();
        }).WithSummary("Registers this browser for push notifications (the body is PushSubscription.toJSON()). Subscribing again replaces it.");
        push.MapPost("/subscriptions/remove", async (PushUnsubscribeRequest request, HttpContext http, NotificationService notifications, CancellationToken ct) =>
        {
            await notifications.UnsubscribeAsync(http.User.RequireUserId(), request.Endpoint, ct);
            return TypedResults.NoContent();
        }).WithMetadata(new Identity.AllowedWithoutTwoStep()).WithSummary("Stops push notifications to this browser.");

        // Phase 74: phones running the Ruentis app.
        var devices = v1.MapGroup("/notifications/devices").RequireAuthorization().WithTags("Notifications");
        devices.MapGet(string.Empty, async (NotificationService notifications, IPhoneGateway gateway, CancellationToken ct) =>
                TypedResults.Ok(new NativePushConfigurationResponse(notifications.NativePlatforms(), await gateway.FindServerIdAsync(ct))))
            .WithSummary("The phone platforms this server can push to (android, ios).");
        devices.MapPost(string.Empty, async (NativePushDeviceRequest request, HttpContext http, NotificationService notifications, CancellationToken ct) =>
        {
            await notifications.RegisterDeviceAsync(http.User.RequireUserId(), http.User.RequireSessionId(), request.Platform, request.Token, request.Key, ct);
            return TypedResults.NoContent();
        }).WithSummary("Registers this phone for push notifications. Push stops when this sign-in ends.");
        devices.MapPost("/remove", async (NativePushDeviceRequest request, HttpContext http, NotificationService notifications, CancellationToken ct) =>
        {
            await notifications.UnregisterDeviceAsync(http.User.RequireUserId(), request.Platform, request.Token, ct);
            return TypedResults.NoContent();
        }).WithMetadata(new Identity.AllowedWithoutTwoStep()).WithSummary("Stops push notifications to this phone.");

        // Phase 126: asked by the phone itself, which may have no session at hand (an iPhone's helper has none).
        v1.MapGet("/notifications/phone/{id}", async (string id, HttpContext http, IPhoneGateway gateway, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return await gateway.ReadAsync(id, http.Request.Headers[PhoneKeyHeader], ct) is { } notice
                ? Results.Ok(new PhoneNotificationResponse(notice.Title, notice.Body, notice.Url, notice.Tag, notice.Message?.ConversationId, notice.Message?.Sequence,
                    notice.Message?.ThreadRootId, notice.Message?.Unread, notice.Message?.UnreadTotal))
                : Results.NotFound();
        }).AllowAnonymous().RequireRateLimiting(PhoneRateLimitPolicy).WithTags("Notifications").Produces<PhoneNotificationResponse>().Produces(StatusCodes.Status404NotFound)
            .WithSummary("What a notification from the push gateway says. Needs the phone's key in X-Ruentis-Phone-Key, not a session.");
        return v1;
    }
}

/// <summary>
/// Sends notifications (Phase 15): pushes new messages every <c>Notifications:DispatchInterval</c>
/// and looks for unread messages to email once a minute.
/// </summary>
internal sealed class NotificationDispatchService(
    IServiceScopeFactory scopes, IOptions<NotificationSettings> settings, TimeProvider time, ILogger<NotificationDispatchService> logger) : Hosting.QuietBackgroundService
{
    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var lastEmail = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(settings.Value.DispatchInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var emailDue = time.GetUtcNow() - lastEmail >= TimeSpan.FromMinutes(1) || settings.Value.DispatchInterval < TimeSpan.FromSeconds(1);
                await using var scope = scopes.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<NotificationService>().RunAsync(emailDue, stoppingToken).ConfigureAwait(false);
                await scope.ServiceProvider.GetRequiredService<IPhoneGateway>().RunAsync(stoppingToken).ConfigureAwait(false);
                if (emailDue)
                {
                    lastEmail = time.GetUtcNow();
                }

                if (result.Emails > 0)
                {
                    logger.LogInformation("Sent {Count} notification email(s).", result.Emails);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable or not migrated yet: try again on the next tick.
                logger.LogDebug("Notification dispatch skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
