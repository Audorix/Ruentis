using System.Globalization;
using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Realtime;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Requiring two-step sign-in and helping people who lost their phone (Phase 156).</summary>
public sealed class TwoStepRuleTests
{
    private const string Ada = "ada@example.org";
    private const string Ben = "ben@example.org";
    private const string TwoStepPath = "/api/v1/users/me/two-step";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_organization_gives_its_members_time_and_then_holds_them_back(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (ada, _) = await SignedInAsync(api, Ada, "Ada");
        var (ben, benId) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = ada;
        using var _2 = ben;
        AssertStatus(HttpStatusCode.OK, await ben.LoginAsync(Ben, Password, rememberMe: true));
        var organizationId = await CreateOrganizationAsync(ada, (ben, Ben));
        var rule = $"/api/v1/organizations/{organizationId}/two-step";
        var tomorrow = Day(clock, 1);

        // Only those who manage the organization, and only when they use it themselves.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, rule, new { required = true, from = tomorrow })).StatusCode);
        Assert.Equal("two_step_yourself_first", await ErrorCodeAsync(await ada.SendAsync(HttpMethod.Put, rule, new { required = true, from = tomorrow })));
        var (key, _) = await TwoStepTests.EnableAsync(ada, clock);
        Assert.Equal("validation_failed", await ErrorCodeAsync(await ada.SendAsync(HttpMethod.Put, rule, new { required = true })));
        var saved = await JsonAsync(await ada.SendAsync(HttpMethod.Put, rule, new { required = true, from = tomorrow }));
        Assert.Equal(tomorrow, saved.GetProperty("twoStepFrom").GetString());
        Assert.True(saved.GetProperty("twoStepByProvider").GetBoolean());

        // Before the day: everything works, and the person is told.
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));
        var notice = (await MeAsync(ben)).GetProperty("twoStepRule");
        Assert.Equal("setUp", notice.GetProperty("action").GetString());
        Assert.Equal(tomorrow, notice.GetProperty("from").GetString());
        Assert.False(notice.GetProperty("appBlocked").GetBoolean());
        Assert.Equal("Acme", notice.GetProperty("organizations")[0].GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, (await MeAsync(ada)).GetProperty("twoStepRule").ValueKind);

        // Who uses it is for those who manage members.
        var members = (await JsonAsync(await ada.GetAsync($"/api/v1/organizations/{organizationId}/members"))).GetProperty("members").EnumerateArray()
            .ToDictionary(m => m.GetProperty("user").GetProperty("displayName").GetString()!, m => m.GetProperty("twoStep").GetString());
        Assert.Equal(("on", "off"), (members["Ada"], members["Ben"]));
        Assert.All((await JsonAsync(await ben.GetAsync($"/api/v1/organizations/{organizationId}/members"))).GetProperty("members").EnumerateArray(),
            m => Assert.Equal(JsonValueKind.Null, m.GetProperty("twoStep").ValueKind));

        // From the day on: only the own account. That also ends a connection that was open.
        await using var device = await HubDevice.ConnectAsync(api, Ben);
        clock.Advance(TimeSpan.FromDays(1));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<RealtimeService>().CloseRevokedSessionsAsync(Ct);
        }

        await device.Closed.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        foreach (var path in new[] { "/api/v1/conversations", "/api/v1/organizations", $"/api/v1/organizations/{organizationId}/members", "/api/v1/contacts", "/hubs/chat" })
        {
            var refused = await ben.GetAsync(path);
            AssertStatus(HttpStatusCode.Forbidden, refused);
            Assert.Equal("two_step_setup_required", await ErrorCodeAsync(refused));
        }

        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/auth/sessions"));
        Assert.True((await MeAsync(ben)).GetProperty("twoStepRule").GetProperty("appBlocked").GetBoolean());

        // Neither a new sign-in with the password nor leaving someone else out of the organization goes around it.
        using var thief = new ApiSession(api.CreateHttpsClient());
        var signedIn = await thief.LoginAsync(Ben, Password);
        AssertStatus(HttpStatusCode.OK, signedIn);
        Assert.True((await JsonAsync(signedIn)).GetProperty("twoStepRule").GetProperty("appBlocked").GetBoolean());
        Assert.Equal("two_step_setup_required", await ErrorCodeAsync(await thief.GetAsync("/api/v1/conversations")));
        Assert.Equal("two_step_setup_required", await ErrorCodeAsync(await thief.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{organizationId}/members/{Guid.NewGuid()}")));

        // Setting it up opens the app at once; while the rule is there it stays on.
        var (benKey, _) = await TwoStepTests.EnableAsync(ben, clock, Ben);
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));
        Assert.Equal(JsonValueKind.Null, (await MeAsync(ben)).GetProperty("twoStepRule").ValueKind);
        clock.Advance(TimeSpan.FromSeconds(30));
        var off = new { password = Password, code = TotpCodes.Compute(benKey, clock.GetUtcNow()) };
        Assert.Equal("two_step_needed", await ErrorCodeAsync(await ben.PostAsync(TwoStepPath + "/disable", off)));

        AssertStatus(HttpStatusCode.OK, await TwoStepTests.SignInAsync(ada, Password, TotpCodes.Compute(key, clock.GetUtcNow())));
        AssertStatus(HttpStatusCode.OK, await ada.SendAsync(HttpMethod.Put, rule, new { required = false }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync(TwoStepPath + "/disable", off));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));
        Assert.NotEqual(Guid.Empty, benId);
    }

    [Fact]
    public async Task Leaving_the_organization_is_possible_instead()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (ada, _) = await SignedInAsync(api, Ada, "Ada");
        var (ben, benId) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = ada;
        using var _2 = ben;
        var organizationId = await CreateOrganizationAsync(ada, (ben, Ben));
        await TwoStepTests.EnableAsync(ada, clock);
        AssertStatus(HttpStatusCode.OK, await ada.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{organizationId}/two-step", new { required = true, from = Day(clock, 0) }));

        AssertStatus(HttpStatusCode.Forbidden, await ben.GetAsync("/api/v1/conversations"));
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{organizationId}/members/{benId}"));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Administrators_need_it_for_the_administration_and_can_reset_it_for_others(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (ada, adaId) = await SignedInAsync(api, Ada, "Ada");
        var (ben, benId) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = ada;
        using var _2 = ben;
        await AdministrationTests.GrantAsync(api, adaId, Roles.InstallationAdministrator);
        await AdministrationTests.GrantAsync(api, benId, Roles.InstallationAdministrator);

        Task<HttpResponseMessage> RequireAsync(string from) =>
            ada.SendAsync(HttpMethod.Put, "/api/v1/admin/settings", new { values = new Dictionary<string, object?> { ["Identity:AdministratorTwoStepFrom"] = from } });
        Assert.Equal("two_step_yourself_first", await ErrorCodeAsync(await RequireAsync(Day(clock, 0))));
        await TwoStepTests.EnableAsync(ada, clock);
        Assert.Equal("validation_failed", await ErrorCodeAsync(await RequireAsync("soon")));
        AssertStatus(HttpStatusCode.OK, await RequireAsync(Day(clock, 0)));

        // The chat goes on; the administration waits.
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));
        Assert.Equal("two_step_setup_required", await ErrorCodeAsync(await ben.GetAsync("/api/v1/admin/users")));
        Assert.Equal("two_step_setup_required", await ErrorCodeAsync(await ben.GetAsync("/api/v1/admin/reports")));
        var rule = (await MeAsync(ben)).GetProperty("twoStepRule");
        Assert.True(rule.GetProperty("administrationBlocked").GetBoolean());
        Assert.False(rule.GetProperty("appBlocked").GetBoolean());
        var (_, codes) = await TwoStepTests.EnableAsync(ben, clock, Ben);
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/admin/users"));

        // Who uses it, and who does not.
        var (cleo, cleoId) = await SignedInAsync(api, "cleo@example.org", "Cleo");
        using var _3 = cleo;
        Assert.Equal(["Ada", "Ben"], await NamesAsync(ada, "twoStepOn"));
        Assert.Equal(["Cleo"], await NamesAsync(ada, "twoStepOff"));

        // Ben lost the phone: off, signed out, told by email, and in the audit log with who did it.
        var reset = $"/api/v1/admin/users/{benId}/reset-two-step";
        AssertStatus(HttpStatusCode.Forbidden, await cleo.PostAsync(reset));
        Assert.Equal("cannot_reset_own_two_step", await ErrorCodeAsync(await ada.PostAsync($"/api/v1/admin/users/{adaId}/reset-two-step")));
        Assert.Equal("two_step_not_on", await ErrorCodeAsync(await ada.PostAsync($"/api/v1/admin/users/{cleoId}/reset-two-step")));

        // Phase 172: who depends on an outside sign-in service. A disabled account cannot sign in anyway.
        Assert.Empty(await NamesAsync(ada, "noPassword"));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().Users.Where(u => u.Id == cleoId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.PasswordHash, (string?)null), TestContext.Current.CancellationToken);
        }

        Assert.Equal(["Cleo"], await NamesAsync(ada, "noPassword"));
        AssertStatus(HttpStatusCode.OK, await ada.PostAsync($"/api/v1/admin/users/{cleoId}/disable"));
        Assert.Empty(await NamesAsync(ada, "noPassword"));
        AssertStatus(HttpStatusCode.OK, await ada.PostAsync($"/api/v1/admin/users/{cleoId}/enable"));

        Assert.Equal("off", (await JsonAsync(await ada.PostAsync(reset))).GetProperty("twoStep").GetString());
        AssertStatus(HttpStatusCode.Unauthorized, await ben.GetAsync("/api/v1/users/me"));
        Assert.Single(api.Emails.To(Ben, "two-step-reset"));
        var entry = (await JsonAsync(await ada.GetAsync("/api/v1/admin/audit?action=admin.user.two_step_reset"))).GetProperty("items")[0];
        Assert.Contains(adaId.ToString(), entry.GetRawText(), StringComparison.Ordinal);
        Assert.Contains(benId.ToString(), entry.GetRawText(), StringComparison.Ordinal);

        // The old recovery codes are gone, and the rule still asks before the administration opens.
        AssertStatus(HttpStatusCode.OK, await ben.LoginAsync(Ben, Password));
        Assert.Equal("two_step_setup_required", await ErrorCodeAsync(await ben.GetAsync("/api/v1/admin/users")));
        await TwoStepTests.EnableAsync(ben, clock, Ben);
        using var thief = new ApiSession(api.CreateHttpsClient());
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await TwoStepTests.SignInAsync(thief, Password, codes[0], Ben)));
    }

    [Fact]
    public async Task The_last_administrator_gets_back_in_with_the_server_command()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock, new() { ["Identity:AdministratorTwoStepFrom"] = "2026-01-01" });
        var (ada, adaId) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = ada;
        await AdministrationTests.GrantAsync(api, adaId, Roles.InstallationAdministrator);
        await TwoStepTests.EnableAsync(ada, clock);
        AssertStatus(HttpStatusCode.OK, await ada.GetAsync("/api/v1/admin/users"));

        // Phone and recovery codes are lost: the command, the password, and a new setup.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<TwoStepService>().TurnOffByOperatorAsync(adaId, Ct));
        }

        AssertStatus(HttpStatusCode.OK, await ada.LoginAsync(Ada, Password));
        Assert.Equal("two_step_setup_required", await ErrorCodeAsync(await ada.GetAsync("/api/v1/admin/users")));
        await TwoStepTests.EnableAsync(ada, clock);
        AssertStatus(HttpStatusCode.OK, await ada.GetAsync("/api/v1/admin/users"));
    }

    /// <summary>A new endpoint is covered by itself; opening one to people who are held back is a decision.</summary>
    [Fact]
    public async Task Only_the_own_account_is_open_to_people_who_are_held_back()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var open = api.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<AllowedWithoutTwoStep>() is not null)
            .Select(e => $"{e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0]} /{e.RoutePattern.RawText!.Trim('/')}")
            .Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "DELETE /api/v1/auth/sessions/{sessionId:guid}",
            "DELETE /api/v1/organizations/{organizationId:guid}/members/{userId:guid}",
            "DELETE /api/v1/users/me/two-step/devices",
            "DELETE /api/v1/users/me/two-step/devices/{deviceId:guid}",
            "GET /api/v1/auth/sessions",
            "GET /api/v1/users/me",
            "GET /api/v1/users/me/deletion",
            "GET /api/v1/users/me/passkeys",
            "GET /api/v1/users/me/two-step",
            "GET /api/v1/users/me/two-step/devices",
            "POST /api/v1/auth/logout",
            "POST /api/v1/auth/sessions/revoke-others",
            "POST /api/v1/notifications/devices/remove",
            "POST /api/v1/notifications/push/subscriptions/remove",
            "POST /api/v1/users/me/deletion",
            "POST /api/v1/users/me/passkeys",
            "POST /api/v1/users/me/passkeys/options",
            "POST /api/v1/users/me/passkeys/{id}/remove",
            "POST /api/v1/users/me/password",
            "POST /api/v1/users/me/two-step/disable",
            "POST /api/v1/users/me/two-step/enable",
            "POST /api/v1/users/me/two-step/recovery-codes",
            "POST /api/v1/users/me/two-step/setup",
            "PUT /api/v1/users/me/passkeys/{id}",
            "PUT /api/v1/users/me/preferences",
        }.Order(StringComparer.Ordinal), open);
    }

    private static string Day(TimeProvider clock, int later) => clock.GetUtcNow().AddDays(later).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<JsonElement> MeAsync(ApiSession session) => await JsonAsync(await session.GetAsync("/api/v1/users/me"));

    private static async Task<string[]> NamesAsync(ApiSession session, string filter) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/admin/users?filter={filter}"))).GetProperty("items").EnumerateArray()
        .Select(u => u.GetProperty("displayName").GetString()!).ToArray();
}
