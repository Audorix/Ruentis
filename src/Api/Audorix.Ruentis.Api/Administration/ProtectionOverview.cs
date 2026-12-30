using System.Net;
using Audorix.Ruentis.Api.Hosting;
using Audorix.Ruentis.Api.KeyProtection;
using Audorix.Ruentis.Api.ScaleOut;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Recovery;
using Audorix.Ruentis.Contracts.V1.Administration;
using Audorix.Ruentis.Infrastructure.Email;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Infrastructure.Storage;
using MailKit.Security;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Audorix.Ruentis.Api.Administration;

/// <summary>
/// What is protected and what is not, for administrators (Phase 162). It only says "protected" for what it has seen or
/// what the settings enforce; what Ruentis cannot see, such as disk encryption, is always "check".
/// </summary>
internal sealed class ProtectionOverview(
    IOptions<PublicUrlSettings> address,
    IOptions<NetworkSettings> network,
    IOptions<DatabaseOptions> database,
    IEnumerable<IDatabaseProvider> databases,
    IOptions<EmailOptions> email,
    IOptions<ScaleOutSettings> scaleOut,
    ServerKeyLocation serverKey,
    IAttachmentStorageProviderRegistry storages,
    FileProtectionState files,
    RecoveryService recovery)
{
    public const string Protected = "protected";
    public const string Attention = "attention";
    public const string Check = "check";

    public async Task<ProtectionResponse> GetAsync(CancellationToken cancellationToken)
    {
        var items = new List<ProtectionItemResponse> { Browser(address.Value.BaseUri) };
        if (address.Value.BaseUri.Scheme == Uri.UriSchemeHttps)
        {
            var rule = HttpsOnly.For(address.Value.PublicBaseUrl, network.Value.HttpsOnlyDays);
            if (rule.State != HttpsOnlyState.NotPossible)
            {
                items.Add(HttpsOnlyItem(rule.State, network.Value.HttpsOnlyDays));
            }
        }

        var provider = databases.Single(p => p.Kind == database.Value.ProviderKind);
        items.Add(Database(await provider.InspectConnectionAsync(database.Value.ConnectionString!, cancellationToken).ConfigureAwait(false)));
        items.Add(Email(email.Value));
        if (scaleOut.Value.Enabled)
        {
            items.Add(Redis(ConfigurationOptions.Parse(scaleOut.Value.Redis)));
        }

        items.Add(Secrets(serverKey));
        items.Add(Files(storages.Resolve(null).Name, serverKey.Id is not null, files));
        items.Add(new("disk", Check, provider.Kind == DatabaseProviderKind.Sqlite ? "sqlite_disk" : "postgresql_disk"));
        var status = await recovery.GetAsync(cancellationToken).ConfigureAwait(false);
        items.Add(Backups(status.Database.LastGood, status.Files.LastGood));
        return new ProtectionResponse(items);
    }

    internal static ProtectionItemResponse Browser(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps ? new("browser", Protected, "https")
        : url.IsLoopback || url.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ? new("browser", Check, "http_same_computer")
        : new("browser", Attention, "http");

    internal static ProtectionItemResponse HttpsOnlyItem(HttpsOnlyState state, int days) => state switch
    {
        HttpsOnlyState.On => new("https_only", Protected, "on", Days: days),
        HttpsOnlyState.OtherPort => new("https_only", Check, "other_port"),
        _ => new("https_only", Attention, "off"),
    };

    internal static ProtectionItemResponse Database(DatabaseConnectionProtection connection)
    {
        // In a private network it depends on who else is in it: in a Docker setup nobody is.
        var open = connection.IsNearby ? Check : Attention;
        return connection.Security switch
        {
            DatabaseConnectionSecurity.File => new("database", Protected, "file"),
            DatabaseConnectionSecurity.SameComputer => new("database", Protected, "same_computer"),
            DatabaseConnectionSecurity.FullyChecked => new("database", Protected, "checked"),
            DatabaseConnectionSecurity.AuthorityChecked => new("database", Protected, "authority_checked"),
            DatabaseConnectionSecurity.EncryptedWithoutCheck => new("database", open, "not_checked"),
            DatabaseConnectionSecurity.NotEncrypted => new("database", open, "not_encrypted"),
            _ => new("database", Check, "unknown"),
        };
    }

    internal static ProtectionItemResponse Email(EmailOptions email)
    {
        if (EmailProviders.Normalize(email.Provider) != EmailProviders.Smtp)
        {
            return new("email", Protected, "https");
        }

        var security = Enum.TryParse<SecureSocketOptions>(email.Smtp.Security, ignoreCase: true, out var parsed) ? parsed : SecureSocketOptions.None;
        return security switch
        {
            SecureSocketOptions.StartTls or SecureSocketOptions.SslOnConnect => new("email", Protected, "encrypted"),
            _ when IsLoopback(email.Smtp.Host) => new("email", Protected, "same_computer"),
            // The mail library encrypts from the start on this port.
            SecureSocketOptions.Auto when email.Smtp.Port == 465 => new("email", Protected, "encrypted"),
            SecureSocketOptions.Auto or SecureSocketOptions.StartTlsWhenAvailable => new("email", Check, "when_available"),
            _ => new("email", Attention, "not_encrypted"),
        };
    }

    internal static ProtectionItemResponse Redis(ConfigurationOptions redis) =>
        redis.Ssl ? new("redis", Protected, "encrypted")
        : redis.EndPoints.All(e => IsLoopback(e is DnsEndPoint dns ? dns.Host : (e as IPEndPoint)?.Address.ToString())) ? new("redis", Protected, "same_computer")
        : new("redis", Check, "not_encrypted");

    internal static ProtectionItemResponse Secrets(ServerKeyLocation key) =>
        key.Id is null ? new("secrets", Attention, "no_server_key")
        : key.InDataFolder ? new("secrets", Attention, "key_in_data_folder", ServerKeyId: key.Id)
        : new("secrets", Protected, "server_key", ServerKeyId: key.Id);

    internal static ProtectionItemResponse Files(string storage, bool hasServerKey, FileProtectionState state)
    {
        if (storage != StorageOptions.LocalProvider)
        {
            return state.Service is { } service && service.Provider == storage
                ? service.Encryption == StorageEncryption.On ? new("files", Protected, "service") : new("files", Check, "service_silent")
                : new("files", Check, "service_not_asked");
        }

        return !hasServerKey ? new("files", Attention, "no_server_key")
            : state.LocalComplete switch
            {
                true => new("files", Protected, "server_key"),
                false => new("files", Attention, "not_all"),
                null => new("files", Check, "in_progress"),
            };
    }

    internal static ProtectionItemResponse Backups(Domain.Recovery.RecoveryReport? database, Domain.Recovery.RecoveryReport? files) =>
        database is null && files is null ? new("backups", Check, "none_reported")
        : (database is null || RecoveryService.IsEncrypted(database)) && (files is null || RecoveryService.IsEncrypted(files)) ? new("backups", Protected, "encrypted")
        : new("backups", Check, "not_stated");

    private static bool IsLoopback(string? host) =>
        "localhost".Equals(host, StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
}
