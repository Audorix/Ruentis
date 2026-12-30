using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 165: groups of the directory give roles, access groups and workspaces.</summary>
public sealed partial class DirectorySyncTests
{
    private const string Groups = "/api/scim/v2/Groups";

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_group_gives_what_an_owner_chose_after_a_preview_and_takes_only_that_back(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;
        var (ada, grace) = (await AddPersonAsync(acme, "ada"), await AddPersonAsync(acme, "grace"));
        var workspace = (await JsonAsync(await acme.Owner.PostAsync($"/api/v1/organizations/{acme.Id}/workspaces", new { name = "Sales" }))).GetProperty("id").GetGuid();
        var accessGroup = (await JsonAsync(await acme.Owner.PostAsync($"/api/v1/organizations/{acme.Id}/access-control/groups", new { name = "Sellers" }))).GetProperty("id").GetGuid();

        // Entra ID looks for the group, creates it and then adds people.
        Assert.Equal(0, (await acme.JsonAsync(HttpMethod.Get, $"{Groups}?excludedAttributes=members&filter=displayName%20eq%20%22Sales%22")).GetProperty("totalResults").GetInt32());
        var created = await acme.SendAsync(HttpMethod.Post, Groups, """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"externalId":"g-1","displayName":"Sales"}""");
        AssertStatus(HttpStatusCode.Created, created);
        var group = (await JsonAsync(created)).GetProperty("id").GetString()!;
        Assert.EndsWith($"{Groups}/{group}", created.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await acme.SendAsync(HttpMethod.Post, Groups, """{"displayName":"SALES"}""")).StatusCode);
        await PatchAsync(acme, group, $$"""{"op":"Add","path":"members","value":[{"$ref":null,"value":"{{ada.Person}}"}]}""");
        Assert.Equal(ada.Person, (await acme.JsonAsync(HttpMethod.Get, $"{Groups}/{group}")).GetProperty("members")[0].GetProperty("value").GetString());
        Assert.False((await acme.JsonAsync(HttpMethod.Get, $"{Groups}/{group}?excludedAttributes=members")).TryGetProperty("members", out var _));
        Assert.Equal("member----", await AccessAsync(api, acme, ada.User, workspace, accessGroup)); // Nothing until an owner says so.

        // The owner sees what would happen, and only exactly that can be saved.
        var path = $"/api/v1/organizations/{acme.Id}/directory/groups";
        var view = await JsonAsync(await acme.Owner.GetAsync(path));
        Assert.Equal(("Sales", 1), (view.GetProperty("groups")[0].GetProperty("name").GetString(), view.GetProperty("groups")[0].GetProperty("people").GetInt32()));
        Assert.Equal("Sellers", view.GetProperty("accessGroups")[0].GetProperty("name").GetString());
        var gives = new { administrator = true, accessGroupId = accessGroup, workspaces = new[] { new { workspaceId = workspace, administrator = true } } };
        var preview = await JsonAsync(await acme.Owner.PostAsync($"{path}/{group}/preview", gives));
        Assert.Equal((1, 4, 0), (preview.GetProperty("people").GetInt32(), preview.GetProperty("given").GetInt32(), preview.GetProperty("taken").GetInt32()));
        Assert.Equal(["ada administrator ", "ada access_group Sellers", "ada workspace Sales", "ada workspace_administrator Sales"], preview.GetProperty("changes").EnumerateArray()
            .Select(c => $"{c.GetProperty("person").GetString()} {c.GetProperty("access").GetString()} {c.GetProperty("name").GetString()}"));
        Assert.Equal("member----", await AccessAsync(api, acme, ada.User, workspace, accessGroup));
        var version = preview.GetProperty("version").GetString();
        Assert.Equal("directory_preview_outdated", await ErrorCodeAsync(await acme.Owner.SendAsync(HttpMethod.Put, $"{path}/{group}", new { version, gives = gives with { administrator = false } })));
        await PatchAsync(acme, group, $$"""{"op":"Add","path":"members","value":[{"value":"{{grace.Person}}"}]}""");
        Assert.Equal("directory_preview_outdated", await ErrorCodeAsync(await acme.Owner.SendAsync(HttpMethod.Put, $"{path}/{group}", new { version, gives })));

        // Grace is in the workspace already, by hand: that stays hers.
        AssertStatus(HttpStatusCode.OK, await acme.Owner.PostAsync($"/api/v1/organizations/{acme.Id}/workspaces/{workspace}/members", new { userId = grace.User, role = "member" }));
        await GiveAsync(acme, group, gives);
        Assert.Equal("administrator-administrator-Sellers", await AccessAsync(api, acme, ada.User, workspace, accessGroup));
        Assert.Equal("administrator-administrator-Sellers", await AccessAsync(api, acme, grace.User, workspace, accessGroup));
        await PatchAsync(acme, group, $$"""{"op":"Remove","path":"members","value":[{"$ref":null,"value":"{{ada.Person}}"},{"value":"{{grace.Person}}"}]}""");
        Assert.Equal("member----", await AccessAsync(api, acme, ada.User, workspace, accessGroup));
        Assert.Equal("member-member--", await AccessAsync(api, acme, grace.User, workspace, accessGroup));

        // Okta sends the whole group. Deleting it takes back what it gave.
        AssertStatus(HttpStatusCode.OK, await acme.SendAsync(HttpMethod.Put, $"{Groups}/{group}", $$"""{"displayName":"Sales team","members":[{"value":"{{ada.Person}}","display":"ada"}]}"""));
        Assert.Equal("administrator-administrator-Sellers", await AccessAsync(api, acme, ada.User, workspace, accessGroup));
        await GiveAsync(acme, group, new { administrator = false, accessGroupId = (Guid?)null, workspaces = new[] { new { workspaceId = workspace, administrator = false } } });
        Assert.Equal("member-member--", await AccessAsync(api, acme, ada.User, workspace, accessGroup));
        AssertStatus(HttpStatusCode.NoContent, await acme.SendAsync(HttpMethod.Delete, $"{Groups}/{group}"));
        Assert.Equal("member----", await AccessAsync(api, acme, ada.User, workspace, accessGroup));
        Assert.Equal(HttpStatusCode.NotFound, (await acme.SendAsync(HttpMethod.Get, $"{Groups}/{group}")).StatusCode);

        // Every change is on record: four for each of the two people (Grace had one already), and so on.
        await using var scope = api.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().AuditEntries.AsNoTracking()
            .Where(a => a.Action.StartsWith("organization.directory_")).ToListAsync(Ct);
        int Count(string action) => audit.Count(a => a.Action == "organization.directory_" + action);
        Assert.Equal((11, 11, 2, 1), (Count("access_given"), Count("access_taken"), Count("group_changed"), Count("group_removed")));
        Assert.Contains(ada.User.ToString(), audit.First(a => a.Action == "organization.directory_access_given").Details, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Simultaneous_changes_all_count(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;
        var workspace = (await JsonAsync(await acme.Owner.PostAsync($"/api/v1/organizations/{acme.Id}/workspaces", new { name = "Sales" }))).GetProperty("id").GetGuid();
        var gives = new { administrator = false, accessGroupId = (Guid?)null, workspaces = new[] { new { workspaceId = workspace, administrator = false } } };
        var (first, second) = (await AddGroupAsync(acme, "First"), await AddGroupAsync(acme, "Second"));
        await GiveAsync(acme, first, gives);
        await GiveAsync(acme, second, gives);
        var people = new List<(string Person, Guid User)>();
        for (var i = 0; i < 4; i++)
        {
            people.Add(await AddPersonAsync(acme, "p" + i));
        }

        await Task.WhenAll(people.Select(p => PatchAsync(acme, first, $$"""{"op":"add","path":"members","value":[{"value":"{{p.Person}}"}]}""")));

        // From one group to the other at the same time: whoever is saved first, the workspace stays.
        await Task.WhenAll(people.SelectMany(p => new[]
        {
            PatchAsync(acme, first, $$"""{"op":"remove","path":"members[value eq \"{{p.Person}}\"]"}"""),
            PatchAsync(acme, second, $$"""{"op":"add","path":"members","value":[{"value":"{{p.Person}}"}]}"""),
        }));
        foreach (var person in people)
        {
            Assert.Equal("member-member--", await AccessAsync(api, acme, person.User, workspace, Guid.Empty));
        }

        var found = await acme.JsonAsync(HttpMethod.Get, $"{Groups}?filter=members%20eq%20%22{people[0].Person}%22");
        Assert.Equal("Second", Assert.Single(found.GetProperty("Resources").EnumerateArray()).GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Leaving_returning_and_disconnecting()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;
        var ada = await AddPersonAsync(acme, "ada");
        var owner = (await JsonAsync(await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"owner@acme.example"}"""))).GetProperty("id").GetString()!;
        var group = await AddGroupAsync(acme, "Admins", ada.Person, owner);
        await GiveAsync(acme, group, new { administrator = true, accessGroupId = (Guid?)null, workspaces = Array.Empty<object>() });
        Assert.Equal("administrator----", await AccessAsync(api, acme, ada.User, Guid.Empty, Guid.Empty));
        Assert.Contains(await acme.MembersAsync(), m => m is { Name: "Owner", Role: "owner" });

        const string Switch = """{"Operations":[{"op":"Replace","path":"active","value":"False"}]}""";
        AssertStatus(HttpStatusCode.OK, await acme.SendAsync(HttpMethod.Patch, $"{Users}/{ada.Person}", Switch));
        Assert.DoesNotContain(await acme.MembersAsync(), m => m.Id == ada.User);
        AssertStatus(HttpStatusCode.OK, await acme.SendAsync(HttpMethod.Patch, $"{Users}/{ada.Person}", Switch.Replace("False", "True", StringComparison.Ordinal)));
        Assert.Equal("administrator----", await AccessAsync(api, acme, ada.User, Guid.Empty, Guid.Empty)); // Still in the group.

        // Deleted and created again: in no group until the directory says so.
        AssertStatus(HttpStatusCode.NoContent, await acme.SendAsync(HttpMethod.Delete, $"{Users}/{ada.Person}"));
        Assert.Equal(1, (await acme.JsonAsync(HttpMethod.Get, $"{Groups}/{group}")).GetProperty("members").GetArrayLength());
        ada = await AddPersonAsync(acme, "ada");
        Assert.Equal("member----", await AccessAsync(api, acme, ada.User, Guid.Empty, Guid.Empty));
        await PatchAsync(acme, group, $$"""{"op":"add","path":"members","value":[{"value":"{{ada.Person}}"}]}""");

        // Unknown people are refused as a whole, so the directory tries again.
        Assert.Equal(HttpStatusCode.BadRequest, (await acme.SendAsync(HttpMethod.Patch, $"{Groups}/{group}",
            $$"""{"Operations":[{"op":"add","path":"members","value":[{"value":"{{Guid.NewGuid()}}"}]}]}""")).StatusCode);

        // Only owners, and only their own directory's groups.
        var other = await Acme.OpenAsync(api, "other.example");
        using var _other = other;
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Delete, $"{Groups}/{group}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Owner.GetAsync($"/api/v1/organizations/{acme.Id}/directory/groups")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Owner.PostAsync($"/api/v1/organizations/{other.Id}/directory/groups/{group}/preview", new { administrator = true })).StatusCode);
        using var adaSession = await ChoosePasswordAsync(api, "ada@acme.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await adaSession.GetAsync($"/api/v1/organizations/{acme.Id}/directory/groups")).StatusCode);

        // After disconnecting, people keep what they have, and a new directory starts without groups.
        AssertStatus(HttpStatusCode.NoContent, await acme.Owner.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{acme.Id}/directory"));
        await acme.ConnectAsync();
        Assert.Equal(0, (await acme.JsonAsync(HttpMethod.Get, Groups)).GetProperty("totalResults").GetInt32());
        Assert.Equal("administrator----", await AccessAsync(api, acme, ada.User, Guid.Empty, Guid.Empty));
    }

    private static async Task<(string Person, Guid User)> AddPersonAsync(Acme acme, string name)
    {
        var response = await acme.SendAsync(HttpMethod.Post, Users, $$"""{"userName":"{{name}}@acme.example","displayName":"{{name}}"}""");
        AssertStatus(HttpStatusCode.Created, response);
        return ((await JsonAsync(response)).GetProperty("id").GetString()!, (await acme.MembersAsync()).Single(m => m.Name == name).Id);
    }

    private static async Task<string> AddGroupAsync(Acme acme, string name, params string[] people)
    {
        var response = await acme.SendAsync(HttpMethod.Post, Groups, JsonSerializer.Serialize(new { displayName = name, members = people.Select(p => new { value = p }) }));
        AssertStatus(HttpStatusCode.Created, response);
        return (await JsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static async Task PatchAsync(Acme acme, string group, string operation)
    {
        var response = await acme.SendAsync(HttpMethod.Patch, $"{Groups}/{group}", $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operation}}]}""");
        AssertStatus(HttpStatusCode.NoContent, response, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task GiveAsync(Acme acme, string group, object gives)
    {
        var path = $"/api/v1/organizations/{acme.Id}/directory/groups/{group}";
        var version = (await JsonAsync(await acme.Owner.PostAsync(path + "/preview", gives))).GetProperty("version").GetString();
        AssertStatus(HttpStatusCode.OK, await acme.Owner.SendAsync(HttpMethod.Put, path, new { version, gives }));
    }

    /// <summary>Role in the organization, role in the workspace and access group.</summary>
    private static async Task<string> AccessAsync(RuentisApiFactory api, Acme acme, Guid userId, Guid workspaceId, Guid accessGroupId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        var role = (await acme.MembersAsync()).Single(m => m.Id == userId).Role;
        var inWorkspace = (await data.WorkspaceMembers.AsNoTracking().Where(m => m.WorkspaceId == workspaceId && m.UserId == userId).ToListAsync(Ct)).Find(m => m.IsActive);
        var group = await data.AccessGroupMembers.AnyAsync(m => m.GroupId == accessGroupId && m.UserId == userId, Ct) ? "Sellers" : "-";
        return $"{role}-{inWorkspace?.Role.ToString().ToLowerInvariant() ?? "-"}-{group}";
    }
}
