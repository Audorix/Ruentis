using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Api.Modules;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.IntegrationTests.Support;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>
/// Optional modules (Phase 173). The modules are installed as an operator does it: copied into a folder. Their code is in
/// tests/Audorix.Ruentis.SampleModule and tests/Audorix.Ruentis.FaultyModule.
/// </summary>
public sealed class ModuleTests
{
    private const string Admin = "admin@example.org";
    private const string Ben = "ben@example.org";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_module_adds_an_address_permissions_a_table_and_a_page(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var folder = new ModuleFolder();
        folder.Install("SampleModule", "notes");
        await using var api = await StartAsync(db, new() { ["Modules:Folder"] = folder.Path, ["Database:MigrateOnStartup"] = "true", ["Planning:DispatchInterval"] = "00:10:00" });
        var (admin, adminId) = await SignedInAsync(api, Admin, "Admin");
        var (ben, benId) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = admin;
        using var _2 = ben;
        await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);
        Assert.Equal(("running", null), await StateAsync(admin, "notes"));

        // The address: only with a sign-in and the module's own permission, which administrators have.
        using var anonymous = api.CreateHttpsClient();
        AssertStatus(HttpStatusCode.Unauthorized, await anonymous.GetAsync(new Uri("/api/v1/modules/notes/count", UriKind.Relative), Ct));
        AssertStatus(HttpStatusCode.Forbidden, await ben.GetAsync("/api/v1/modules/notes/count"));
        Assert.Equal(0, (await JsonAsync(await admin.GetAsync("/api/v1/modules/notes/count"))).GetProperty("count").GetInt32());
        Assert.Contains("module.notes.overview", await PermissionsAsync(admin));
        Assert.DoesNotContain("module.notes.overview", await PermissionsAsync(ben));

        // For an organization: who manages it, until a role of the organization decides.
        var organizationId = await CreateOrganizationAsync(admin, (ben, Ben));
        var notes = $"/api/v1/modules/notes/organizations/{organizationId}";
        AssertStatus(HttpStatusCode.Created, await admin.PostAsync(notes, new { text = "Water the plants" }));
        AssertStatus(HttpStatusCode.BadRequest, await admin.PostAsync(notes, new { text = "Without the token" }, withCsrf: false));
        AssertStatus(HttpStatusCode.NotFound, await ben.GetAsync(notes));
        AssertStatus(HttpStatusCode.NotFound, await admin.GetAsync($"/api/v1/modules/notes/organizations/{Guid.NewGuid()}"));
        await AllowAsync(admin, $"/api/v1/organizations/{organizationId}/access-control", "module.notes.write", benId);
        Assert.Equal("Water the plants", (await JsonAsync(await ben.GetAsync(notes)))[0].GetString());
        AssertStatus(HttpStatusCode.NotFound, await admin.GetAsync(notes));

        // A recurring task of the module, for this organization only (Phase 174).
        var emptying = notes + "/emptying";
        AssertStatus(HttpStatusCode.BadRequest, await ben.PostAsync(emptying, new { weekday = 1, time = "09:00", timeZone = "Nowhere" }));
        var taskId = (await JsonAsync(await ben.PostAsync(emptying, new { weekday = 1, time = "09:00", timeZone = "Europe/Madrid" }))).GetProperty("id").GetGuid();
        Assert.Equal(0, await RecurringTests.RunDueAsync(api));
        await RecurringTests.MoveAsync(api, taskId, TimeSpan.Zero);
        Assert.Equal(1, await RecurringTests.RunDueAsync(api));
        Assert.Empty((await JsonAsync(await ben.GetAsync(notes))).EnumerateArray());
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync(notes, new { text = "Another one" }));

        // The page and its files.
        var modules = await JsonAsync(await admin.GetAsync("/api/v1/modules"));
        var page = Assert.Single(modules.GetProperty("pages").EnumerateArray());
        Assert.Equal(("notes", "overview", "Notes"), (page.GetProperty("module").GetString(), page.GetProperty("name").GetString(), page.GetProperty("title").GetString()));
        Assert.Equal("module.notes.write", Assert.Single(modules.GetProperty("organizationPermissions").EnumerateArray()).GetProperty("key").GetString());
        var script = await admin.GetAsync(page.GetProperty("script").GetString()!);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType!.MediaType);
        Assert.Contains("export function mount", await script.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty((await JsonAsync(await ben.GetAsync("/api/v1/modules"))).GetProperty("pages").EnumerateArray());
        AssertStatus(HttpStatusCode.NotFound, await ben.GetAsync("/api/v1/module-files/notes/notes.js"));
        foreach (var path in new[] { "../module.json", "..%2Fmodule.json", "%2e%2e/module.json", "missing.js", "..%5Cmodule.json", "" })
        {
            AssertStatus(HttpStatusCode.NotFound, await admin.GetAsync("/api/v1/module-files/notes/" + path), path);
        }

        // A role for the whole server gives the page to somebody else, and only that.
        await AllowAsync(admin, "/api/v1/admin/access-control", "module.notes.overview", benId);
        Assert.Single((await JsonAsync(await ben.GetAsync("/api/v1/modules"))).GetProperty("pages").EnumerateArray());
        Assert.Equal(1, (await JsonAsync(await ben.GetAsync("/api/v1/modules/notes/count"))).GetProperty("count").GetInt32());
        AssertStatus(HttpStatusCode.Forbidden, await ben.GetAsync("/api/v1/admin/overview"));

        var entry = (await JsonAsync(await admin.GetAsync("/api/v1/admin/audit?action=module.notes.note.created"))).GetProperty("items").EnumerateArray().Last(); // The first one.
        Assert.Equal(adminId, entry.GetProperty("actorUserId").GetGuid());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_module_waits_for_its_tables_and_leaves_no_trace_when_removed(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var folder = new ModuleFolder();
        folder.Install("SampleModule", "notes");
        Dictionary<string, string?> with = new() { ["Modules:Folder"] = folder.Path };
        Guid roleId;
        await using (var api = await StartAsync(db, with))
        {
            var (admin, adminId) = await SignedInAsync(api, Admin, "Admin");
            using var _1 = admin;
            await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);
            Assert.Equal(("needs_database_update", null), await StateAsync(admin, "notes"));
            Assert.Equal("module_unavailable", await ErrorCodeAsync(await admin.GetAsync("/api/v1/modules/notes/count")));
            Assert.Empty((await JsonAsync(await admin.GetAsync("/api/v1/modules"))).GetProperty("pages").EnumerateArray());

            // The migrate command, while the server runs.
            var environment = new Dictionary<string, string?>
            {
                ["Database__Provider"] = db.Provider, ["Database__ConnectionString"] = db.ConnectionString, ["Modules__Folder"] = folder.Path,
            };
            var (exitCode, output) = await CommandLineTests.RunApiAsync(["migrate"], environment);
            Assert.True(exitCode == 0, output);
            Assert.Contains("The tables of the module notes are up to date", output, StringComparison.Ordinal);
            await ModuleDatabases.CheckAsync(api.Services, Ct);
            Assert.Equal(("running", null), await StateAsync(admin, "notes"));
            AssertStatus(HttpStatusCode.OK, await admin.GetAsync("/api/v1/modules/notes/count"));
            roleId = (await JsonAsync(await admin.PostAsync("/api/v1/admin/access-control/roles", new
            {
                name = "Notes", description = "", permissions = new[] { new { key = "module.notes.overview", effect = "allow" } },
            }))).GetProperty("id").GetGuid();
        }

        // Without the module everything else works, and a role that still names its permission can be changed.
        await using (var api = await StartAsync(db))
        {
            using var admin = new ApiSession(api.CreateHttpsClient());
            AssertStatus(HttpStatusCode.OK, await admin.LoginAsync(Admin, Password));
            Assert.Empty((await JsonAsync(await admin.GetAsync("/api/v1/admin/modules"))).EnumerateArray());
            Assert.DoesNotContain(await PermissionsAsync(admin), p => p!.StartsWith("module.", StringComparison.Ordinal));
            AssertStatus(HttpStatusCode.NotFound, await admin.GetAsync("/api/v1/modules/notes/count"));
            var role = $"/api/v1/admin/access-control/roles/{roleId}";
            object With(params string[] keys) => new { name = "Notes and users", description = "", permissions = keys.Select(key => new { key, effect = "allow" }) };
            AssertStatus(HttpStatusCode.OK, await admin.SendAsync(HttpMethod.Put, role, With("module.notes.overview", "users.read")));
            Assert.Equal("permission_not_assignable", await ErrorCodeAsync(await admin.SendAsync(HttpMethod.Put, role, With("module.other.read"))));
        }
    }

    [Fact]
    public async Task Broken_modules_are_reported_and_never_stop_the_server()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        using var folder = new ModuleFolder();
        folder.Install("SampleModule", "notes");
        Dictionary<string, (string State, string? Problem)> expected = new()
        {
            ["constructor"] = ("failed", "load"),
            ["wrong_id"] = ("failed", "definition"),
            ["permission"] = ("failed", "definition"),
            ["page"] = ("failed", "definition"),
            ["task"] = ("failed", "definition"),
            ["ai"] = ("failed", "definition"),
            ["website"] = ("failed", "definition"),
            ["services"] = ("failed", "services"),
            ["hosted"] = ("failed", "services"),
            ["removes"] = ("failed", "services"),
            ["validates"] = ("failed", "services"),
            ["routes"] = ("failed", "routes"),
            ["address"] = ("failed", "routes"),
            ["database"] = ("database_error", null),
            ["outdated"] = ("database_error", null),
            ["worker"] = ("running", null),
            ["old_version"] = ("failed", "version"),
            ["not_a_library"] = ("failed", "load"),
            ["no_manifest"] = ("failed", "manifest"),
            ["bad_manifest"] = ("failed", "manifest"),
        };
        foreach (var id in expected.Keys)
        {
            folder.Install("FaultyModule", id, api: id == "old_version" ? 99 : 1);
        }

        await File.WriteAllTextAsync(folder.File("not_a_library", "Audorix.Ruentis.FaultyModule.dll"), "This is no library.", Ct);
        File.Delete(folder.File("no_manifest", "module.json"));
        await File.WriteAllTextAsync(folder.File("bad_manifest", "module.json"), "{ \"id\": \"../x\" ", Ct);
        folder.Install("SampleModule", "zz_copy", id: "notes");

        await using var api = await StartAsync(db, new() { ["Modules:Folder"] = folder.Path, ["Database:MigrateOnStartup"] = "true" });
        var (admin, adminId) = await SignedInAsync(api, Admin, "Admin");
        using var _1 = admin;
        await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);

        var states = (await JsonAsync(await admin.GetAsync("/api/v1/admin/modules"))).EnumerateArray()
            .Select(m => (Id: m.GetProperty("id").GetString()!, State: m.GetProperty("state").GetString()!, Problem: m.GetProperty("problem").GetString())).ToList();
        // The server looks again every 30 seconds. On a slow computer it may have found out by now that the update is missing.
        states = states.Select(s => s is { Id: "outdated", State: "needs_database_update" } ? s with { State = "database_error" } : s).ToList();
        Assert.Equal(expected.Select(e => (e.Key, e.Value.State, e.Value.Problem)).Append(("notes", "running", null)).Append(("notes", "failed", "duplicate")).Order(),
            states.Order());

        // The server, the good module and the one whose worker fails keep working.
        AssertStatus(HttpStatusCode.OK, await admin.GetAsync("/api/v1/conversations"));
        AssertStatus(HttpStatusCode.OK, await admin.GetAsync("/api/v1/modules/notes/count"));
        AssertStatus(HttpStatusCode.OK, await admin.GetAsync("/api/v1/modules/worker"));
        Assert.Equal("module_unavailable", await ErrorCodeAsync(await admin.GetAsync("/api/v1/modules/database")));
        AssertStatus(HttpStatusCode.NotFound, await admin.GetAsync("/api/v1/modules/routes"));

        // A module cannot open an address to people without a sign-in, or leave out the token.
        using var anonymous = api.CreateHttpsClient();
        AssertStatus(HttpStatusCode.Unauthorized, await anonymous.GetAsync(new Uri("/api/v1/modules/worker/open", UriKind.Relative), Ct));
        AssertStatus(HttpStatusCode.BadRequest, await admin.PostAsync("/api/v1/modules/worker/change", withCsrf: false));
        AssertStatus(HttpStatusCode.OK, await admin.PostAsync("/api/v1/modules/worker/change"));

        // A failed module leaves no permissions behind.
        Assert.DoesNotContain("module.services.use", await PermissionsAsync(admin));
    }

    [Fact]
    public async Task A_folder_that_does_not_exist_is_no_reason_not_to_start()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new() { ["Modules:Folder"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) });
        using var client = api.CreateHttpsClient();
        AssertStatus(HttpStatusCode.OK, await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct));
    }

    private static async Task<(string?, string?)> StateAsync(ApiSession admin, string id)
    {
        var module = (await JsonAsync(await admin.GetAsync("/api/v1/admin/modules"))).EnumerateArray().Single(m => m.GetProperty("id").GetString() == id);
        return (module.GetProperty("state").GetString(), module.GetProperty("problem").GetString());
    }

    private static async Task<List<string?>> PermissionsAsync(ApiSession session) =>
        (await JsonAsync(await session.GetAsync("/api/v1/users/me"))).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();

    /// <summary>A role with the permission, a group with the role, and the person in the group.</summary>
    private static async Task AllowAsync(ApiSession admin, string access, string permission, Guid userId)
    {
        var role = await JsonAsync(await admin.PostAsync($"{access}/roles", new { name = "Module", description = "", permissions = new[] { new { key = permission, effect = "allow" } } }));
        var group = await JsonAsync(await admin.PostAsync($"{access}/groups", new { name = "Module", description = "" }));
        var groupId = group.GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await admin.PostAsync($"{access}/roles/{role.GetProperty("id").GetGuid()}/groups/{groupId}"));
        AssertStatus(HttpStatusCode.OK, await admin.PostAsync($"{access}/groups/{groupId}/members/{userId}"));
    }

    /// <summary>A new folder for modules. Loaded libraries stay locked on Windows, so it is removed as far as possible.</summary>
    internal sealed class ModuleFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "chatx-tests", "modules-" + Guid.NewGuid().ToString("N"))).FullName;

        public string File(string folder, string name) => System.IO.Path.Combine(Path, folder, name);

        public void Install(string project, string folder, string? id = null, int api = 1)
        {
            var output = new DirectoryInfo(AppContext.BaseDirectory);
            var source = System.IO.Path.Combine(output.Parent!.Parent!.Parent!.Parent!.FullName, "Audorix.Ruentis." + project, "bin", output.Parent.Name, output.Name);
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = System.IO.Path.Combine(Path, folder, System.IO.Path.GetRelativePath(source, file));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                System.IO.File.Copy(file, target);
            }

            System.IO.File.WriteAllText(File(folder, "module.json"), JsonSerializer.Serialize(new
            {
                id = id ?? folder, name = folder, version = "1.0.0", api, assembly = $"Audorix.Ruentis.{project}.dll",
            }));
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
