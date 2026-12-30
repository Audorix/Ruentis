using System.Net;
using System.Text;
using System.Xml.Linq;
using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Application.Recovery;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 159: the keys in the database are protected with a server key from outside it.</summary>
public sealed class ServerKeyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ruentis-tests-").FullName;

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_installation_moves_to_a_server_key_and_to_another_one_and_keeps_sign_ins_and_secrets(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (first, second) = (KeyFile(), KeyFile());
        string cookies, secret, master;
        await using (var api = await StartAsync(db))
        {
            var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
            using var _1 = ana;
            cookies = CookiesOf(await ana.LoginAsync("ana@example.org", Password));
            secret = Use(api, p => p.Protect("webhook-secret"));
            master = MasterKeys(Assert.Single(await KeysAsync(api)));
            Assert.NotEmpty(master);
        }

        if (db is SqliteTestDatabase before)
        {
            Assert.True(Contains(before, master)); // The check below can find it.
        }

        async Task CheckAsync(Dictionary<string, string?> settings, string serverKeyFile, int keys)
        {
            await using var api = await StartAsync(db, settings);
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(api, cookies));
            Assert.Equal("webhook-secret", Use(api, p => p.Unprotect(secret)));
            var stored = await KeysAsync(api);
            Assert.Equal(keys, stored.Count);
            var id = ServerKey.Parse(await File.ReadAllTextAsync(serverKeyFile, Ct))!.Id;
            Assert.All(stored, k => Assert.Equal(id, XElement.Parse(k).Descendants("ruentisServerKey").Single().Attribute("key")!.Value));
            Assert.All(stored, k => Assert.Empty(MasterKeys(k)));

            // Sign-ins still use a key every server knows; the new one starts in two days.
            var known = api.Services.GetRequiredService<IKeyManager>().GetAllKeys().OrderBy(k => k.ActivationDate).ToList();
            Assert.True(known[0].ActivationDate <= DateTimeOffset.UtcNow);
            Assert.All(known.Skip(1), k => Assert.InRange(k.ActivationDate, DateTimeOffset.UtcNow.AddDays(1.9), DateTimeOffset.UtcNow.AddDays(2.1)));
        }

        await CheckAsync(new() { ["KeyProtection:KeyFile"] = first }, first, keys: 2);
        if (db is SqliteTestDatabase after)
        {
            Assert.False(Contains(after, master)); // Nor in what the file keeps of deleted text.
        }

        await CheckAsync(new() { ["KeyProtection:KeyFile"] = first }, first, keys: 2); // Nothing more to do.
        await CheckAsync(new() { ["KeyProtection:KeyFile"] = second, ["KeyProtection:PreviousKeyFile"] = first }, second, keys: 3);
        await CheckAsync(new() { ["KeyProtection:KeyFile"] = second }, second, keys: 3);

        // Taken off again, for going back to a version that does not know it.
        await using (var api = await StartAsync(db, new() { ["KeyProtection:PreviousKeyFile"] = second }))
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(api, cookies));
            Assert.All(await KeysAsync(api), k => Assert.NotEmpty(MasterKeys(k)));
        }

        await using (var api = await StartAsync(db))
        {
            Assert.Equal("webhook-secret", Use(api, p => p.Unprotect(secret)));
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Without_its_server_key_nothing_starts_or_changes_until_the_operator_gives_the_keys_up(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (right, wrong) = (KeyFile(), KeyFile());
        string secret, cookies;
        await using (var api = await StartAsync(db, new() { ["KeyProtection:KeyFile"] = right }))
        {
            var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
            using var _1 = ana;
            cookies = CookiesOf(await ana.LoginAsync("ana@example.org", Password));
            AssertStatus(HttpStatusCode.OK, await ana.GetAsync("/api/v1/notifications/push")); // Makes the key pair for browsers.
            secret = Use(api, p => p.Protect("webhook-secret"));
            Assert.Single(await KeysAsync(api)); // Protected from the start: no second key.
        }

        Dictionary<string, string?> With(string? file) => new()
        {
            ["Database__Provider"] = provider,
            ["Database__ConnectionString"] = db.ConnectionString,
            ["KeyProtection__KeyFile"] = file,
            ["Storage__Local__Path"] = _folder,
        };

        var id = ServerKey.Parse(await File.ReadAllTextAsync(right, Ct))!.Id;
        var runs = await Task.WhenAll(
            CommandLineTests.RunApiAsync(["--urls", "http://127.0.0.1:0"], With(null)),
            CommandLineTests.RunApiAsync(["--urls", "http://127.0.0.1:0"], With(wrong)),
            CommandLineTests.RunApiAsync(["migrate"], With(null)),
            CommandLineTests.RunApiAsync(["grant-role", "ana@example.org", "InstallationAdministrator"], With(wrong)));
        Assert.All(runs, run =>
        {
            Assert.True(run.ExitCode == 2, run.Output);
            Assert.Contains("The server key is missing", run.Output, StringComparison.Ordinal);
            Assert.Contains(id, run.Output, StringComparison.Ordinal);
        });
        var missingFile = await CommandLineTests.RunApiAsync(["migrate"], With(Path.Combine(_folder, "gone.key")));
        Assert.Equal(2, missingFile.ExitCode);
        Assert.Contains("gone.key' does not exist", missingFile.Output, StringComparison.Ordinal);

        // A restored copy: with the key it is complete but for the administrator, without it the check says why not.
        var checkedCopies = await Task.WhenAll(CommandLineTests.RunApiAsync(["verify-restore"], With(right)), CommandLineTests.RunApiAsync(["verify-restore"], With(null)));
        Assert.DoesNotContain(RestoreProblems.ServerKeyMissing, checkedCopies[0].Output, StringComparison.Ordinal);
        Assert.Contains($"{RestoreProblems.ServerKeyMissing}: 1 ({id})", checkedCopies[1].Output, StringComparison.Ordinal);
        Assert.Equal(3, checkedCopies[1].ExitCode);

        // All of that changed nothing: the right key still opens everything.
        await using (var api = await StartAsync(db, new() { ["KeyProtection:KeyFile"] = right }))
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(api, cookies));
            Assert.Single(await KeysAsync(api));
        }

        // Lost for good: first a question, then the deletion.
        var asked = await CommandLineTests.RunApiAsync(["delete-unreadable-keys"], With(wrong));
        Assert.True(asked.ExitCode == 3, asked.Output);
        Assert.Equal(64, (await CommandLineTests.RunApiAsync(["delete-unreadable-keys", "maybe"], With(wrong))).ExitCode);
        var kept = await CommandLineTests.RunApiAsync(["delete-unreadable-keys", "yes"], With(right));
        Assert.True(kept.ExitCode == 0 && kept.Output.Contains("Nothing was deleted", StringComparison.Ordinal), kept.Output);
        var deleted = await CommandLineTests.RunApiAsync(["delete-unreadable-keys", "yes"], With(wrong));
        Assert.True(deleted.ExitCode == 0 && deleted.Output.Contains("Deleted 1 stored key(s)", StringComparison.Ordinal), deleted.Output);

        await using (var api = await StartAsync(db, new() { ["KeyProtection:KeyFile"] = wrong }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(api, cookies));
            Assert.Null(Use(api, p => p.Unprotect(secret)));
            using var ana = new ApiSession(api.CreateHttpsClient());
            AssertStatus(HttpStatusCode.OK, await ana.LoginAsync("ana@example.org", Password));
            AssertStatus(HttpStatusCode.OK, await ana.GetAsync("/api/v1/notifications/push"));
        }
    }

    [Fact]
    public async Task The_operator_makes_a_key_file_that_is_never_overwritten()
    {
        var file = Path.Combine(_folder, "new", "server.key");
        var made = await CommandLineTests.RunApiAsync(["create-server-key", file], []);
        Assert.True(made.ExitCode == 0, made.Output);
        var text = await File.ReadAllTextAsync(file, Ct);
        Assert.Contains(ServerKey.Parse(text)!.Id, made.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(text.Trim(), made.Output, StringComparison.Ordinal);

        Assert.Equal(3, (await CommandLineTests.RunApiAsync(["create-server-key", file], [])).ExitCode);
        Assert.Equal(text, await File.ReadAllTextAsync(file, Ct));
        Assert.Equal(64, (await CommandLineTests.RunApiAsync(["create-server-key", file, "more"], [])).ExitCode);

        // Without a file name only the key is written, so a container can send it into a file.
        var written = await CommandLineTests.RunApiAsync(["create-server-key"], []);
        Assert.NotNull(ServerKey.Parse(written.Output));
    }

    // ---- Helpers ---

    private string KeyFile()
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".key");
        File.WriteAllText(path, ServerKey.CreateText());
        return path;
    }

    private static T Use<T>(RuentisApiFactory api, Func<IWebhookSecretProtector, T> use) => use(api.Services.GetRequiredService<IWebhookSecretProtector>());

    private static async Task<List<string>> KeysAsync(RuentisApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().DataProtectionKeys.AsNoTracking().OrderBy(k => k.Id).Select(k => k.Xml).ToListAsync(Ct)).ConvertAll(x => x!);
    }

    private static string MasterKeys(string xml) => string.Concat(XElement.Parse(xml).Descendants("masterKey").Select(m => m.Element("value")!.Value));

    private static bool Contains(SqliteTestDatabase db, string text)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return new[] { db.FilePath, db.FilePath + "-wal" }.Where(File.Exists).Any(f =>
        {
            using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.GetBuffer().AsSpan(0, (int)copy.Length).IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;
        });
    }

    private static string CookiesOf(HttpResponseMessage response)
    {
        AssertStatus(HttpStatusCode.OK, response);
        return string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
    }

    private static async Task<HttpStatusCode> StatusAsync(RuentisApiFactory api, string cookies)
    {
        using var client = api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me");
        request.Headers.Add("Cookie", cookies);
        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }
}
