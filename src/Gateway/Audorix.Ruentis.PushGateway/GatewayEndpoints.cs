using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Notifications;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.PushGateway;

internal sealed record RegisteredServer(string ServerId, string Key);

internal sealed record ServerView(string ServerId, DateTimeOffset CreatedAtUtc, IReadOnlyList<string> Platforms, int Phones, int? PhoneLimit, int SentToday, int SentPerDay);

/// <param name="Id">What the phone asks its own server for. Chosen by the server; it should say nothing by itself.</param>
/// <param name="ExpiresInSeconds">After this time the notification is of no use any more. 0 tries once.</param>
internal sealed record GatewayNotification(string? Platform, string? Token, string? Id, int? ExpiresInSeconds);

internal sealed record SendRequest(IReadOnlyList<GatewayNotification?>? Notifications);

internal sealed record SendResult(string Outcome);

/// <param name="Results">In the order of the request.</param>
internal sealed record SendResponse(IReadOnlyList<SendResult> Results);

/// <summary>The interface of the push gateway (docs/push-gateway.md).</summary>
internal static partial class GatewayEndpoints
{
    /// <summary>Notifications in one request.</summary>
    public const int MaxBatch = 100;

    /// <summary>Google and Apple keep a notification for at most four weeks.</summary>
    private const int MaxExpiry = 28 * 24 * 60 * 60;
    private const int AtOnce = 10;

    [GeneratedRegex("^[A-Za-z0-9_-]{8,64}$")]
    private static partial Regex NotificationId();

    public static void MapGateway(this WebApplication app)
    {
        app.MapGet("/health", (GatewayStore store) =>
        {
            store.Check();
            return Results.Ok(new { status = "ok" });
        });
        app.MapPost("/v1/servers", Register);
        app.MapGet("/v1/servers/me", (HttpContext http, GatewayStore store, GatewaySender sender, IOptionsMonitor<GatewaySettings> settings) =>
            WithServer(http, store, server => Results.Ok(View(server, store, sender, settings.CurrentValue))));
        app.MapPost("/v1/servers/me/key", (HttpContext http, GatewayStore store) => WithServer(http, store, server =>
        {
            var key = GatewayKeys.Create(server.Id);
            store.ChangeKey(server.Id, GatewayKeys.Hash(key));
            return Results.Ok(new RegisteredServer(server.Id.ToString("N"), key));
        }));
        app.MapDelete("/v1/servers/me", (HttpContext http, GatewayStore store) => WithServer(http, store, server =>
        {
            store.Remove(server.Id);
            return Results.NoContent();
        }));
        app.MapPost("/v1/notifications", SendAsync);
    }

    private static IResult Register(HttpContext http, GatewayStore store, GatewayLimiter limiter, IOptionsMonitor<GatewaySettings> settings)
    {
        var options = settings.CurrentValue;
        if (!options.AllowRegistration)
        {
            return Error(StatusCodes.Status403Forbidden, "registration_closed", "The push gateway takes no new servers now.");
        }

        if (!limiter.TryTake($"new:{ClientAddress.Key(http.Connection.RemoteIpAddress)}", 1, options.RegistrationsPerAddressPerDay, TimeSpan.FromDays(1)))
        {
            return Error(StatusCodes.Status429TooManyRequests, "too_many_registrations", "Too many servers registered from this address today.");
        }

        var id = Guid.NewGuid();
        var key = GatewayKeys.Create(id);
        store.Add(id, GatewayKeys.Hash(key));
        return Results.Json(new RegisteredServer(id.ToString("N"), key), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> SendAsync(HttpContext http, SendRequest request, GatewayStore store, GatewaySender sender, GatewayLimiter limiter,
        IOptionsMonitor<GatewaySettings> settings, TimeProvider time, CancellationToken cancellationToken)
    {
        if (Authenticate(http, store, out var server) is { } refused)
        {
            return refused;
        }

        var options = settings.CurrentValue;
        if (request.Notifications is not { Count: > 0 and <= MaxBatch } notifications)
        {
            return Error(StatusCodes.Status400BadRequest, "notifications_invalid", $"Send 1 to {MaxBatch} notifications.");
        }

        var (phones, sentToday) = store.Figures(server!.Id);
        if (sentToday + notifications.Count > options.NotificationsPerDay)
        {
            var now = time.GetUtcNow();
            return Busy(http, "daily_limit", "This server sent too many notifications today.", now.UtcDateTime.Date.AddDays(1) - now.UtcDateTime);
        }

        if (!limiter.TryTake($"send:{server.Id:N}", notifications.Count, options.NotificationsPerMinute, TimeSpan.FromMinutes(1)))
        {
            return Busy(http, "too_many_notifications", "This server sends too many notifications in a minute.", TimeSpan.FromMinutes(1));
        }

        var outcomes = new string?[notifications.Count];
        var parts = notifications.Select(Read).ToList();
        var hashes = parts.Select(p => p is null ? [] : GatewayKeys.Hash(p.Token)).ToList();
        var limit = LimitOf(server, options);
        var known = limit is null ? null : store.Known(server.Id, hashes);
        var fresh = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
        {
            outcomes[i] = parts[i] is not { } part ? GatewayOutcomes.Invalid
                : !sender.Supports(part.Apple) ? GatewayOutcomes.NotAvailable
                : known is not null && !known[i] && !fresh.Contains(part.Token) && phones + fresh.Count >= limit ? GatewayOutcomes.PhoneLimit
                : !limiter.TryTake($"phone:{Convert.ToHexString(hashes[i])}", 1, options.NotificationsPerPhonePerMinute, TimeSpan.FromMinutes(1)) ? GatewayOutcomes.TooMany
                : null;
            if (outcomes[i] is null && known is not null && !known[i])
            {
                fresh.Add(parts[i]!.Token);
            }
        }

        // Finished even when the server hangs up: the figures would be wrong otherwise, and the phones got them anyway.
        await Parallel.ForEachAsync(Enumerable.Range(0, parts.Count).Where(i => outcomes[i] is null), new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = CancellationToken.None },
            async (i, _) => outcomes[i] = await sender.SendAsync(parts[i]!.Apple, parts[i]!.Token, server.Id, parts[i]!.Id, parts[i]!.Lifetime, CancellationToken.None).ConfigureAwait(false))
            .ConfigureAwait(false);
        store.Record(server.Id, [.. outcomes.Select((outcome, i) => new PhoneResult(hashes[i], outcome!))]);
        return Results.Ok(new SendResponse([.. outcomes.Select(outcome => new SendResult(outcome!))]));
    }

    private sealed record Part(bool Apple, string Token, string Id, TimeSpan? Lifetime);

    /// <summary>One bad entry must not keep the other phones waiting, so it is only marked.</summary>
    private static Part? Read(GatewayNotification? notification)
    {
        if (notification?.Id is not { } id || !NotificationId().IsMatch(id) || notification.ExpiresInSeconds is < 0 or > MaxExpiry)
        {
            return null;
        }

        try
        {
            var platform = NativePushDevice.NormalizePlatform(notification.Platform);
            return new Part(platform == NativePushDevice.Ios, NativePushDevice.ValidToken(platform, notification.Token), id,
                notification.ExpiresInSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null);
        }
        catch (DomainRuleException)
        {
            return null;
        }
    }

    private static int? LimitOf(GatewayServer server, GatewaySettings settings) =>
        server.PhoneLimit is { } own ? own == GatewayStore.Unlimited ? null : own : settings.PhoneLimit;

    private static ServerView View(GatewayServer server, GatewayStore store, GatewaySender sender, GatewaySettings settings)
    {
        var (phones, sentToday) = store.Figures(server.Id);
        List<string> platforms = [];
        if (sender.Supports(apple: false))
        {
            platforms.Add(NativePushDevice.Android);
        }

        if (sender.Supports(apple: true))
        {
            platforms.Add(NativePushDevice.Ios);
        }

        return new ServerView(server.Id.ToString("N"), server.CreatedAtUtc, platforms, phones, LimitOf(server, settings), sentToday, settings.NotificationsPerDay);
    }

    private static IResult WithServer(HttpContext http, GatewayStore store, Func<GatewayServer, IResult> answer) =>
        Authenticate(http, store, out var server) ?? answer(server!);

    /// <summary>Null when the key is right; otherwise the answer.</summary>
    private static IResult? Authenticate(HttpContext http, GatewayStore store, out GatewayServer? server)
    {
        server = null;
        http.Response.Headers.CacheControl = "no-store";
        var key = AuthenticationHeaderValue.TryParse(http.Request.Headers.Authorization, out var header) && string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            ? header.Parameter : null;
        if (GatewayKeys.ServerOf(key) is not { } id || store.Find(id) is not { } found || !GatewayKeys.Matches(key!, found.KeyHash))
        {
            http.Response.Headers.WWWAuthenticate = "Bearer";
            return Error(StatusCodes.Status401Unauthorized, "key_invalid", "The key is not valid.");
        }

        if (found.Blocked)
        {
            return Error(StatusCodes.Status403Forbidden, "server_blocked", "This server may not use the push gateway.");
        }

        server = found;
        return null;
    }

    private static IResult Busy(HttpContext http, string code, string title, TimeSpan wait)
    {
        http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Error(StatusCodes.Status429TooManyRequests, code, title);
    }

    private static IResult Error(int status, string code, string title) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
