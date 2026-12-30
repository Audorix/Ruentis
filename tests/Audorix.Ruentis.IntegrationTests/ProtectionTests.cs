using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Application.Recovery;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Audorix.Ruentis.Persistence.PostgreSql;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>HTTPS only, the database certificate and the protection page (Phase 162).</summary>
public class ProtectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_answer_under_the_public_address_tells_browsers_to_use_only_https()
    {
        await using var database = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(database, new() { ["Network:HttpsOnlyDays"] = "10" });
        using var client = api.CreateHttpsClient();

        foreach (var path in new[] { "/health/live", "/api/v1/users/me", "/api/v1/no-such-thing", RuentisApiFactory.ThrowPath })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path) { Headers = { Host = "chat.test" } };
            using var response = await client.SendAsync(request, Ct);
            Assert.Equal("max-age=864000", Assert.Single(response.Headers.GetValues("Strict-Transport-Security")));
        }

        // Another name of the same server may have no HTTPS.
        using var other = await client.GetAsync("/health/live", Ct);
        Assert.False(other.Headers.Contains("Strict-Transport-Security"));
    }

    [Theory]
    [InlineData("Sqlite", "file", "sqlite_disk")]
    [InlineData("PostgreSql", "same_computer", "postgresql_disk")]
    public async Task Administrators_see_what_is_protected_and_nobody_else(string provider, string connection, string disk)
    {
        await using var database = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(database);
        var (admin, adminId) = await SignedInAsync(api, "admin@example.org", "Admin");
        var (member, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = admin;
        using var _2 = member;
        await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/v1/admin/protection")).StatusCode);

        var before = await ItemsAsync(admin);
        Assert.Equal(["browser", "https_only", "database", "email", "secrets", "files", "disk", "backups"], before.Select(i => i.Area));
        Assert.Equal(("protected", "https"), before.Find("browser"));
        Assert.Equal(("protected", "on"), before.Find("https_only"));
        Assert.Equal(("protected", connection), before.Find("database"));
        Assert.Equal(("attention", "no_server_key"), before.Find("secrets"));
        Assert.Equal(("attention", "no_server_key"), before.Find("files"));
        Assert.Equal(("check", disk), before.Find("disk"));
        Assert.Equal(("check", "none_reported"), before.Find("backups"));

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var recovery = scope.ServiceProvider.GetRequiredService<RecoveryService>();
            await recovery.ReportBackupAsync(true, database: true, files: true, "nightly", encrypted: true, Ct);
        }

        Assert.Equal(("protected", "encrypted"), (await ItemsAsync(admin)).Find("backups"));
        // The report for a backup is not mistaken for a restore check.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/admin/recovery")).StatusCode);
    }

    [Fact]
    public async Task The_certificate_of_the_database_server_is_checked()
    {
        await using var server = new FakePostgreSqlServer(offersEncryption: true);
        var provider = new PostgreSqlDatabaseProvider();
        var file = Path.Combine(Path.GetTempPath(), $"ruentis-test-{Guid.NewGuid():N}.crt");
        await File.WriteAllTextAsync(file, server.CertificatePem, Ct);
        try
        {
            string Connection(string host, string mode, string? certificate = null) => provider.BuildConnectionString(new DatabaseConnectionParameters(
                Host: host, Port: server.Port, Database: "chatx", Username: "chatx", Password: "p", SslMode: mode, RootCertificate: certificate));

            Assert.Equal(DatabaseProbeResult.CertificateRejected, await provider.ProbeAsync(Connection("127.0.0.1", "VerifyFull"), Ct));
            Assert.Equal(DatabaseProbeResult.CertificateRejected, await provider.ProbeAsync(Connection("localhost", "VerifyFull", file), Ct)); // Another name.
            Assert.Equal(0, server.Accepted);

            // Accepted; then the test server hangs up, and the driver may try once more.
            Assert.Equal(DatabaseProbeResult.Unreachable, await provider.ProbeAsync(Connection("127.0.0.1", "VerifyFull", file), Ct));
            var accepted = server.Accepted;
            Assert.True(accepted > 0);
            Assert.Equal(DatabaseProbeResult.Unreachable, await provider.ProbeAsync(Connection("127.0.0.1", "Require"), Ct));
            Assert.True(server.Accepted > accepted);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_database_server_without_encryption_is_named_as_such()
    {
        await using var server = new FakePostgreSqlServer(offersEncryption: false);
        var provider = new PostgreSqlDatabaseProvider();

        foreach (var mode in new[] { "Require", "VerifyFull" })
        {
            var connection = provider.BuildConnectionString(new DatabaseConnectionParameters(
                Host: "127.0.0.1", Port: server.Port, Database: "chatx", Username: "chatx", Password: "p", SslMode: mode));
            Assert.Equal(DatabaseProbeResult.EncryptionUnavailable, await provider.ProbeAsync(connection, Ct));
        }
    }

    private static async Task<Items> ItemsAsync(ApiSession session)
    {
        using var response = await session.GetAsync("/api/v1/admin/protection");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return [.. json.RootElement.GetProperty("items").EnumerateArray().Select(i =>
            new Item(i.GetProperty("area").GetString()!, i.GetProperty("state").GetString()!, i.GetProperty("reason").GetString()!))];
    }

    private sealed record Item(string Area, string State, string Reason);

    private sealed class Items : List<Item>
    {
        public (string State, string Reason) Find(string area)
        {
            var item = this.Single(i => i.Area == area);
            return (item.State, item.Reason);
        }
    }
}
