using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>
/// A database provider adapter. Each implementation lives in its own persistence project
/// together with its migrations and model snapshot.
/// </summary>
public interface IDatabaseProvider
{
    DatabaseProviderKind Kind { get; }

    /// <summary>
    /// Returns validation errors for a connection string. Messages must never echo the
    /// connection string or any part that may contain credentials.
    /// </summary>
    IReadOnlyList<string> ValidateConnectionString(string connectionString);

    /// <summary>Configures EF Core for this provider, including its migrations assembly.</summary>
    void Configure(DbContextOptionsBuilder builder, string connectionString);

    /// <summary>Builds a connection string from the structured values the setup wizard collects.</summary>
    string BuildConnectionString(DatabaseConnectionParameters parameters);

    /// <summary>
    /// Opens a short-lived connection to check the server, credentials and database. Never throws
    /// for connection problems and never reports provider messages, which can contain host details.
    /// </summary>
    Task<DatabaseProbeResult> ProbeAsync(string connectionString, CancellationToken cancellationToken);

    /// <summary>How the connection in use is protected (Phase 162). Never throws for connection problems.</summary>
    Task<DatabaseConnectionProtection> InspectConnectionAsync(string connectionString, CancellationToken cancellationToken);
}

/// <param name="IsNearby">The database server has a private network address, as in a Docker or company network.</param>
public sealed record DatabaseConnectionProtection(DatabaseConnectionSecurity Security, bool IsNearby = false);

public enum DatabaseConnectionSecurity
{
    /// <summary>The database could not be asked.</summary>
    Unknown,

    /// <summary>The database is a file on this server.</summary>
    File,

    /// <summary>The connection does not leave this computer.</summary>
    SameComputer,

    NotEncrypted,

    /// <summary>Encrypted, but another server could pose as the database.</summary>
    EncryptedWithoutCheck,

    /// <summary>Encrypted, and the certificate is checked, but not whether it was issued for this server name.</summary>
    AuthorityChecked,

    /// <summary>Encrypted, and the certificate and the server name are checked.</summary>
    FullyChecked,
}

/// <param name="Path">SQLite file path, absolute or relative to the host content root.</param>
/// <param name="SslMode">PostgreSQL SSL mode: <c>Disable</c>, <c>Prefer</c>, <c>Require</c> or <c>VerifyFull</c>.</param>
/// <param name="RootCertificate">Certificate file (PEM) of the authority that issued the PostgreSQL server's certificate.</param>
public sealed record DatabaseConnectionParameters(
    string? Path = null,
    string? Host = null,
    int? Port = null,
    string? Database = null,
    string? Username = null,
    string? Password = null,
    string? SslMode = null,
    string? RootCertificate = null);

public enum DatabaseProbeResult
{
    /// <summary>The database exists and accepted the connection.</summary>
    Connected,

    /// <summary>The server and credentials work, but the database does not exist yet (migrations create it).</summary>
    DatabaseMissing,

    AuthenticationFailed,

    Unreachable,

    /// <summary>The certificate of the database server is not trusted or belongs to another name.</summary>
    CertificateRejected,

    /// <summary>Encryption is required and the database server does not offer it.</summary>
    EncryptionUnavailable,

    Failed,
}
