using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Sessions;

/// <summary>Persistence port for server-side sign-in sessions.</summary>
public interface ISessionStore
{
    Task<UserSession?> FindAsync(Guid sessionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserSession>> ListActiveAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    void Add(UserSession session);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Deletes sessions that were revoked or expired before <paramref name="cutoff"/>, and the push
    /// subscriptions of those browsers (Phase 21). Returns how many sessions were deleted.
    /// </summary>
    Task<int> PurgeClosedAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}

/// <summary>
/// Session lifecycle: start on sign-in, validate on every authenticated request, list and revoke.
/// Activity is written at most every <see cref="TouchInterval"/> to avoid a write per request.
/// </summary>
public sealed class SessionService(ISessionStore store, TimeProvider time, IOptions<AccountSettings> settings, SessionCheckCache cache, DeviceService devices)
{
    public static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(5);

    public async Task<UserSession> StartAsync(
        Guid userId, string clientDescription, bool persistent, SessionSignInMethod method, Guid? deviceId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var session = UserSession.Start(Guid.CreateVersion7(now), userId, clientDescription, persistent, now, Lifetime(persistent), method, deviceId);
        store.Add(session);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return session;
    }

    /// <summary>Records that two-step sign-in was switched on or off in this session.</summary>
    public async Task ChangeSignInMethodAsync(Guid sessionId, SessionSignInMethod method, CancellationToken cancellationToken, bool keepPasskey = false)
    {
        if (await store.FindAsync(sessionId, cancellationToken).ConfigureAwait(false) is { } session
            && !(keepPasskey && session.SignInMethod == SessionSignInMethod.Passkey))
        {
            session.ChangeSignInMethod(method);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The device the session was started on; null for sessions from before Phase 157.</summary>
    public async Task<Guid?> FindDeviceAsync(Guid sessionId, CancellationToken cancellationToken) =>
        (await store.FindAsync(sessionId, cancellationToken).ConfigureAwait(false))?.DeviceId;

    /// <summary>True when the session exists, belongs to the user, is not revoked and has not expired.</summary>
    public async Task<bool> ValidateAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken)
    {
        // Phase 23: a session validated moments ago is not read again (see SessionCheckCache).
        if (cache.IsKnownActive(sessionId, userId, TouchInterval))
        {
            return true;
        }

        var session = await store.FindAsync(sessionId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        if (session is null || session.UserId != userId || !session.IsActive(now))
        {
            cache.Forget(sessionId);
            return false;
        }

        if (now - session.LastSeenAtUtc >= TouchInterval)
        {
            session.Touch(now, Lifetime(session.Persistent));
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        cache.Remember(sessionId, userId, session.ExpiresAtUtc, session.LastSeenAtUtc);
        return true;
    }

    public Task<IReadOnlyList<UserSession>> ListActiveAsync(Guid userId, CancellationToken cancellationToken) =>
        store.ListActiveAsync(userId, time.GetUtcNow(), cancellationToken);

    /// <summary>Revokes one of the caller's own sessions. Another user's session is reported as not found.</summary>
    /// <param name="forgetDevice">The person ended it from another device: ask for a code there again.</param>
    public async Task RevokeAsync(Guid userId, Guid sessionId, bool forgetDevice, CancellationToken cancellationToken)
    {
        var session = await store.FindAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || session.UserId != userId)
        {
            throw new ResourceNotFoundException("session_not_found");
        }

        session.Revoke(time.GetUtcNow());
        cache.Forget(sessionId);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (forgetDevice && session.DeviceId is { } deviceId)
        {
            await devices.TryForgetAsync(userId, deviceId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Revokes every active session of the user except <paramref name="keepSessionId"/>, and asks for a
    /// code again on their other devices. Returns the number revoked.
    /// </summary>
    public async Task<int> RevokeAllAsync(Guid userId, Guid? keepSessionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var sessions = await store.ListActiveAsync(userId, now, cancellationToken).ConfigureAwait(false);
        var revoked = 0;
        foreach (var session in sessions.Where(s => s.Id != keepSessionId))
        {
            session.Revoke(now);
            cache.Forget(session.Id);
            revoked++;
        }

        if (revoked > 0)
        {
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var kept = keepSessionId is { } keep ? sessions.FirstOrDefault(s => s.Id == keep)?.DeviceId : null;
        await devices.ForgetAllAsync(userId, kept, cancellationToken).ConfigureAwait(false);
        return revoked;
    }

    public TimeSpan Lifetime(bool persistent) =>
        persistent ? settings.Value.PersistentSessionLifetime : settings.Value.SessionLifetime;
}
