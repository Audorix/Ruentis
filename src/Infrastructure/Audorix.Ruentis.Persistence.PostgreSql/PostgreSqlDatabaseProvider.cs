using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Audorix.Ruentis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Audorix.Ruentis.Persistence.PostgreSql;

/// <summary>PostgreSQL adapter: the production-oriented database profile.</summary>
public sealed class PostgreSqlDatabaseProvider : IDatabaseProvider
{
    public DatabaseProviderKind Kind => DatabaseProviderKind.PostgreSql;

    public IReadOnlyList<string> ValidateConnectionString(string connectionString)
    {
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            // The parser's message can quote the offending fragment; do not surface it.
            return ["Database:ConnectionString is not a valid PostgreSQL connection string."];
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(builder.Host))
        {
            errors.Add("Database:ConnectionString must specify a PostgreSQL 'Host'.");
        }

        if (string.IsNullOrWhiteSpace(builder.Database))
        {
            errors.Add("Database:ConnectionString must specify a PostgreSQL 'Database'.");
        }

        // Otherwise every connection fails later with an error that does not name the file.
        if (!string.IsNullOrWhiteSpace(builder.RootCertificate) && !File.Exists(builder.RootCertificate))
        {
            errors.Add("Database:ConnectionString names a 'Root Certificate' file that does not exist or cannot be read.");
        }

        return errors;
    }

    public void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsAssembly(typeof(PostgreSqlDatabaseProvider).Assembly.GetName().Name));
    }

    public string BuildConnectionString(DatabaseConnectionParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = parameters.Host?.Trim(),
            Port = parameters.Port ?? NpgsqlConnection.DefaultPort,
            Database = parameters.Database?.Trim(),
            Username = parameters.Username?.Trim(),
            SslMode = Enum.TryParse<SslMode>(parameters.SslMode, ignoreCase: true, out var ssl) ? ssl : SslMode.Prefer,
        };
        if (!string.IsNullOrEmpty(parameters.Password))
        {
            builder.Password = parameters.Password;
        }

        if (!string.IsNullOrWhiteSpace(parameters.RootCertificate))
        {
            builder.RootCertificate = parameters.RootCertificate.Trim();
        }

        return builder.ConnectionString;
    }

    public async Task<DatabaseProbeResult> ProbeAsync(string connectionString, CancellationToken cancellationToken)
    {
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, Timeout = 5 };
        }
        catch (ArgumentException)
        {
            return DatabaseProbeResult.Failed;
        }

        var target = await TryOpenAsync(builder.ConnectionString, cancellationToken).ConfigureAwait(false);
        if (target != DatabaseProbeResult.DatabaseMissing)
        {
            return target;
        }

        // The server answered "database does not exist": confirm the credentials against the
        // maintenance database, because migrations will create the target database.
        builder.Database = "postgres";
        var maintenance = await TryOpenAsync(builder.ConnectionString, cancellationToken).ConfigureAwait(false);
        return maintenance == DatabaseProbeResult.Connected ? DatabaseProbeResult.DatabaseMissing : maintenance;
    }

    public async Task<DatabaseConnectionProtection> InspectConnectionAsync(string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            var addresses = await ResolveAsync(builder.Host!, cancellationToken).ConfigureAwait(false);
            var nearby = addresses.All(IsPrivate);
            if (builder.SslMode is SslMode.VerifyFull or SslMode.VerifyCA)
            {
                return new(builder.SslMode == SslMode.VerifyFull ? DatabaseConnectionSecurity.FullyChecked : DatabaseConnectionSecurity.AuthorityChecked, nearby);
            }

            if (addresses.All(IPAddress.IsLoopback))
            {
                return new(DatabaseConnectionSecurity.SameComputer);
            }

            return new(builder.SslMode switch
            {
                SslMode.Require => DatabaseConnectionSecurity.EncryptedWithoutCheck,
                SslMode.Prefer => await IsEncryptionOfferedAsync(builder, cancellationToken).ConfigureAwait(false),
                _ => DatabaseConnectionSecurity.NotEncrypted,
            }, nearby);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return new(DatabaseConnectionSecurity.Unknown);
        }
    }

    /// <summary>
    /// "Prefer" encrypts when the server offers it. Asking the server about the present connection would be easier, but
    /// behind a connection pooler it describes the pooler's connection.
    /// </summary>
    private static async Task<DatabaseConnectionSecurity> IsEncryptionOfferedAsync(NpgsqlConnectionStringBuilder builder, CancellationToken cancellationToken)
    {
        builder.SslMode = SslMode.Require;
        builder.Pooling = false;
        builder.Timeout = 5;
        return await TryOpenAsync(builder.ConnectionString, cancellationToken).ConfigureAwait(false) switch
        {
            DatabaseProbeResult.Connected => DatabaseConnectionSecurity.EncryptedWithoutCheck,
            DatabaseProbeResult.EncryptionUnavailable => DatabaseConnectionSecurity.NotEncrypted,
            _ => DatabaseConnectionSecurity.Unknown,
        };
    }

    /// <summary>Several servers are separated by commas, each with an optional port. A path is a Unix socket.</summary>
    private static async Task<List<IPAddress>> ResolveAsync(string hosts, CancellationToken cancellationToken)
    {
        var addresses = new List<IPAddress>();
        foreach (var host in hosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (host[0] is '/' or '@')
            {
                addresses.Add(IPAddress.Loopback);
            }
            else
            {
                var name = IPAddress.TryParse(host, out _) || host.IndexOf(':', StringComparison.Ordinal) is not (> 0 and var port) ? host : host[..port];
                addresses.AddRange(await Dns.GetHostAddressesAsync(name, cancellationToken).ConfigureAwait(false));
            }
        }

        return addresses;
    }

    internal static bool IsPrivate(IPAddress address)
    {
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return ip.IsIPv6UniqueLocal || ip.IsIPv6LinkLocal;
        }

        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private static async Task<DatabaseProbeResult> TryOpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return DatabaseProbeResult.Connected;
        }
        catch (PostgresException ex)
        {
            return ex.SqlState switch
            {
                PostgresErrorCodes.InvalidCatalogName => DatabaseProbeResult.DatabaseMissing,
                PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification => DatabaseProbeResult.AuthenticationFailed,
                _ => DatabaseProbeResult.Failed,
            };
        }
        catch (Exception ex) when (Causes(ex).Any(e => e is AuthenticationException))
        {
            return DatabaseProbeResult.CertificateRejected;
        }
        catch (NpgsqlException ex)
        {
            // The driver has no code for a server that answers "no encryption here". Unlike network problems it has no cause.
            return ex.InnerException is null && new NpgsqlConnectionStringBuilder(connectionString).SslMode >= SslMode.Require
                ? DatabaseProbeResult.EncryptionUnavailable
                : DatabaseProbeResult.Unreachable;
        }
        catch (Exception ex) when (ex is TimeoutException or System.Net.Sockets.SocketException or ArgumentException)
        {
            return DatabaseProbeResult.Unreachable;
        }
    }

    private static IEnumerable<Exception> Causes(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }
}
