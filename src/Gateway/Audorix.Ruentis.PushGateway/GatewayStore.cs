using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Audorix.Ruentis.PushGateway;

/// <param name="PhoneLimit">Null follows the setting; <see cref="GatewayStore.Unlimited"/> has none.</param>
internal sealed record GatewayServer(Guid Id, byte[] KeyHash, DateTimeOffset CreatedAtUtc, DateOnly? LastUsedOn, bool Blocked, int? PhoneLimit);

internal sealed record GatewayServerFigures(GatewayServer Server, int Phones, int SentToday);

/// <summary>How a notification for one phone ended, for the figures and the count of phones.</summary>
internal sealed record PhoneResult(byte[] TokenHash, string Outcome);

/// <summary>
/// The gateway's few rows: servers, a fingerprint of each phone's token, and figures for each day. No token, address, name,
/// text or id of a message is ever written here.
/// </summary>
internal sealed class GatewayStore(string path, TimeProvider time)
{
    public const int Unlimited = -1;

    /// <summary>A phone counts while it got a notification in this many days.</summary>
    public const int PhoneDays = 30;

    private const int FigureDays = 90;
    private const int UnusedServerDays = 365;
    private const int NeverUsedServerDays = 30;
    private const int SchemaVersion = 1;

    private readonly string _connection = new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 15, ForeignKeys = true }.ToString();

    private int Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).DayNumber;

    public void Prepare()
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
        }

        using var connection = Open();
        Run(connection, null, "PRAGMA journal_mode = WAL");
        using var transaction = connection.BeginTransaction();
        var version = Number(connection, transaction, "PRAGMA user_version");
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException($"The database {path} was written by a newer version of the push gateway.");
        }

        if (version < 1)
        {
            Run(connection, transaction, """
                CREATE TABLE servers (
                    id TEXT NOT NULL PRIMARY KEY, key_hash BLOB NOT NULL, created_at INTEGER NOT NULL, last_used_on INTEGER NULL,
                    blocked INTEGER NOT NULL DEFAULT 0, phone_limit INTEGER NULL) WITHOUT ROWID;
                CREATE TABLE phones (
                    server_id TEXT NOT NULL REFERENCES servers (id) ON DELETE CASCADE, token_hash BLOB NOT NULL, last_used_on INTEGER NOT NULL,
                    PRIMARY KEY (server_id, token_hash)) WITHOUT ROWID;
                CREATE INDEX phones_last_used ON phones (last_used_on);
                CREATE TABLE days (
                    server_id TEXT NOT NULL REFERENCES servers (id) ON DELETE CASCADE, day INTEGER NOT NULL,
                    sent INTEGER NOT NULL, delivered INTEGER NOT NULL, gone INTEGER NOT NULL, failed INTEGER NOT NULL,
                    PRIMARY KEY (server_id, day)) WITHOUT ROWID;
                CREATE INDEX days_day ON days (day);
                PRAGMA user_version = 1;
                """);
        }

        transaction.Commit();
    }

    public void Check()
    {
        using var connection = Open();
        Number(connection, null, "SELECT COUNT(*) FROM (SELECT 1 FROM servers LIMIT 1)");
    }

    public void Add(Guid id, byte[] keyHash)
    {
        using var connection = Open();
        Run(connection, null, "INSERT INTO servers (id, key_hash, created_at) VALUES ($id, $hash, $now)",
            ("$id", Id(id)), ("$hash", keyHash), ("$now", time.GetUtcNow().ToUnixTimeSeconds()));
    }

    public GatewayServer? Find(Guid id)
    {
        using var connection = Open();
        using var command = Command(connection, null, "SELECT id, key_hash, created_at, last_used_on, blocked, phone_limit FROM servers WHERE id = $id", ("$id", Id(id)));
        using var reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    public IReadOnlyList<GatewayServerFigures> List()
    {
        using var connection = Open();
        using var command = Command(connection, null, $"""
            SELECT id, key_hash, created_at, last_used_on, blocked, phone_limit,
                   (SELECT COUNT(*) FROM phones p WHERE p.server_id = s.id AND p.last_used_on > $since),
                   COALESCE((SELECT d.sent FROM days d WHERE d.server_id = s.id AND d.day = $today), 0)
            FROM servers s ORDER BY created_at, id
            """, ("$since", Today - PhoneDays), ("$today", Today));
        using var reader = command.ExecuteReader();
        var servers = new List<GatewayServerFigures>();
        while (reader.Read())
        {
            servers.Add(new GatewayServerFigures(Read(reader), reader.GetInt32(6), reader.GetInt32(7)));
        }

        return servers;
    }

    public (int Phones, int SentToday) Figures(Guid id)
    {
        using var connection = Open();
        return (Number(connection, null, "SELECT COUNT(*) FROM phones WHERE server_id = $id AND last_used_on > $since", ("$id", Id(id)), ("$since", Today - PhoneDays)),
            Number(connection, null, "SELECT COALESCE(SUM(sent), 0) FROM days WHERE server_id = $id AND day = $today", ("$id", Id(id)), ("$today", Today)));
    }

    /// <summary>Which of these phones the server already counts.</summary>
    public IReadOnlyList<bool> Known(Guid id, IReadOnlyList<byte[]> tokenHashes)
    {
        using var connection = Open();
        using var command = Command(connection, null, "SELECT COUNT(*) FROM phones WHERE server_id = $id AND token_hash = $hash AND last_used_on > $since",
            ("$id", Id(id)), ("$hash", Array.Empty<byte>()), ("$since", Today - PhoneDays));
        return [.. tokenHashes.Select(hash =>
        {
            command.Parameters["$hash"].Value = hash;
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        })];
    }

    /// <summary>
    /// Adds up what was sent. A phone counts from its first notification that Google or Apple took, so that invented tokens
    /// fill nothing, and no longer when they say that it is gone.
    /// </summary>
    public void Record(Guid id, IReadOnlyList<PhoneResult> results)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        if (Run(connection, transaction, "UPDATE servers SET last_used_on = $today WHERE id = $id", ("$today", Today), ("$id", Id(id))) == 0)
        {
            return; // Removed itself meanwhile.
        }

        foreach (var result in results)
        {
            if (result.Outcome == GatewayOutcomes.Delivered)
            {
                Run(connection, transaction, "INSERT INTO phones (server_id, token_hash, last_used_on) VALUES ($id, $hash, $today) ON CONFLICT DO UPDATE SET last_used_on = $today",
                    ("$id", Id(id)), ("$hash", result.TokenHash), ("$today", Today));
            }
            else if (result.Outcome == GatewayOutcomes.Gone)
            {
                Run(connection, transaction, "DELETE FROM phones WHERE server_id = $id AND token_hash = $hash", ("$id", Id(id)), ("$hash", result.TokenHash));
            }
        }

        int Count(string outcome) => results.Count(r => r.Outcome == outcome);
        Run(connection, transaction, """
            INSERT INTO days (server_id, day, sent, delivered, gone, failed) VALUES ($id, $today, $sent, $delivered, $gone, $failed)
            ON CONFLICT DO UPDATE SET sent = sent + $sent, delivered = delivered + $delivered, gone = gone + $gone, failed = failed + $failed
            """, ("$id", Id(id)), ("$today", Today), ("$sent", results.Count), ("$delivered", Count(GatewayOutcomes.Delivered)),
            ("$gone", Count(GatewayOutcomes.Gone)), ("$failed", Count(GatewayOutcomes.Failed)));
        transaction.Commit();
    }

    public bool ChangeKey(Guid id, byte[] keyHash) => Change("UPDATE servers SET key_hash = $value WHERE id = $id", id, keyHash);

    public bool Block(Guid id, bool blocked) => Change("UPDATE servers SET blocked = $value WHERE id = $id", id, blocked ? 1 : 0);

    public bool Limit(Guid id, int? phones) => Change("UPDATE servers SET phone_limit = $value WHERE id = $id", id, phones ?? (object)DBNull.Value);

    public bool Remove(Guid id)
    {
        using var connection = Open();
        return Run(connection, null, "DELETE FROM servers WHERE id = $id", ("$id", Id(id))) > 0;
    }

    /// <summary>Forgets phones and figures after 90 days, and servers nobody uses. Blocked ones stay, or blocking would end by itself.</summary>
    public void Clean()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        Run(connection, transaction, "DELETE FROM phones WHERE last_used_on <= $day", ("$day", Today - FigureDays));
        Run(connection, transaction, "DELETE FROM days WHERE day <= $day", ("$day", Today - FigureDays));
        Run(connection, transaction, "DELETE FROM servers WHERE blocked = 0 AND (last_used_on <= $unused OR (last_used_on IS NULL AND created_at <= $never))",
            ("$unused", Today - UnusedServerDays), ("$never", time.GetUtcNow().AddDays(-NeverUsedServerDays).ToUnixTimeSeconds()));
        transaction.Commit();
    }

    private bool Change(string sql, Guid id, object value)
    {
        using var connection = Open();
        return Run(connection, null, sql, ("$id", Id(id)), ("$value", value)) > 0;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connection);
        connection.Open();
        return connection;
    }

    private static string Id(Guid id) => id.ToString("N");

    private static GatewayServer Read(SqliteDataReader reader) => new(
        Guid.ParseExact(reader.GetString(0), "N"), reader.GetFieldValue<byte[]>(1), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(2)),
        reader.IsDBNull(3) ? null : DateOnly.FromDayNumber(reader.GetInt32(3)), reader.GetInt32(4) != 0, reader.IsDBNull(5) ? null : reader.GetInt32(5));

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object Value)[] values)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // Every text is written in this file; values are parameters.
        command.CommandText = sql;
#pragma warning restore CA2100
        foreach (var (name, value) in values)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    private static int Run(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object Value)[] values)
    {
        using var command = Command(connection, transaction, sql, values);
        return command.ExecuteNonQuery();
    }

    private static int Number(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object Value)[] values)
    {
        using var command = Command(connection, transaction, sql, values);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
