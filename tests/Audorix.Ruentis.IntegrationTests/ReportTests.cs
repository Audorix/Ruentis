using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>
/// Reports of messages and people (Phase 131, owner decisions of 2026-12-27): who reviews them, what
/// reviewers see and can do, how long a report is kept, and that people you blocked do not notify you.
/// </summary>
public sealed class ReportTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Reports_from_an_organization_go_to_its_managers_with_a_copy_of_the_message(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (root, rootId) = await SignedInAsync(api, "root@example.org", "Root");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        using var _4 = root;
        await GrantAdministratorAsync(api, rootId);
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"));
        // Only Ben and Carl take part: the owner reviews without seeing the conversation.
        var group = await GroupAsync(ben, org, carlId);
        var message = await SendAsync(carl, group, "You are an idiot");

        var changes = Channel.CreateUnbounded<int>();
        await using var anaHub = await HubDevice.ConnectAsync(api, "ana@example.org");
        anaHub.Hub.On<Contracts.V1.Realtime.ReportsChangedEvent>("ReportsChanged", e => changes.Writer.TryWrite(e.Version));

        var report = new { conversationId = group, messageId = message, reason = "harassment", comment = "  Third time this week " };
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/reports", report));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/reports", report)); // the open report stands
        Assert.Equal(1, await changes.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct));

        // Refused: your own message, an unknown reason, a conversation you are not in, a member's review.
        Assert.Equal("cannot_report_self", await ErrorCodeAsync(await carl.PostAsync("/api/v1/reports", report)));
        AssertStatus(HttpStatusCode.BadRequest, await ben.PostAsync("/api/v1/reports", new { conversationId = group, messageId = message, reason = "boring" }));
        AssertStatus(HttpStatusCode.NotFound, await root.PostAsync("/api/v1/reports", report));
        AssertStatus(HttpStatusCode.Forbidden, await ben.GetAsync($"/api/v1/organizations/{org}/reports"));
        AssertStatus(HttpStatusCode.Forbidden, await ana.GetAsync("/api/v1/admin/reports"));

        // The author edits it afterwards: reviewers still see what was reported.
        AssertStatus(HttpStatusCode.OK, await carl.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/messages/{message}", new { body = "Have a nice day" }));
        var page = await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/reports"));
        Assert.Equal((1, 1), (page.GetProperty("total").GetInt32(), page.GetProperty("open").GetInt32()));
        var item = page.GetProperty("items")[0];
        Assert.Equal("You are an idiot", item.GetProperty("message").GetProperty("body").GetString());
        Assert.Equal(("harassment", "Third time this week"), (item.GetProperty("reason").GetString(), item.GetProperty("comment").GetString()));
        Assert.Equal(("Ben", "Carl"), (Name(item, "reporter"), Name(item, "reported")));
        Assert.True(item.GetProperty("canDeleteMessage").GetBoolean());
        Assert.True(item.GetProperty("canRemoveMember").GetBoolean());
        Assert.False(item.GetProperty("canDisableAccount").GetBoolean());

        // The count follows; the installation does not get it, because Carl is an ordinary member.
        Assert.Equal(1, (await JsonAsync(await ana.GetAsync("/api/v1/reports/open"))).GetProperty("organizations")[0].GetProperty("open").GetInt32());
        Assert.Equal(0, (await JsonAsync(await root.GetAsync("/api/v1/admin/reports"))).GetProperty("total").GetInt32());
        Assert.Equal(0, (await JsonAsync(await ben.GetAsync("/api/v1/reports/open"))).GetProperty("organizations").GetArrayLength());

        // Delete the message, remove the person, close with a note.
        var path = $"/api/v1/organizations/{org}/reports/{item.GetProperty("id").GetGuid()}";
        var afterDelete = await JsonAsync(await ana.PostAsync($"{path}/delete-message"));
        Assert.Equal((true, false), (afterDelete.GetProperty("messageDeleted").GetBoolean(), afterDelete.GetProperty("canDeleteMessage").GetBoolean()));
        AssertStatus(HttpStatusCode.NotFound, await ana.PostAsync($"{path}/delete-message"));
        var history = await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{group}/history"));
        Assert.Contains(history.GetProperty("items").EnumerateArray(), e => e.GetProperty("id").GetGuid() == message && e.GetProperty("deletedAtUtc").ValueKind == JsonValueKind.String);

        var afterRemoval = await JsonAsync(await ana.PostAsync($"{path}/remove-member"));
        Assert.Equal((true, false), (afterRemoval.GetProperty("memberRemoved").GetBoolean(), afterRemoval.GetProperty("canRemoveMember").GetBoolean()));
        AssertStatus(HttpStatusCode.NotFound, await carl.GetAsync($"/api/v1/conversations/{group}"));

        var closed = await JsonAsync(await ana.PostAsync($"{path}/close", new { note = "Removed after a warning" }));
        Assert.Equal(("Ana", "Removed after a warning"), (Name(closed, "closedBy"), closed.GetProperty("closeNote").GetString()));
        Assert.Equal("report_closed", await ErrorCodeAsync(await ana.PostAsync($"{path}/close", new { note = (string?)null })));
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/reports"))).GetProperty("total").GetInt32());
        Assert.Equal(1, (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/reports?state=closed"))).GetProperty("total").GetInt32());

        // The audit log says who did what about whom, not who reported.
        var log = await (await root.GetAsync("/api/v1/admin/audit?action=report.")).Content.ReadAsStringAsync(Ct);
        Assert.Contains("report.member_removed", log, StringComparison.Ordinal);
        Assert.Contains(carlId.ToString(), log, StringComparison.Ordinal);
        Assert.DoesNotContain(benId.ToString(), log, StringComparison.Ordinal);
        Assert.Contains(anaId.ToString(), log, StringComparison.Ordinal);

        // Erased 90 days after closing.
        Assert.Equal(0, await RetentionAsync(api, TimeSpan.FromDays(89)));
        Assert.Equal(1, await RetentionAsync(api, TimeSpan.FromDays(91)));

        // So late, the sign-in has been erased too.
        AssertStatus(HttpStatusCode.OK, await ana.LoginAsync("ana@example.org", Password));
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/reports?state=closed"))).GetProperty("total").GetInt32());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Personal_reports_and_reports_about_managers_go_to_the_installation(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (root, rootId) = await SignedInAsync(api, "root@example.org", "Root");
        var (eve, eveId) = await SignedInAsync(api, "eve@example.org", "Eve");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = root;
        using var _4 = eve;
        await GrantAdministratorAsync(api, rootId);
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));

        // Ben reports the only owner: they never see it, the installation does.
        var group = await GroupAsync(ben, org, anaId);
        var message = await SendAsync(ana, group, "Do it or else");
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/reports", new { conversationId = group, messageId = message, reason = "violence" }));
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/reports"))).GetProperty("open").GetInt32());
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync("/api/v1/reports/open"))).GetProperty("organizations").GetArrayLength());

        // A person: only somebody you have a reason to know.
        Assert.Equal("user_not_found", await ErrorCodeAsync(await ben.PostAsync("/api/v1/reports", new { userId = eveId, reason = "spam" })));
        AssertStatus(HttpStatusCode.OK, await eve.PostAsync("/api/v1/contacts/requests", new { userId = benId }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/reports", new { userId = eveId, reason = "spam" }));

        var list = (await JsonAsync(await root.GetAsync("/api/v1/admin/reports"))).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["Ana", "Eve"], list.Select(i => Name(i, "reported")));
        Assert.Equal("Acme", list[0].GetProperty("organizationName").GetString());
        Assert.Equal(JsonValueKind.Null, list[1].GetProperty("message").ValueKind);
        Assert.Equal(2, (await JsonAsync(await root.GetAsync("/api/v1/reports/open"))).GetProperty("installation").GetInt32());

        // Disabling the account signs the person out.
        var disabled = await JsonAsync(await root.PostAsync($"/api/v1/admin/reports/{list[1].GetProperty("id").GetGuid()}/disable-account"));
        Assert.Equal((true, false), (disabled.GetProperty("accountDisabled").GetBoolean(), disabled.GetProperty("canDisableAccount").GetBoolean()));
        AssertStatus(HttpStatusCode.Unauthorized, await eve.GetAsync("/api/v1/users/me"));

        // Deleting the organization does not make the report about its owner disappear.
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        await scope.ServiceProvider.GetRequiredService<Application.Organizations.IOrganizationRemoval>().DeleteAsync(org, Ct);
        var kept = await context.AbuseReports.AsNoTracking().SingleAsync(r => r.ReportedUserId == anaId, Ct);
        Assert.Null(kept.OrganizationId);
        Assert.True(kept.ForInstallation);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task People_you_blocked_send_you_no_mentions_or_emails_from_groups(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new()
        {
            ["Notifications:EmailDelay"] = "00:00:00",
            ["Notifications:DispatchInterval"] = "00:00:00.200",
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"));
        var group = await GroupAsync(ana, org, benId, carlId);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync($"/api/v1/contacts/{carlId}/block"));

        AssertStatus(HttpStatusCode.Created, await carl.PostAsync($"/api/v1/conversations/{group}/messages",
            new { clientMessageId = "c1", body = "Hello @Ben and @Ana", mentionUserIds = new[] { benId, anaId } }));

        // Ana hears about it; Ben, who blocked Carl, does not. The message itself is still in the group.
        for (var i = 0; api.Emails.To("ana@example.org", "unread-messages").Count == 0; i++)
        {
            Assert.True(i < 300, "Ana got no email.");
            await Task.Delay(100, Ct);
        }

        Assert.Empty(api.Emails.To("ben@example.org", "unread-messages"));
        Assert.Contains("Hello", await (await ben.GetAsync($"/api/v1/conversations/{group}/history")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        await using var scope = api.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<Application.Conversations.IConversationStore>();
        Assert.Equal(1, await store.CountUnreadMentionsAsync(anaId, Ct));
        Assert.Equal(0, await store.CountUnreadMentionsAsync(benId, Ct));
    }

    private static string? Name(JsonElement item, string person) => item.GetProperty(person).GetProperty("displayName").GetString();

    private static async Task<int> RetentionAsync(RuentisApiFactory api, TimeSpan later)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<DataRetentionService>().ApplyAsync(DateTimeOffset.UtcNow + later, Ct)).Reports;
    }

    private static async Task GrantAdministratorAsync(RuentisApiFactory api, Guid userId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(userId, Roles.InstallationAdministrator, Ct);
    }

    private static async Task<Guid> GroupAsync(ApiSession owner, Guid organizationId, params Guid[] members) =>
        (await JsonAsync(await owner.PostAsync("/api/v1/conversations/groups", new { title = "Launch", organizationId, userIds = members }))).GetProperty("id").GetGuid();

    private static async Task<Guid> SendAsync(ApiSession author, Guid conversationId, string body) =>
        (await JsonAsync(await author.PostAsync($"/api/v1/conversations/{conversationId}/messages", new { clientMessageId = Guid.NewGuid().ToString("N"), body }))).GetProperty("id").GetGuid();
}
