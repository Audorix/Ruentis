using Audorix.Ruentis.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Audorix.Ruentis.Infrastructure.KeyProtection;

/// <summary>Keys in the database need a server key that this process does not have.</summary>
public sealed class ServerKeyMissingException(int count, IReadOnlyList<string> serverKeyIds)
    : Exception($"{count} stored key(s) need the server key {string.Join(", ", serverKeyIds)}, which is not configured.")
{
    public int Count { get; } = count;

    public IReadOnlyList<string> ServerKeyIds { get; } = serverKeyIds;
}

/// <param name="Changed">Rows that were rewritten now.</param>
/// <param name="ServerKeyId">What protects the keys. Null: nothing.</param>
/// <param name="Unprotected">Rows that anyone with the database can read.</param>
public sealed record DataKeyProtection(int Changed, string? ServerKeyId, int Unprotected);

/// <param name="Keys">Rows deleted.</param>
/// <param name="PushReset">Browsers have to subscribe to notifications again.</param>
public sealed record DeletedKeys(int Keys, bool PushReset);

/// <summary>
/// Brings the Data Protection keys in the database in line with the configured server key (Phase 159). It has to run
/// before the keys are used for the first time: Data Protection answers keys it cannot read by quietly making a new
/// one, which signs everyone out.
/// </summary>
public sealed class DataKeyGuard
{
    /// <summary>As Data Protection does: other API servers read new keys within a day, so all know it before it is used.</summary>
    private static readonly TimeSpan Propagation = TimeSpan.FromDays(2);

    private readonly RuentisDbContext _db;
    private readonly ServerKeys _keys;
    private readonly IKeyManager _manager;
    private readonly TimeProvider _time;
    private readonly ILogger<DataKeyGuard> _logger;

    internal DataKeyGuard(RuentisDbContext db, ServerKeys keys, IKeyManager manager, TimeProvider time, ILogger<DataKeyGuard> logger) =>
        (_db, _keys, _manager, _time, _logger) = (db, keys, manager, time, logger);

    private bool IsSqlite => _db.Database.ProviderName?.EndsWith("Sqlite", StringComparison.Ordinal) == true;

    /// <summary>Protects what is not protected yet, and moves what still has the previous server key.</summary>
    /// <exception cref="ServerKeyMissingException">Nothing was changed.</exception>
    public async Task<DataKeyProtection> ApplyAsync(CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(cancellationToken).ConfigureAwait(false);
        var unreadable = rows.Where(r => r.Key.State == StoredKeyState.Unreadable).ToList();
        if (unreadable.Count > 0)
        {
            throw new ServerKeyMissingException(unreadable.Count, unreadable.Select(r => r.Key.ServerKeyId ?? "?").Distinct().ToList());
        }

        var target = _keys.Current;
        var plain = rows.Where(r => r.Key.State == StoredKeyState.Plain).ToList();
        var other = rows.Where(r => r.Key.State == StoredKeyState.Protected && r.Key.ServerKeyId != target?.Id).ToList();
        // Without a server key there is only something to do when the protection is taken off.
        var changes = target is null ? other : [.. plain, .. other];
        if (changes.Count == 0)
        {
            return new DataKeyProtection(0, target?.Id, target is null ? plain.Count : 0);
        }

        var changed = 0;
        await _db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsSqlite)
            {
                // Overwrites the old text in the file instead of only marking its place as free.
                await _db.Database.ExecuteSqlRawAsync("PRAGMA secure_delete = ON", cancellationToken).ConfigureAwait(false);
            }

            var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                foreach (var row in changes)
                {
                    // Another API server may be doing the same: only what is still as it was read.
                    var (id, before, after) = (row.Id, row.Xml, row.Key.Rewrite(target));
                    changed += await _db.DataProtectionKeys.Where(k => k.Id == id && k.Xml == before)
                        .ExecuteUpdateAsync(s => s.SetProperty(k => k.Xml, after), cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            await RemoveOldCopiesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await _db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        if (target is not null && changed > 0)
        {
            // The old keys may be known from an earlier backup. What is protected from then on uses a new one.
            var activation = _time.GetUtcNow() + Propagation;
            _manager.CreateNewKey(activation, activation.AddDays(90));
        }

        return new DataKeyProtection(changed, target?.Id, target is null ? plain.Count + changed : 0);
    }

    /// <summary>How many keys cannot be read here.</summary>
    public async Task<int> CountUnreadableAsync(CancellationToken cancellationToken) =>
        (await ReadAsync(cancellationToken).ConfigureAwait(false)).Count(r => r.Key.State == StoredKeyState.Unreadable);

    /// <summary>
    /// For a server key that is lost for good. Everyone has to sign in again and what the keys protected has to be
    /// entered again. The key pair for notifications in browsers cannot be entered, so it is made anew.
    /// </summary>
    public async Task<DeletedKeys> DeleteUnreadableAsync(CancellationToken cancellationToken)
    {
        var ids = (await ReadAsync(cancellationToken).ConfigureAwait(false)).Where(r => r.Key.State == StoredKeyState.Unreadable).Select(r => r.Id).ToList();
        if (ids.Count == 0)
        {
            return new DeletedKeys(0, false);
        }

        var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            var deleted = await _db.DataProtectionKeys.Where(k => ids.Contains(k.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            var left = (await _db.DataProtectionKeys.Select(k => k.FriendlyName).ToListAsync(cancellationToken).ConfigureAwait(false)).Select(ProtectedValue.KeyOfName).ToHashSet();
            var push = await _db.WebPushKeys.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            var pushLost = push is not null && (ProtectedValue.KeyOf(push.ProtectedPrivateKey) is not { } key || !left.Contains(key));
            if (pushLost)
            {
                await _db.WebPushKeys.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                await _db.PushSubscriptions.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new DeletedKeys(deleted, pushLost);
        }
    }

    private async Task<List<(int Id, string? Xml, StoredKey Key)>> ReadAsync(CancellationToken cancellationToken) =>
        (await _db.DataProtectionKeys.AsNoTracking().OrderBy(k => k.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(k => (k.Id, k.Xml, StoredKey.Read(k.Xml, _keys))).ToList();

    /// <summary>A database keeps the text of a changed row for a while. A copy of its files would still show it.</summary>
    private async Task RemoveOldCopiesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _db.Database.ExecuteSqlRawAsync(
                IsSqlite ? "PRAGMA wal_checkpoint(TRUNCATE)" : "VACUUM (FULL) data_protection_keys", cancellationToken).ConfigureAwait(false);
        }
        catch (System.Data.Common.DbException ex)
        {
            _logger.LogWarning("The keys are changed, but the database may keep their former text in its files for a while ({ExceptionType}).", ex.GetType().Name);
        }
    }
}
