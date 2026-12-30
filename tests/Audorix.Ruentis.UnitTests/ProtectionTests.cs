using System.Net;
using Audorix.Ruentis.Api.Administration;
using Audorix.Ruentis.Api.Hosting;
using Audorix.Ruentis.Api.KeyProtection;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Domain.Recovery;
using Audorix.Ruentis.Infrastructure.Email;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Persistence.PostgreSql;
using StackExchange.Redis;

namespace Audorix.Ruentis.UnitTests;

/// <summary>HTTPS only, the database certificate and what the protection page says (Phase 162).</summary>
public class ProtectionTests
{
    [Theory]
    [InlineData("https://chat.example.org", 30, "On", "max-age=2592000")]
    [InlineData("https://chat.example.org/app", 730, "On", "max-age=63072000")]
    [InlineData("https://chat.example.org", 0, "Off", "max-age=0")] // Browsers forget it.
    [InlineData("https://chat.example.org", -1, "Off", null)]
    [InlineData("https://chat.example.org:8443", 30, "OtherPort", null)] // The rule would reach other programs on the domain.
    [InlineData("http://chat.example.org", 30, "NotPossible", null)]
    [InlineData("https://192.0.2.7", 30, "NotPossible", null)]
    [InlineData("https://localhost", 30, "NotPossible", null)]
    [InlineData("https://chat.localhost", 30, "NotPossible", null)]
    [InlineData(null, 30, "NotPossible", null)]
    public void Browsers_are_told_to_use_only_https_where_that_harms_nothing_else(string? url, int days, string state, string? header)
    {
        var rule = HttpsOnly.For(url, days);

        Assert.Equal(state, rule.State.ToString());
        Assert.Equal(header, rule.Header);
    }

    [Theory]
    [InlineData("https://chat.example.org", "protected", "https")]
    [InlineData("http://chat.example.org", "attention", "http")]
    [InlineData("http://localhost:8080", "check", "http_same_computer")]
    public void Browser_connection(string url, string state, string reason) =>
        Assert.Equal((state, reason), Of(ProtectionOverview.Browser(new Uri(url))));

    [Theory]
    [InlineData(DatabaseConnectionSecurity.File, false, "protected", "file")]
    [InlineData(DatabaseConnectionSecurity.SameComputer, false, "protected", "same_computer")]
    [InlineData(DatabaseConnectionSecurity.FullyChecked, false, "protected", "checked")]
    [InlineData(DatabaseConnectionSecurity.AuthorityChecked, false, "protected", "authority_checked")]
    [InlineData(DatabaseConnectionSecurity.EncryptedWithoutCheck, false, "attention", "not_checked")]
    [InlineData(DatabaseConnectionSecurity.EncryptedWithoutCheck, true, "check", "not_checked")]
    [InlineData(DatabaseConnectionSecurity.NotEncrypted, false, "attention", "not_encrypted")]
    [InlineData(DatabaseConnectionSecurity.NotEncrypted, true, "check", "not_encrypted")]
    [InlineData(DatabaseConnectionSecurity.Unknown, false, "check", "unknown")]
    public void Database_connection(DatabaseConnectionSecurity security, bool nearby, string state, string reason) =>
        Assert.Equal((state, reason), Of(ProtectionOverview.Database(new DatabaseConnectionProtection(security, nearby))));

    [Theory]
    [InlineData("Smtp", "mail.example.org", 587, "StartTls", "protected", "encrypted")]
    [InlineData("Smtp", "mail.example.org", 465, "SslOnConnect", "protected", "encrypted")]
    [InlineData("Smtp", "mail.example.org", 465, "Auto", "protected", "encrypted")]
    [InlineData("Smtp", "mail.example.org", 587, "Auto", "check", "when_available")]
    [InlineData("Smtp", "mail.example.org", 587, "starttlswhenavailable", "check", "when_available")]
    [InlineData("Smtp", "mail.example.org", 25, "None", "attention", "not_encrypted")]
    [InlineData("Smtp", "localhost", 25, "None", "protected", "same_computer")]
    [InlineData("Postmark", null, 25, "None", "protected", "https")]
    public void Email_connection(string provider, string? host, int port, string security, string state, string reason) =>
        Assert.Equal((state, reason), Of(ProtectionOverview.Email(new EmailOptions
        {
            Provider = provider, Smtp = new SmtpEmailOptions { Host = host, Port = port, Security = security },
        })));

    [Theory]
    [InlineData("redis:6380,ssl=true", "protected", "encrypted")]
    [InlineData("127.0.0.1:6379", "protected", "same_computer")]
    [InlineData("localhost:6379,redis:6379", "check", "not_encrypted")]
    public void Redis_connection(string connection, string state, string reason) =>
        Assert.Equal((state, reason), Of(ProtectionOverview.Redis(ConfigurationOptions.Parse(connection))));

    [Fact]
    public void Saved_secrets_need_a_server_key_that_a_copy_does_not_contain()
    {
        Assert.Equal(("attention", "no_server_key"), Of(ProtectionOverview.Secrets(new ServerKeyLocation(null, null, false))));
        Assert.Equal(("attention", "key_in_data_folder"), Of(ProtectionOverview.Secrets(new ServerKeyLocation("0a", "/data/server.key", true))));
        var good = ProtectionOverview.Secrets(new ServerKeyLocation("0a", "/keys/server.key", false));
        Assert.Equal(("protected", "server_key"), Of(good));
        Assert.Equal("0a", good.ServerKeyId);
    }

    [Fact]
    public void Files_are_only_called_protected_once_that_is_known()
    {
        var state = new FileProtectionState();
        Assert.Equal(("attention", "no_server_key"), Of(ProtectionOverview.Files("Local", false, state)));
        Assert.Equal(("check", "in_progress"), Of(ProtectionOverview.Files("Local", true, state)));
        state.LocalComplete = false;
        Assert.Equal(("attention", "not_all"), Of(ProtectionOverview.Files("Local", true, state)));
        state.LocalComplete = true;
        Assert.Equal(("protected", "server_key"), Of(ProtectionOverview.Files("Local", true, state)));

        Assert.Equal(("check", "service_not_asked"), Of(ProtectionOverview.Files("S3", true, state)));
        state.Service = ("S3", StorageEncryption.Unknown);
        Assert.Equal(("check", "service_silent"), Of(ProtectionOverview.Files("S3", true, state)));
        state.Service = ("S3", StorageEncryption.On);
        Assert.Equal(("protected", "service"), Of(ProtectionOverview.Files("S3", true, state)));
        Assert.Equal(("check", "service_not_asked"), Of(ProtectionOverview.Files("Azure", true, state))); // Another service than the one asked.
    }

    [Fact]
    public void Backups_count_as_encrypted_only_when_every_last_good_one_is_reported_so()
    {
        static RecoveryReport Backup(RecoveryReportKind kind, bool encrypted) =>
            RecoveryReport.Create(Guid.NewGuid(), kind, true, DateTimeOffset.UnixEpoch, null, encrypted ? """{"encrypted":true}""" : null);
        var (database, files) = (Backup(RecoveryReportKind.DatabaseBackup, true), Backup(RecoveryReportKind.FilesBackup, true));

        Assert.Equal(("check", "none_reported"), Of(ProtectionOverview.Backups(null, null)));
        Assert.Equal(("protected", "encrypted"), Of(ProtectionOverview.Backups(database, files)));
        Assert.Equal(("protected", "encrypted"), Of(ProtectionOverview.Backups(database, null)));
        Assert.Equal(("check", "not_stated"), Of(ProtectionOverview.Backups(database, Backup(RecoveryReportKind.FilesBackup, false))));
    }

    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.7.7", true)]
    [InlineData("::ffff:192.168.7.7", true)]
    [InlineData("fd00::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2001:4860:4860::8888", false)]
    public void Private_networks(string address, bool expected) => Assert.Equal(expected, PostgreSqlDatabaseProvider.IsPrivate(IPAddress.Parse(address)));

    [Theory]
    [InlineData("Host=203.0.113.9;SSL Mode=VerifyFull", DatabaseConnectionSecurity.FullyChecked, false)]
    [InlineData("Host=10.0.0.9;SSL Mode=VerifyCA", DatabaseConnectionSecurity.AuthorityChecked, true)]
    [InlineData("Host=10.0.0.9,203.0.113.9:5433;SSL Mode=Require", DatabaseConnectionSecurity.EncryptedWithoutCheck, false)]
    [InlineData("Host=10.0.0.9;SSL Mode=Disable", DatabaseConnectionSecurity.NotEncrypted, true)]
    [InlineData("Host=127.0.0.1;SSL Mode=Disable", DatabaseConnectionSecurity.SameComputer, false)]
    [InlineData("Host=/var/run/postgresql", DatabaseConnectionSecurity.SameComputer, false)]
    [InlineData("Host=no-such-server.invalid;SSL Mode=Disable", DatabaseConnectionSecurity.Unknown, false)]
    public async Task What_the_settings_say_about_the_connection(string connection, DatabaseConnectionSecurity security, bool nearby) =>
        Assert.Equal(
            new DatabaseConnectionProtection(security, nearby),
            await new PostgreSqlDatabaseProvider().InspectConnectionAsync(connection, TestContext.Current.CancellationToken));

    [Fact]
    public void A_missing_certificate_file_is_named_at_the_start()
    {
        var provider = new PostgreSqlDatabaseProvider();
        var file = Path.GetTempFileName();
        try
        {
            var connection = provider.BuildConnectionString(new DatabaseConnectionParameters(
                Host: "db", Database: "chatx", Username: "chatx", SslMode: "VerifyFull", RootCertificate: file));
            Assert.Equal(file, new Npgsql.NpgsqlConnectionStringBuilder(connection).RootCertificate);
            Assert.Empty(provider.ValidateConnectionString(connection));
            File.Delete(file);
            Assert.Contains("Root Certificate", Assert.Single(provider.ValidateConnectionString(connection)), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static (string State, string Reason) Of(Contracts.V1.Administration.ProtectionItemResponse item) => (item.State, item.Reason);
}
