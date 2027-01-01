using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Notifications;
using Audorix.Ruentis.Application.Sessions;
using Audorix.Ruentis.Domain.Notifications;
using Audorix.Ruentis.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Infrastructure.Notifications;

/// <summary>This server's registration at the push gateway (Phase 126). One row; the key is protected with Data Protection.</summary>
public sealed class PushGatewayRegistration
{
    public int Id { get; set; }

    /// <summary>The gateway it belongs to: another address needs another registration.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>The number the gateway gave this server; empty before that.</summary>
    public string ServerId { get; set; } = string.Empty;

    public string ProtectedKey { get; set; } = string.Empty;

    public DateTimeOffset? RegisteredAtUtc { get; set; }

    public DateTimeOffset? LastSentAtUtc { get; set; }

    /// <summary>Why the last request or notification did not work; null when all is well.</summary>
    public string? Problem { get; set; }

    /// <summary>Nothing is asked of the gateway before this time.</summary>
    public long WaitUntilTicks { get; set; }
}

/// <summary>
/// Notifications for phones through the push gateway (Phase 126, ADR-080). Those to send wait in the database, so an outage of the
/// gateway or a restart loses none, and any server of an installation can send them.
/// </summary>
internal sealed partial class PhoneGateway(
    RuentisDbContext db,
    IDataProtectionProvider protection,
    IHttpClientFactory clients,
    IConversationStore conversations,
    ISessionStore sessions,
    IOptionsMonitor<NotificationSettings> settings,
    TimeProvider time,
    ILogger<PhoneGateway> logger) : IPhoneGateway
{
    public const string HttpClientName = "push-gateway";

    /// <summary>A phone that was off for longer shows the messages when the app is opened.</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>A phone that got the content can ask again for this long, in case the answer was lost.</summary>
    internal static readonly TimeSpan AfterReading = TimeSpan.FromMinutes(10);

    private const int Batch = 100; // the gateway takes no more at once

    // Never rename: the stored key is protected with this purpose.
    private readonly IDataProtector _keys = protection.CreateProtector("Audorix.Ruentis.PushGateway.Key.v1");
    private readonly IDataProtector _contents = protection.CreateProtector("Audorix.Ruentis.PushGateway.Notice.v1");

    private NotificationSettings Settings => settings.CurrentValue;

    /// <summary>Puts a notification in the queue; the caller saves.</summary>
    public void Enqueue(NativePushDevice device, PushPayload payload)
    {
        var content = new PhoneNotice(payload.Title, payload.Body, payload.Url, payload.Tag, payload.Message);
        db.PushedNotices.Add(PushedNotice.Create(device.Id, payload.EntryId, _contents.Protect(JsonSerializer.Serialize(content)), time.GetUtcNow(), payload.Lifetime ?? Lifetime));
    }

    public async Task<PhoneNotice?> ReadAsync(string? id, string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(id) || id.Length > PushedNotice.IdMaxLength || NativePushDevice.HashKey(key) is not { } hash)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var notice = await db.PushedNotices.AsNoTracking().SingleOrDefaultAsync(n => n.Id == id, cancellationToken).ConfigureAwait(false);
        var device = notice is null || notice.ExpiresAtTicks <= now.UtcTicks ? null
            : await db.NativePushDevices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == notice.DeviceId, cancellationToken).ConfigureAwait(false);
        if (device?.KeyHash is not { } expected || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected), Convert.FromHexString(hash))
            || await sessions.FindAsync(device.SessionId, cancellationToken).ConfigureAwait(false) is not { } session
            || session.UserId != device.UserId || !session.IsActive(now)
            || !await MayStillReadAsync(notice!, device.UserId, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        PhoneNotice? content;
        try
        {
            content = JsonSerializer.Deserialize<PhoneNotice>(_contents.Unprotect(notice!.ProtectedContent));
        }
        catch (CryptographicException)
        {
            return null; // the server's keys were replaced since
        }

        var soon = (now + AfterReading).UtcTicks;
        await db.PushedNotices.Where(n => n.Id == id && n.ExpiresAtTicks > soon)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ExpiresAtTicks, soon), cancellationToken).ConfigureAwait(false);
        return content;
    }

    /// <summary>A message deleted since, or in a place the person left since, is not shown any more.</summary>
    private async Task<bool> MayStillReadAsync(PushedNotice notice, Guid userId, CancellationToken cancellationToken)
    {
        if (notice.EntryId is not { } entryId)
        {
            return true;
        }

        var entry = (await conversations.FindEntriesAsync([entryId], cancellationToken).ConfigureAwait(false)).SingleOrDefault();
        return entry is { IsDeleted: false }
            && (await conversations.ListRecipientsAsync(entry.ConversationId, entry.Sequence, cancellationToken).ConfigureAwait(false)).Contains(userId);
    }

    public async Task<PhoneGatewayStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var registration = await db.PushGatewayRegistrations.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var phones = await db.NativePushDevices.AsNoTracking().GroupBy(d => new { d.Platform, HasKey = d.KeyHash != null })
            .Select(g => new { g.Key.Platform, g.Key.HasKey, Count = g.Count() }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PhoneGatewayStatus(
            registration is { ServerId.Length: > 0 } ? registration.ServerId : null, registration?.RegisteredAtUtc, registration?.LastSentAtUtc, registration?.Problem,
            phones.Where(p => p.Platform == NativePushDevice.Android).Sum(p => p.Count), phones.Where(p => p.Platform == NativePushDevice.Ios).Sum(p => p.Count),
            phones.Where(p => !p.HasKey).Sum(p => p.Count));
    }

    public async Task<string?> FindServerIdAsync(CancellationToken cancellationToken) =>
        Settings is { Phones: PhoneDelivery.Gateway, PushEnabled: true }
        && await db.PushGatewayRegistrations.AsNoTracking().Select(r => r.ServerId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { Length: > 0 } id
            ? id : null;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await db.PushedNotices.Where(n => n.ExpiresAtTicks <= now.UtcTicks).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var registration = await db.PushGatewayRegistrations.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (Settings.Phones != PhoneDelivery.Gateway)
        {
            if (registration is not null)
            {
                await LeaveAsync(registration, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (!Settings.PushEnabled || registration?.WaitUntilTicks > now.UtcTicks)
        {
            return;
        }

        if (registration is null || registration.ServerId.Length == 0 || registration.Address != Settings.GatewayAddress || KeyOf(registration) is null)
        {
            registration = await RegisterAsync(registration, cancellationToken).ConfigureAwait(false);
        }

        // A full batch may have more behind it.
        for (var round = 0; registration is not null && round < 20; round++)
        {
            if (!await SendBatchAsync(registration, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }
    }

    private async Task<PushGatewayRegistration?> RegisterAsync(PushGatewayRegistration? registration, CancellationToken cancellationToken)
    {
        if (registration is null)
        {
            registration = new PushGatewayRegistration { Id = 1 };
            db.PushGatewayRegistrations.Add(registration);
        }

        registration.Address = Settings.GatewayAddress;
        registration.ServerId = string.Empty;
        registration.ProtectedKey = string.Empty;
        registration.RegisteredAtUtc = null;
        // Claimed first, so that two servers of one installation do not both register.
        registration.WaitUntilTicks = time.GetUtcNow().AddMinutes(1).UtcTicks;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return null; // another server of this installation is registering
        }

        var answer = await AskAsync(HttpMethod.Post, "/v1/servers", null, null, cancellationToken).ConfigureAwait(false);
        if (answer is { Problem: null, Body: { } body } && Text(body, "serverId") is { Length: > 0 and <= 64 } server && Text(body, "key") is { Length: > 0 and <= 500 } key)
        {
            registration.ServerId = server;
            registration.ProtectedKey = _keys.Protect(key);
            registration.RegisteredAtUtc = time.GetUtcNow();
            registration.Problem = null;
            registration.WaitUntilTicks = 0;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            LogRegistered(logger, registration.Address);
            return registration;
        }

        await WaitAsync(registration, answer with { Problem = answer.Problem ?? "gateway_unreachable" }, cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary>Sends up to 100 waiting notifications; true when there may be more.</summary>
    private async Task<bool> SendBatchAsync(PushGatewayRegistration registration, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var ids = await db.PushedNotices.Where(n => n.NextAttemptTicks > 0 && n.NextAttemptTicks <= now.UtcTicks)
            .OrderBy(n => n.NextAttemptTicks).Take(Batch).Select(n => n.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (ids.Count == 0)
        {
            return false;
        }

        // Each notification is sent by one server of the installation. If that one stops half-way, another takes over later.
        var claim = Guid.NewGuid();
        var again = now.AddMinutes(2).UtcTicks;
        await db.PushedNotices.Where(n => ids.Contains(n.Id) && n.NextAttemptTicks > 0 && n.NextAttemptTicks <= now.UtcTicks)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ClaimedBy, claim).SetProperty(n => n.NextAttemptTicks, again), cancellationToken).ConfigureAwait(false);
        var notices = await db.PushedNotices.Where(n => n.ClaimedBy == claim).OrderBy(n => n.ExpiresAtTicks).ToListAsync(cancellationToken).ConfigureAwait(false);
        var devices = await db.NativePushDevices.Where(d => notices.Select(n => n.DeviceId).Contains(d.Id)).ToDictionaryAsync(d => d.Id, cancellationToken).ConfigureAwait(false);
        notices.RemoveAll(n => !devices.ContainsKey(n.DeviceId)); // signed out a moment ago, which removes the notification too
        if (notices.Count == 0)
        {
            return ids.Count == Batch;
        }

        var body = new
        {
            notifications = notices.Select(n => new
            {
                platform = devices[n.DeviceId].Platform,
                token = devices[n.DeviceId].Token,
                id = n.Id,
                expiresInSeconds = Math.Max(1, (n.ExpiresAtTicks - now.UtcTicks) / TimeSpan.TicksPerSecond),
            }),
        };
        var answer = await AskAsync(HttpMethod.Post, "/v1/notifications", KeyOf(registration), body, cancellationToken).ConfigureAwait(false);
        var outcomes = answer is { Problem: null, Body: { } b } && b.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array
            ? results.EnumerateArray().Select(r => Text(r, "outcome")).ToList() : [];
        if (outcomes.Count != notices.Count)
        {
            answer = answer with { Problem = answer.Problem ?? "gateway_unreachable" };
            if (answer.Problem == "key_invalid")
            {
                // The gateway lost or forgot this server: the next run registers it again.
                registration.ServerId = string.Empty;
                registration.ProtectedKey = string.Empty;
            }

            var until = await WaitAsync(registration, answer, cancellationToken).ConfigureAwait(false);
            notices.ForEach(n => n.Postpone(until));
            await SaveAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        string? problem = null;
        foreach (var (notice, outcome) in notices.Zip(outcomes))
        {
            var device = devices[notice.DeviceId];
            switch (outcome)
            {
                case "delivered":
                    notice.Sent();
                    device.Delivered(time.GetUtcNow());
                    registration.LastSentAtUtc = time.GetUtcNow();
                    break;
                case "gone":
                    db.NativePushDevices.Remove(device); // and with it its notifications
                    break;
                case "failed":
                    if (!notice.Retry(time.GetUtcNow()))
                    {
                        db.PushedNotices.Remove(notice);
                    }

                    break;
                default:
                    problem = outcome is "phone_limit" or "not_available" ? outcome : problem;
                    db.PushedNotices.Remove(notice);
                    break;
            }
        }

        registration.Problem = problem;
        registration.WaitUntilTicks = 0;
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        return ids.Count == Batch;
    }

    /// <summary>Another choice was made: the gateway forgets this server.</summary>
    private async Task LeaveAsync(PushGatewayRegistration registration, CancellationToken cancellationToken)
    {
        if (registration.WaitUntilTicks > time.GetUtcNow().UtcTicks)
        {
            return;
        }

        await db.PushedNotices.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        if (registration.Address == Settings.GatewayAddress && KeyOf(registration) is { } key)
        {
            var answer = await AskAsync(HttpMethod.Delete, "/v1/servers/me", key, null, cancellationToken).ConfigureAwait(false);
            if (answer.Problem is not null and not "key_invalid")
            {
                // Tried again later. A blocked server stays registered.
                await WaitAsync(registration, answer with { Wait = TimeSpan.FromHours(1) }, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        db.PushGatewayRegistrations.Remove(registration);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<DateTimeOffset> WaitAsync(PushGatewayRegistration registration, Answer answer, CancellationToken cancellationToken)
    {
        var until = time.GetUtcNow() + (answer.Wait ?? (answer.Problem is "server_blocked" or "registration_closed" ? TimeSpan.FromHours(1) : TimeSpan.FromSeconds(30)));
        if (registration.Problem != answer.Problem)
        {
            LogProblem(logger, answer.Problem);
        }

        registration.Problem = answer.Problem;
        registration.WaitUntilTicks = until.UtcTicks;
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        return until;
    }

    /// <summary>A phone that signed out in the meantime took its rows with it: what is left is saved.</summary>
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < 10)
            {
                foreach (var entry in ex.Entries)
                {
                    entry.State = EntityState.Detached;
                }
            }
        }
    }

    private string? KeyOf(PushGatewayRegistration registration)
    {
        try
        {
            return registration.ProtectedKey.Length == 0 ? null : _keys.Unprotect(registration.ProtectedKey);
        }
        catch (CryptographicException)
        {
            return null; // the server's keys were replaced: it registers again
        }
    }

    private sealed record Answer(string? Problem, JsonElement? Body, TimeSpan? Wait = null);

    private async Task<Answer> AskAsync(HttpMethod method, string path, string? key, object? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, Settings.GatewayAddress + path) { Content = content is null ? null : JsonContent.Create(content) };
        request.Headers.Authorization = key is null ? null : new AuthenticationHeaderValue("Bearer", key);
        try
        {
            using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
            var json = response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.OrdinalIgnoreCase) == true;
            JsonElement? body = json ? await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false) : null;
            if (response.IsSuccessStatusCode)
            {
                return new Answer(null, body);
            }

            var wait = response.Headers.RetryAfter?.Delta is { } delta ? TimeSpan.FromSeconds(Math.Clamp(delta.TotalSeconds, 1, 3600)) : (TimeSpan?)null;
            var code = body is { } problem ? Text(problem, "code") : null;
            return new Answer(Known.Contains(code) ? code : response.StatusCode == HttpStatusCode.TooManyRequests ? "too_many_notifications" : "gateway_unreachable", body, wait);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException or InvalidOperationException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new Answer("gateway_unreachable", null);
        }
    }

    /// <summary>What an administrator is told about in words.</summary>
    private static readonly HashSet<string?> Known =
        ["key_invalid", "server_blocked", "registration_closed", "too_many_registrations", "too_many_notifications", "daily_limit"];

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered at the push gateway {Address}.")]
    private static partial void LogRegistered(ILogger logger, string address);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The push gateway did not take notifications for phones ({Problem}). They are tried again.")]
    private static partial void LogProblem(ILogger logger, string? problem);
}
