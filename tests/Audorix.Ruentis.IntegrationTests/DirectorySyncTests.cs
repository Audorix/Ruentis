using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 164: a directory such as Microsoft Entra ID or Okta manages the members of an organization.</summary>
public sealed partial class DirectorySyncTests
{
    private const string Users = "/api/scim/v2/Users";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Entra_ID_adds_changes_switches_off_and_brings_back_a_person(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;

        // "Test connection" looks for somebody who does not exist.
        var nobody = await acme.JsonAsync(HttpMethod.Get, $"{Users}?filter=externalId+eq+%22{Guid.NewGuid()}%22");
        Assert.Equal((0, 1, 0), (nobody.GetProperty("totalResults").GetInt32(), nobody.GetProperty("startIndex").GetInt32(), nobody.GetProperty("Resources").GetArrayLength()));

        var response = await acme.SendAsync(HttpMethod.Post, Users, """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"externalId":"ada","userName":"ada@acme.example","active":true,"addresses":null,
             "displayName":"Ada Byron","emails":[{"type":"work","value":"ada@acme.example","primary":true}],"name":{"familyName":"Byron","givenName":"Ada"}}
            """);
        AssertStatus(HttpStatusCode.Created, response);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType!.MediaType);
        var ada = await JsonAsync(response);
        var id = ada.GetProperty("id").GetString()!;
        Assert.EndsWith($"{Users}/{id}", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal(("ada", "Ada Byron", "Byron", true),
            (ada.GetProperty("externalId").GetString(), ada.GetProperty("displayName").GetString(), ada.GetProperty("name").GetProperty("familyName").GetString(), ada.GetProperty("active").GetBoolean()));
        Assert.Equal(1, (await acme.JsonAsync(HttpMethod.Get, $"{Users}?filter=userName%20eq%20%22ADA@acme.example%22")).GetProperty("totalResults").GetInt32());

        // A member in the first workspace, without an email about it. Ada chooses a password like anybody who forgot theirs.
        var member = Assert.Single(await acme.MembersAsync(), m => m.Name == "Ada Byron");
        Assert.Equal("member", member.Role);
        Assert.Empty(api.Emails.To("ada@acme.example", "email-confirmation"));
        using var session = await ChoosePasswordAsync(api, "ada@acme.example");
        Assert.Equal("General", (await JsonAsync(await session.GetAsync($"/api/v1/organizations/{acme.Id}/workspaces")))[0].GetProperty("name").GetString());

        // Married, in the words of Entra ID.
        var renamed = await acme.JsonAsync(HttpMethod.Patch, $"{Users}/{id}", """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"Replace","path":"displayName","value":"Ada Lovelace"},
             {"op":"Replace","path":"name.familyName","value":"Lovelace"},{"op":"Add","path":"title","value":"Analyst"}]}
            """);
        Assert.Equal(("Ada Lovelace", true), (renamed.GetProperty("displayName").GetString(), renamed.GetProperty("active").GetBoolean()));
        Assert.Contains(await acme.MembersAsync(), m => m.Name == "Ada Lovelace");

        // She leaves: no membership, no session, and the account cannot sign in any more.
        var channel = (await JsonAsync(await acme.Owner.PostAsync("/api/v1/conversations/groups", new { title = "Team", userIds = new[] { member.Id }, organizationId = acme.Id })));
        var conversation = channel.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync($"/api/v1/conversations/{conversation}/history")).StatusCode);
        const string Off = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"Replace","path":"active","value":"False"}]}""";
        var off = await acme.JsonAsync(HttpMethod.Patch, $"{Users}/{id}", Off);
        Assert.False(off.GetProperty("active").GetBoolean());
        Assert.NotEqual(renamed.GetProperty("meta").GetProperty("lastModified").GetString(), off.GetProperty("meta").GetProperty("lastModified").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/v1/users/me")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await session.LoginAsync("ada@acme.example", Password)).StatusCode);
        Assert.DoesNotContain(await acme.MembersAsync(), m => m.Name == "Ada Lovelace");
        AssertStatus(HttpStatusCode.OK, await acme.SendAsync(HttpMethod.Patch, $"{Users}/{id}", Off)); // Sent twice.
        Assert.False((await acme.JsonAsync(HttpMethod.Get, $"{Users}/{id}")).GetProperty("active").GetBoolean());

        // She comes back: the same account, but not the conversations.
        var back = await acme.JsonAsync(HttpMethod.Patch, $"{Users}/{id}", Off.Replace("False", "True", StringComparison.Ordinal));
        Assert.True(back.GetProperty("active").GetBoolean());
        AssertStatus(HttpStatusCode.OK, await session.LoginAsync("ada@acme.example", Password));
        Assert.Equal(member.Id, Assert.Single(await acme.MembersAsync(), m => m.Name == "Ada Lovelace").Id);
        Assert.Equal(HttpStatusCode.NotFound, (await session.GetAsync($"/api/v1/conversations/{conversation}/history")).StatusCode);

        // Deleted in the directory, then hired again as a new person there.
        AssertStatus(HttpStatusCode.NoContent, await acme.SendAsync(HttpMethod.Delete, $"{Users}/{id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await acme.SendAsync(HttpMethod.Get, $"{Users}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/v1/users/me")).StatusCode);
        AssertStatus(HttpStatusCode.Created, await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"ada@acme.example","displayName":"Ada King"}"""));
        Assert.Equal(member.Id, Assert.Single(await acme.MembersAsync(), m => m.Name == "Ada King").Id);
        AssertStatus(HttpStatusCode.OK, await session.LoginAsync("ada@acme.example", Password));

        await using var scope = api.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().AuditEntries.AsNoTracking()
            .Where(a => a.Action.StartsWith("organization.directory")).OrderBy(a => a.Id).Select(a => a.Action.Substring("organization.directory_".Length)).ToListAsync(Ct);
        Assert.Equal(["connected", "member_added", "member_removed", "member_added", "member_removed", "member_added"], audit);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Okta_checks_creates_replaces_and_switches_off(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;
        Assert.Equal(0, (await acme.JsonAsync(HttpMethod.Get, $"{Users}?startIndex=1&count=2")).GetProperty("totalResults").GetInt32());
        for (var i = 1; i <= 3; i++)
        {
            AssertStatus(HttpStatusCode.Created, await acme.SendAsync(HttpMethod.Post, Users, Body(i, true)));
        }

        var duplicate = await acme.SendAsync(HttpMethod.Post, Users, Body(1, true));
        var error = await JsonAsync(duplicate);
        Assert.Equal((HttpStatusCode.Conflict, "409", "uniqueness"), (duplicate.StatusCode, error.GetProperty("status").GetString(), error.GetProperty("scimType").GetString()));

        var second = await acme.JsonAsync(HttpMethod.Get, $"{Users}?startIndex=3&count=2");
        Assert.Equal((3, 3, 1), (second.GetProperty("totalResults").GetInt32(), second.GetProperty("startIndex").GetInt32(), second.GetProperty("itemsPerPage").GetInt32()));
        var person = second.GetProperty("Resources")[0];
        Assert.Equal("p3@acme.example", person.GetProperty("userName").GetString());
        var path = $"{Users}/{person.GetProperty("id").GetString()}";

        // The password it sends is a placeholder and is not used.
        using var guess = new ApiSession(api.CreateHttpsClient());
        Assert.NotEqual(HttpStatusCode.OK, (await guess.LoginAsync("p3@acme.example", "placeholder-1234")).StatusCode);

        Assert.Equal("Changed", (await acme.JsonAsync(HttpMethod.Put, path, Body(3, true).Replace("Person 3", "Changed", StringComparison.Ordinal))).GetProperty("displayName").GetString());
        Assert.False((await acme.JsonAsync(HttpMethod.Put, path, Body(3, false))).GetProperty("active").GetBoolean());
        Assert.True((await acme.JsonAsync(HttpMethod.Put, path, Body(3, true))).GetProperty("active").GetBoolean());
        Assert.False((await acme.JsonAsync(HttpMethod.Patch, path, """{"Operations":[{"op":"replace","value":{"active":false}}]}""")).GetProperty("active").GetBoolean());
        Assert.Equal(["Person 1", "Person 2"], (await acme.MembersAsync()).Where(m => m.Role == "member").Select(m => m.Name).Order(StringComparer.Ordinal));

        // Somebody sent as inactive gets no account until they are switched on.
        var later = await JsonAsync(await acme.SendAsync(HttpMethod.Post, Users, Body(4, false)));
        Assert.False(later.GetProperty("active").GetBoolean());
        Assert.False(await HasAccountAsync(api, "p4@acme.example"));
        Assert.True((await acme.JsonAsync(HttpMethod.Put, $"{Users}/{later.GetProperty("id").GetString()}", Body(4, true))).GetProperty("active").GetBoolean());
        Assert.True(await HasAccountAsync(api, "p4@acme.example"));

        static string Body(int number, bool active) => $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"p{{number}}@acme.example","name":{"givenName":"Person","familyName":"{{number}}"},
             "emails":[{"primary":true,"value":"p{{number}}@acme.example","type":"work"}],"displayName":"Person {{number}}","locale":"en-US","externalId":"00u{{number}}",
             "groups":[],"password":"placeholder-1234","active":{{(active ? "true" : "false")}}}
            """;
    }

    [Fact]
    public async Task Accounts_that_were_there_before_belong_to_the_person()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;
        var (grace, graceId) = await SignedInAsync(api, "grace@acme.example", "Grace");
        using var _grace = grace;
        var elsewhere = await CreateOrganizationAsync(grace);

        // She becomes a member. The directory neither renames her nor learns what she is called.
        var added = await JsonAsync(await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"grace@acme.example","displayName":"Hopper, G."}"""));
        Assert.Equal(graceId, Assert.Single(await acme.MembersAsync(), m => m.Name == "Grace").Id);
        Assert.DoesNotContain("\"Grace\"", added.GetRawText(), StringComparison.Ordinal);

        // She leaves Acme: signed out, but the account and her own organization stay.
        AssertStatus(HttpStatusCode.NoContent, await acme.SendAsync(HttpMethod.Delete, $"{Users}/{added.GetProperty("id").GetString()}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await grace.GetAsync("/api/v1/users/me")).StatusCode);
        AssertStatus(HttpStatusCode.OK, await grace.LoginAsync("grace@acme.example", Password));
        Assert.Equal(HttpStatusCode.OK, (await grace.GetAsync($"/api/v1/organizations/{elsewhere}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await grace.GetAsync($"/api/v1/organizations/{acme.Id}")).StatusCode);

        // An account the directory made, now used elsewhere too, is not disabled either.
        var joan = await JsonAsync(await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"joan@acme.example"}"""));
        using var joanSession = await ChoosePasswordAsync(api, "joan@acme.example");
        await CreateOrganizationAsync(joanSession);
        AssertStatus(HttpStatusCode.NoContent, await acme.SendAsync(HttpMethod.Delete, $"{Users}/{joan.GetProperty("id").GetString()}"));
        AssertStatus(HttpStatusCode.OK, await joanSession.LoginAsync("joan@acme.example", Password));

        // Once her account is erased, the directory's record of her is gone too.
        AssertStatus(HttpStatusCode.Created, await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"grace@acme.example","displayName":"Hopper, G."}"""));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<Application.Identity.IAccountErasure>().EraseAsync(graceId, DateTimeOffset.UtcNow, Ct);
            Assert.False(await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().DirectoryPeople.AnyAsync(p => p.UserId == graceId || p.NormalizedUserName == "GRACE@ACME.EXAMPLE", Ct));
        }

        // Someone who registered a colleague's address without confirming it does not get in.
        using var mallory = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.Accepted, await mallory.PostAsync("/api/v1/auth/register", new { email = "alan@acme.example", password = Password, displayName = "Mallory", captchaToken = "t" }));
        Assert.Equal(HttpStatusCode.Conflict, (await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"alan@acme.example"}""")).StatusCode);
        Assert.DoesNotContain(await acme.MembersAsync(), m => m.Name == "Mallory");
    }

    [Fact]
    public async Task A_directory_stays_within_its_domain_its_organization_and_the_rules()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;
        var other = await Acme.OpenAsync(api, "other.example");
        using var _other = other;

        foreach (var body in new[] { """{"userName":"eve@other.example"}""", """{"userName":"eve"}""", """{"userName":"eve@sub.acme.example"}""", """{"displayName":"Eve"}""", "[]", "{" })
        {
            var refused = await acme.SendAsync(HttpMethod.Post, Users, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("urn:ietf:params:scim:api:messages:2.0:Error", (await JsonAsync(refused)).GetProperty("schemas")[0].GetString());
        }

        var person = (await JsonAsync(await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"eve@acme.example"}"""))).GetProperty("id").GetString();
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Delete })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(method, $"{Users}/{person}")).StatusCode);
        }

        Assert.Equal(0, (await other.JsonAsync(HttpMethod.Get, Users)).GetProperty("totalResults").GetInt32());
        Assert.Equal("invalidFilter", (await JsonAsync(await acme.SendAsync(HttpMethod.Get, $"{Users}?filter=title%20eq%20%22x%22"))).GetProperty("scimType").GetString());

        // The only owner stays, so nobody locks the organization out.
        var owner = (await JsonAsync(await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"owner@acme.example"}"""))).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.Conflict, (await acme.SendAsync(HttpMethod.Delete, $"{Users}/{owner}")).StatusCode);
        Assert.Contains(await acme.MembersAsync(), m => m.Role == "owner");

        // The token opens nothing else, and a person's sign-in does not open this.
        foreach (var path in new[] { "/api/v1/users/me", $"/api/v1/organizations/{acme.Id}", "/api/v1/integration/cases" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await acme.SendAsync(HttpMethod.Get, path)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await acme.Owner.GetAsync(Users)).StatusCode);
        foreach (var path in new[] { "ServiceProviderConfig", "ResourceTypes", "ResourceTypes/User", "Schemas", "Schemas/urn:ietf:params:scim:schemas:core:2.0:User", "Groups" })
        {
            AssertStatus(HttpStatusCode.OK, await acme.SendAsync(HttpMethod.Get, "/api/scim/v2/" + path));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await acme.SendAsync(HttpMethod.Get, "/api/scim/v2/Bulk")).StatusCode);
    }

    [Fact]
    public async Task Owners_connect_replace_the_token_and_disconnect()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var acme = await Acme.OpenAsync(api);
        using var _ = acme;
        var path = $"/api/v1/organizations/{acme.Id}/directory";
        var (admin, adminId) = await SignedInAsync(api, "admin@example.org", "Admin");
        using var _admin = admin;
        var invitation = await JsonAsync(await acme.Owner.PostAsync($"/api/v1/organizations/{acme.Id}/invitations", new { email = "admin@example.org", role = "administrator" }));
        AssertStatus(HttpStatusCode.OK, await admin.PostAsync($"/api/v1/organizations/invitations/{invitation.GetProperty("id").GetGuid()}/accept"));

        // The token can remove owners, so an administrator cannot have one.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(path + "/token")).StatusCode);

        AssertStatus(HttpStatusCode.Created, await acme.SendAsync(HttpMethod.Post, Users, """{"userName":"ada@acme.example"}"""));
        var view = await JsonAsync(await acme.Owner.GetAsync(path));
        Assert.Equal((true, 1, true), (view.GetProperty("connected").GetBoolean(), view.GetProperty("people").GetInt32(), view.GetProperty("canCreateAccounts").GetBoolean()));
        Assert.EndsWith("/api/scim/v2", view.GetProperty("address").GetString(), StringComparison.Ordinal);
        Assert.NotEqual(JsonValueKind.Null, view.GetProperty("lastUsedAtUtc").ValueKind);
        Assert.DoesNotContain(acme.Token, view.GetRawText(), StringComparison.Ordinal);

        var old = acme.Token;
        await acme.ConnectAsync();
        AssertStatus(HttpStatusCode.OK, await acme.SendAsync(HttpMethod.Get, Users));
        Assert.Equal(HttpStatusCode.Unauthorized, (await acme.SendAsync(HttpMethod.Get, Users, token: old)).StatusCode);
        AssertStatus(HttpStatusCode.NoContent, await acme.Owner.SendAsync(HttpMethod.Delete, path));
        var refused = await acme.SendAsync(HttpMethod.Get, Users);
        Assert.Equal((HttpStatusCode.Unauthorized, "401"), (refused.StatusCode, (await JsonAsync(refused)).GetProperty("status").GetString()));
        Assert.Contains(await acme.MembersAsync(), m => m.Name == "ada");

        var empty = await CreateOrganizationAsync(acme.Owner);
        Assert.Equal("directory_requires_verified_domain", await ErrorCodeAsync(await acme.Owner.PostAsync($"/api/v1/organizations/{empty}/directory/token")));
    }

    [Theory]
    [InlineData("invitation", HttpStatusCode.Created)]
    [InlineData("closed", HttpStatusCode.Forbidden)]
    public async Task Registration_by_invitation_leaves_new_accounts_to_the_directory_and_closed_registration_does_not(string mode, HttpStatusCode expected)
    {
        await using var db = new SqliteTestDatabase();
        string token;
        await using (var api = await StartAsync(db))
        {
            var acme = await Acme.OpenAsync(api);
            using var _ = acme;
            token = acme.Token;
        }

        await using var strict = await StartAsync(db, new() { ["Identity:RegistrationMode"] = mode });
        using var directory = strict.CreateHttpsClient();
        Assert.Equal(expected, (await Acme.SendAsync(directory, token, HttpMethod.Post, Users, """{"userName":"new@acme.example"}""")).StatusCode);
        Assert.Equal(expected == HttpStatusCode.Created, await HasAccountAsync(strict, "new@acme.example"));
    }

    private static async Task<bool> HasAccountAsync(RuentisApiFactory api, string email)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().Users.AnyAsync(u => u.Email == email, Ct);
    }

    /// <summary>"Forgot your password?", then signed in with the new one.</summary>
    private static async Task<ApiSession> ChoosePasswordAsync(RuentisApiFactory api, string email)
    {
        var session = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.Accepted, await session.PostAsync("/api/v1/auth/forgot-password", new { email, captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink(email, "password-reset", "reset-password");
        AssertStatus(HttpStatusCode.NoContent, await session.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = Password }));
        AssertStatus(HttpStatusCode.OK, await session.LoginAsync(email, Password));
        return session;
    }

    /// <summary>An organization with a verified domain and a connected directory.</summary>
    private sealed class Acme(ApiSession owner, HttpClient directory, Guid id) : IDisposable
    {
        public ApiSession Owner => owner;

        public Guid Id => id;

        public string Token { get; private set; } = string.Empty;

        public static async Task<Acme> OpenAsync(RuentisApiFactory api, string domain = "acme.example")
        {
            var (owner, _) = await SignedInAsync(api, $"owner@{domain}", "Owner");
            var id = await CreateOrganizationAsync(owner);
            await using (var scope = api.Services.CreateAsyncScope())
            {
                var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
                var verified = VerifiedOrganizationDomain.Create(Guid.CreateVersion7(), id, domain, "token", DateTimeOffset.UtcNow);
                verified.MarkVerified(DateTimeOffset.UtcNow);
                data.Add(verified);
                await data.SaveChangesAsync(Ct);
            }

            var acme = new Acme(owner, api.CreateHttpsClient(), id);
            await acme.ConnectAsync();
            return acme;
        }

        public async Task ConnectAsync()
        {
            var response = await owner.PostAsync($"/api/v1/organizations/{id}/directory/token");
            AssertStatus(HttpStatusCode.OK, response);
            Token = (await ApiSession.JsonAsync(response)).GetProperty("token").GetString()!;
        }

        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? body = null, string? token = null) => SendAsync(directory, token ?? Token, method, path, body);

        public static async Task<HttpResponseMessage> SendAsync(HttpClient client, string token, HttpMethod method, string path, string? body)
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/scim+json");
            return await client.SendAsync(request, Ct);
        }

        public async Task<JsonElement> JsonAsync(HttpMethod method, string path, string? body = null)
        {
            var response = await SendAsync(method, path, body);
            AssertStatus(HttpStatusCode.OK, response, await response.Content.ReadAsStringAsync(Ct));
            return await ApiSession.JsonAsync(response);
        }

        public async Task<List<(Guid Id, string Name, string Role)>> MembersAsync() =>
            (await ApiSession.JsonAsync(await owner.GetAsync($"/api/v1/organizations/{id}/members"))).GetProperty("members").EnumerateArray()
                .Select(m => (m.GetProperty("user").GetProperty("id").GetGuid(), m.GetProperty("user").GetProperty("displayName").GetString()!, m.GetProperty("role").GetString()!)).ToList();

        public void Dispose()
        {
            owner.Dispose();
            directory.Dispose();
        }
    }
}
