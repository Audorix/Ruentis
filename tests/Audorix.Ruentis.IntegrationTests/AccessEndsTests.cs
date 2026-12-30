using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Notifications;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>
/// Phase 163: who may no longer read a conversation is not sent its messages either, a removal lasts, and nobody
/// hands out rights they do not have.
/// </summary>
public sealed class AccessEndsTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Messages_no_longer_go_to_people_who_were_removed_or_disabled(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dana, danaId) = await SignedInAsync(api, "dana@example.org", "Dana");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        using var _4 = dana;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"), (dana, "dana@example.org"));
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups",
            new { title = "Team", organizationId = org, userIds = new[] { benId, carlId, danaId } }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{group}/messages", new { clientMessageId = "m1", body = "Secret plans" }));
        Assert.Equal(new[] { benId, carlId, danaId }.Order(), await EmailedAsync(api, group));

        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{org}/members/{benId}", null));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().SetDisabledAsync(danaId, true, Ct);
            Assert.DoesNotContain(benId, await scope.ServiceProvider.GetRequiredService<IConversationStore>().ListRecipientsAsync(group, long.MaxValue, Ct));
        }

        Assert.Equal([carlId], await EmailedAsync(api, group));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_support_member_without_access_to_cases_is_not_sent_their_messages(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Support" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { anaId, benId }, enabled = true }));
        using var visitor = api.CreateHttpsClient();
        var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
        visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v1", body = "Need help" }, Ct));
        var conversation = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray().Single().GetProperty("conversationId").GetGuid();

        async Task AssertReachedAsync(params Guid[] expected)
        {
            await using var scope = api.Services.CreateAsyncScope();
            var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
            var visitors = await data.ConversationParticipants.Where(p => p.ConversationId == conversation && p.IsVisitor).Select(p => p.UserId).ToListAsync(Ct);
            var recipients = await scope.ServiceProvider.GetRequiredService<IConversationStore>().ListRecipientsAsync(conversation, long.MaxValue, Ct);
            Assert.Equal(expected.Concat(visitors).Order(), recipients.Order());
            Assert.Equal(expected.Order(), await EmailedAsync(api, conversation));
        }

        var access = $"/api/v1/organizations/{org}/access-control";
        async Task<Guid> GroupAsync(string name, string key, string effect, Guid? member)
        {
            var role = (await JsonAsync(await ana.PostAsync(access + "/roles", new { name, permissions = new[] { new { key, effect } } }))).GetProperty("id").GetGuid();
            var group = (await JsonAsync(await ana.PostAsync(access + "/groups", new { name = name + " group" }))).GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/roles/{role}/groups/{group}"));
            if (member is { } id)
            {
                AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/groups/{group}/members/{id}"));
            }

            return group;
        }

        await AssertReachedAsync(anaId, benId);
        // From here on reading cases is something to be granted.
        var readers = await GroupAsync("Readers", "support.cases.read", "allow", anaId);
        await AssertReachedAsync(anaId);
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/groups/{readers}/members/{benId}"));
        await AssertReachedAsync(anaId, benId);
        await GroupAsync("Not support", "support.access", "deny", benId);
        // The denial is also the first decision about support as a whole: whoever is granted nothing there is out, Ana too.
        await AssertReachedAsync(await AnaMayEnterAsync(ana, org) ? [anaId] : []);

        // Removed: out of the permission groups as well, so an invitation later brings no rights back.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{org}/members/{benId}", null));
        await using var after = api.Services.CreateAsyncScope();
        Assert.False(await after.ServiceProvider.GetRequiredService<RuentisDbContext>().AccessGroupMembers.AnyAsync(m => m.UserId == benId, Ct));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Someone_who_was_removed_does_not_come_back_by_signing_in(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var org = await CreateOrganizationAsync(ana);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var now = DateTimeOffset.UtcNow;
            var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
            var domain = VerifiedOrganizationDomain.Create(Guid.CreateVersion7(), org, "acme.example", "token", now);
            domain.MarkVerified(now);
            data.Add(domain);
            (await data.Organizations.SingleAsync(o => o.Id == org, Ct)).ConfigureAutomaticEnrollment(true, hasVerifiedDomain: true, now);
            await data.SaveChangesAsync(Ct);
        }

        var (eve, eveId) = await SignedInAsync(api, "eve@acme.example", "Eve");
        using var _2 = eve;
        AssertStatus(HttpStatusCode.OK, await eve.GetAsync($"/api/v1/organizations/{org}"));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{org}/members/{eveId}", null));
        AssertStatus(HttpStatusCode.OK, await eve.LoginAsync("eve@acme.example", Password));
        AssertStatus(HttpStatusCode.NotFound, await eve.GetAsync($"/api/v1/organizations/{org}"));

        var invite = await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/invitations", new { email = "eve@acme.example" }));
        AssertStatus(HttpStatusCode.OK, await eve.PostAsync($"/api/v1/organizations/invitations/{invite.GetProperty("id").GetGuid()}/accept"));
        AssertStatus(HttpStatusCode.OK, await eve.GetAsync($"/api/v1/organizations/{org}"));
    }

    [Fact]
    public async Task Delegated_administrators_hand_out_no_more_than_they_have()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var (root, rootId) = await SignedInAsync(api, "root@example.org", "Root");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = root;
        using var _2 = ben;
        await AdministrationTests.GrantAsync(api, rootId, Roles.InstallationAdministrator);
        const string Access = "/api/v1/admin/access-control";
        async Task<Guid> GroupAsync(string name, params string[] keys)
        {
            var role = (await JsonAsync(await root.PostAsync(Access + "/roles", new { name, permissions = keys.Select(key => new { key, effect = "allow" }) }))).GetProperty("id").GetGuid();
            var group = (await JsonAsync(await root.PostAsync(Access + "/groups", new { name = name + " group", description = "" }))).GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await root.PostAsync($"{Access}/roles/{role}/groups/{group}"));
            return group;
        }

        var helpers = await GroupAsync("Helpers", "users.read", "users.manage");
        var auditors = await GroupAsync("Auditors", "audit.read");
        AssertStatus(HttpStatusCode.OK, await root.PostAsync($"{Access}/groups/{helpers}/members/{benId}"));

        AssertStatus(HttpStatusCode.Forbidden, await ben.PostAsync($"{Access}/groups/{auditors}/members/{benId}"));
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"{Access}/groups/{helpers}/members/{rootId}"));
        AssertStatus(HttpStatusCode.Forbidden, await ben.PostAsync($"/api/v1/admin/users/{benId}/roles", new { role = Roles.InstallationAdministrator }));
        AssertStatus(HttpStatusCode.Forbidden, await ben.SendAsync(HttpMethod.Delete, $"/api/v1/admin/users/{rootId}/roles/{Roles.InstallationAdministrator}", null));

        // In an organization: a member who manages members invites members, not administrators.
        var org = await CreateOrganizationAsync(root, (ben, "ben@example.org"));
        var access = $"/api/v1/organizations/{org}/access-control";
        var memberRole = (await JsonAsync(await root.PostAsync(access + "/roles",
            new { name = "Members", permissions = new[] { new { key = "organization.members.manage", effect = "allow" } } }))).GetProperty("id").GetGuid();
        var memberGroup = (await JsonAsync(await root.PostAsync(access + "/groups", new { name = "People" }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await root.PostAsync($"{access}/roles/{memberRole}/groups/{memberGroup}"));
        AssertStatus(HttpStatusCode.OK, await root.PostAsync($"{access}/groups/{memberGroup}/members/{benId}"));
        AssertStatus(HttpStatusCode.Forbidden, await ben.PostAsync($"/api/v1/organizations/{org}/invitations", new { email = "ben2@example.org", role = "administrator" }));
        Assert.True((await ben.PostAsync($"/api/v1/organizations/{org}/invitations", new { email = "ben2@example.org", role = "member" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Guessing_the_password_from_inside_a_session_locks_the_account()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        async Task<string> TryAsync()
        {
            var response = await ana.PostAsync("/api/v1/users/me/password", new { currentPassword = "a wrong guess", newPassword = "a much better password" });
            Assert.False(response.IsSuccessStatusCode);
            return await response.Content.ReadAsStringAsync(Ct);
        }

        Assert.Contains("password_incorrect", await TryAsync(), StringComparison.Ordinal);
        for (var i = 0; i < 20; i++)
        {
            if ((await TryAsync()).Contains("locked", StringComparison.Ordinal))
            {
                using var other = new ApiSession(api.CreateHttpsClient());
                Assert.False((await other.LoginAsync("ana@example.org", Password)).IsSuccessStatusCode);
                return;
            }
        }

        Assert.Fail("The account was never locked.");
    }

    private static async Task<bool> AnaMayEnterAsync(ApiSession ana, Guid org) =>
        (await ana.GetAsync($"/api/v1/organizations/{org}/support")).IsSuccessStatusCode;

    /// <summary>Who would be emailed about the conversation's unread messages.</summary>
    private static async Task<IEnumerable<Guid>> EmailedAsync(RuentisApiFactory api, Guid conversationId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var now = DateTimeOffset.UtcNow;
        return (await scope.ServiceProvider.GetRequiredService<INotificationStore>().ListPendingEmailAsync(now.AddDays(-1), now.AddMinutes(1), 100, Ct))
            .Where(n => n.ConversationId == conversationId).Select(n => n.UserId).Distinct().Order().ToList();
    }
}
