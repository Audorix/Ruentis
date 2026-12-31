using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Application.Recurring;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Domain.Recurring;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>
/// Messages that repeat (Phase 174, ADR-075). The tests move the next time into the past instead of waiting for it.
/// </summary>
public sealed class RecurringTests
{
    private static readonly object Morning = new { frequency = "daily", time = "09:00", timeZone = "Europe/Madrid" };

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The tests run what is due themselves.</summary>
    private static Dictionary<string, string?> ByHand => new() { ["Planning:DispatchInterval"] = "00:10:00" };

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_message_repeats_until_it_is_paused_and_keeps_its_history(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new() { ["Planning:DispatchInterval"] = "00:00:00.200" });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        var path = $"/api/v1/conversations/{direct}/recurring";

        // What is not complete is refused, and so are strangers.
        Assert.Equal("recurrence_invalid", await ErrorCodeAsync(await ana.PostAsync(path, new { body = "Hi", schedule = new { frequency = "weekly", time = "09:00", timeZone = "UTC" } })));
        Assert.Equal("recurrence_invalid", await ErrorCodeAsync(await ana.PostAsync(path, new { body = "Hi", schedule = new { frequency = "daily", time = "9 o'clock", timeZone = "UTC" } })));
        Assert.Equal("time_zone_invalid", await ErrorCodeAsync(await ana.PostAsync(path, new { body = "Hi", schedule = new { frequency = "daily", time = "09:00", timeZone = "Here" } })));
        AssertStatus(HttpStatusCode.BadRequest, await ana.PostAsync(path, new { body = " ", schedule = Morning }));
        AssertStatus(HttpStatusCode.NotFound, await ana.PostAsync($"/api/v1/conversations/{Guid.NewGuid()}/recurring", new { body = "Hi", schedule = Morning }));

        var created = await ana.PostAsync(path, new { body = "Stand-up!", schedule = new { frequency = "weekly", weekdays = new[] { "friday", "Monday" }, time = "09:00", timeZone = "Europe/Madrid" } });
        AssertStatus(HttpStatusCode.Created, created);
        var item = await JsonAsync(created);
        var id = item.GetProperty("id").GetGuid();
        Assert.Equal(["monday", "friday"], item.GetProperty("schedule").GetProperty("weekdays").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal("active", item.GetProperty("status").GetString());
        Assert.True(item.GetProperty("nextRunAtUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow);

        // Private to its author.
        Assert.Empty((await JsonAsync(await ben.GetAsync("/api/v1/recurring"))).EnumerateArray());
        AssertStatus(HttpStatusCode.NotFound, await ben.SendAsync(HttpMethod.Delete, $"/api/v1/recurring/{id}"));
        AssertStatus(HttpStatusCode.NotFound, await ben.PostAsync($"/api/v1/recurring/{id}/pause"));
        AssertStatus(HttpStatusCode.NotFound, await ben.GetAsync($"/api/v1/recurring/{id}/runs"));

        // Twice due: sent twice, each time by itself.
        await MoveAsync(api, id, TimeSpan.FromMinutes(-2));
        var runs = await WaitForRunsAsync(ana, id, 1);
        Assert.Equal("done", runs[0].GetProperty("outcome").GetString());
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/recurring/{id}", new { body = "Stand-up now!", schedule = Morning }));
        await MoveAsync(api, id, TimeSpan.FromMinutes(-1));
        await WaitForRunsAsync(ana, id, 2);
        Assert.Equal(["Stand-up now!", "Stand-up!"], await BodiesAsync(ben, direct));
        Assert.True((await OneAsync(ana, id)).GetProperty("nextRunAtUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow);

        // Paused: nothing more, until it goes on.
        var paused = await JsonAsync(await ana.PostAsync($"/api/v1/recurring/{id}/pause"));
        Assert.Equal(("paused", JsonValueKind.Null, JsonValueKind.Null), (paused.GetProperty("status").GetString(), paused.GetProperty("nextRunAtUtc").ValueKind, paused.GetProperty("pauseCode").ValueKind));
        await MoveAsync(api, id, TimeSpan.FromMinutes(-1));
        await Task.Delay(1000, Ct);
        Assert.Equal(2, (await BodiesAsync(ben, direct)).Count);
        Assert.Equal("active", (await JsonAsync(await ana.PostAsync($"/api/v1/recurring/{id}/resume"))).GetProperty("status").GetString());

        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/recurring/{id}"));
        Assert.Empty((await JsonAsync(await ana.GetAsync("/api/v1/recurring"))).EnumerateArray());
        Assert.Equal(2, (await BodiesAsync(ben, direct)).Count);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task The_rules_of_the_conversation_and_the_organization_count_each_time(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, ByHand);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organizationId = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var workspaceId = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{organizationId}/workspaces")))[0].GetProperty("id").GetGuid();
        var workspace = $"/api/v1/organizations/{organizationId}/workspaces/{workspaceId}";
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{workspace}/members", new { userId = benId }));
        var channel = (await JsonAsync(await ana.PostAsync($"{workspace}/channels", new { name = "news", visibility = "public", userIds = new[] { benId } })))
            .GetProperty("channel").GetProperty("id").GetGuid();
        var path = $"/api/v1/conversations/{channel}/recurring";
        var id = (await JsonAsync(await ben.PostAsync(path, new { body = "News?", schedule = Morning }))).GetProperty("id").GetGuid();

        // A role takes the permission away: nothing new, and what is there stops with the reason.
        var access = $"/api/v1/organizations/{organizationId}/access-control";
        var role = (await JsonAsync(await ana.PostAsync($"{access}/roles", new { name = "Quiet", description = "", permissions = new[] { new { key = "messages.recurring", effect = "deny" } } }))).GetProperty("id").GetGuid();
        var group = (await JsonAsync(await ana.PostAsync($"{access}/groups", new { name = "Quiet", description = "" }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/roles/{role}/groups/{group}"));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/groups/{group}/members/{benId}"));
        Assert.Equal("recurring_not_allowed", await ErrorCodeAsync(await ben.PostAsync(path, new { body = "More", schedule = Morning })));
        await MoveAsync(api, id, TimeSpan.FromMinutes(-1));
        await RunDueAsync(api);
        var stopped = await OneAsync(ben, id);
        Assert.Equal(("paused", "recurring_not_allowed"), (stopped.GetProperty("status").GetString(), stopped.GetProperty("pauseCode").GetString()));
        Assert.Empty(await BodiesAsync(ana, channel));

        // Allowed again, but no longer in the channel.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{access}/roles/{role}"));
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"/api/v1/recurring/{id}/resume"));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync($"/api/v1/channels/{channel}/leave"));
        await MoveAsync(api, id, TimeSpan.FromMinutes(-1));
        await RunDueAsync(api);
        Assert.Equal("paused", (await OneAsync(ben, id)).GetProperty("status").GetString());
        Assert.Empty(await BodiesAsync(ana, channel));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Two_servers_a_stop_in_the_middle_and_a_long_break_never_send_twice(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, ByHand);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        async Task<Guid> CreateAsync(string body) =>
            (await JsonAsync(await ana.PostAsync($"/api/v1/conversations/{direct}/recurring", new { body, schedule = Morning }))).GetProperty("id").GetGuid();
        var first = await CreateAsync("First");
        var second = await CreateAsync("Second");

        // Two servers at the same moment: one gets it. The other task of the same person waits its turn.
        await MoveAsync(api, first, TimeSpan.FromMinutes(-3));
        await MoveAsync(api, second, TimeSpan.FromMinutes(-2));
        var claims = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => ClaimAsync(api))));
        var (claimed, token) = Assert.Single(claims, c => c.Task is not null);
        Assert.Equal(first, claimed!.Id);

        // The server stops after sending, before it could save that. Another one repeats the run: no second message.
        await WithAsync(api, async runs => await runs.RunAsync(claimed, Ct));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().RecurringTasks.ExecuteUpdateAsync(s => s.SetProperty(t => t.LeaseUntilTicks, 1L), Ct);
        }

        Assert.Equal(2, await RunDueAsync(api));
        Assert.Equal(["Second", "First"], await BodiesAsync(ben, direct));
        // The first server comes back late with its result: it does not count any more.
        await WithAsync(api, async runs =>
        {
            await runs.FinishAsync(claimed, token, claimed.NextRunAtUtc, RecurringOutcome.Failed, new RecurringResult("late", Pause: true), Ct);
            return 0;
        });
        Assert.Equal("active", (await OneAsync(ana, first)).GetProperty("status").GetString());
        Assert.Single((await JsonAsync(await ana.GetAsync($"/api/v1/recurring/{first}/runs"))).EnumerateArray());

        // Changed while it ran: the person's change stays.
        await MoveAsync(api, first, TimeSpan.FromMinutes(-1));
        var (running, runningToken) = await ClaimAsync(api);
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/recurring/{first}/pause"));
        await WithAsync(api, async runs =>
        {
            await runs.FinishAsync(running!, runningToken, running!.NextRunAtUtc, RecurringOutcome.Done, new RecurringResult(), Ct);
            return 0;
        });
        Assert.Equal("paused", (await OneAsync(ana, first)).GetProperty("status").GetString());

        // After three days without the server: skipped once, and the next time is ahead.
        await MoveAsync(api, second, TimeSpan.FromDays(-3) - TimeSpan.FromHours(2));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var (hour, minute) = (DateTime.UtcNow.AddHours(-2).Hour, DateTime.UtcNow.AddHours(-2).Minute);
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/recurring/{second}",
                new { body = "Second", schedule = new { frequency = "daily", time = $"{hour:00}:{minute:00}", timeZone = "UTC" } }));
        }

        await MoveAsync(api, second, TimeSpan.FromDays(-3) - TimeSpan.FromHours(2));
        Assert.Equal(1, await RunDueAsync(api));
        var history = (await JsonAsync(await ana.GetAsync($"/api/v1/recurring/{second}/runs"))).EnumerateArray().ToList();
        // By the time it was due: the run before was moved to two minutes ago.
        Assert.Equal(["done", "skipped"], history.Select(r => r.GetProperty("outcome").GetString()));
        Assert.True((await OneAsync(ana, second)).GetProperty("nextRunAtUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        Assert.Equal(2, (await BodiesAsync(ben, direct)).Count);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Three_failures_pause_it_and_the_account_takes_it_along(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, ByHand);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (admin, adminId) = await SignedInAsync(api, "admin@example.org", "Admin");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = admin;
        await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        var id = (await JsonAsync(await ana.PostAsync($"/api/v1/conversations/{direct}/recurring", new { body = "Hello", schedule = Morning }))).GetProperty("id").GetGuid();

        // Text that is not allowed any more, for example because the limit is lower now.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().RecurringTasks.ExecuteUpdateAsync(s => s.SetProperty(t => t.Data, " "), Ct);
        }

        for (var i = 1; i <= RecurringTask.FailuresUntilPause; i++)
        {
            Assert.Equal("active", (await OneAsync(ana, id)).GetProperty("status").GetString());
            await MoveAsync(api, id, TimeSpan.FromMinutes(-i));
            Assert.Equal(1, await RunDueAsync(api));
        }

        var paused = await OneAsync(ana, id);
        Assert.Equal("paused", paused.GetProperty("status").GetString());
        Assert.Equal("failed", paused.GetProperty("lastRun").GetProperty("outcome").GetString());
        Assert.Equal(paused.GetProperty("lastRun").GetProperty("code").GetString(), paused.GetProperty("pauseCode").GetString());

        // A disabled account sends nothing.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/recurring/{id}", new { body = "Hello", schedule = Morning }));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/recurring/{id}/resume"));
        await admin.LoginAsync("admin@example.org", Password);
        var disabled = await admin.PostAsync($"/api/v1/admin/users/{anaId}/disable");
        Assert.True(disabled.IsSuccessStatusCode, await disabled.Content.ReadAsStringAsync(Ct));
        await MoveAsync(api, id, TimeSpan.FromMinutes(-1));
        Assert.Equal(1, await RunDueAsync(api));
        Assert.Empty(await BodiesAsync(ben, direct));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.Equal("recurring_account_disabled", (await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().RecurringTasks.AsNoTracking().SingleAsync(Ct)).PauseCode);
        }

        // Deleting an account deletes them with their history.
        var bens = (await JsonAsync(await ben.PostAsync($"/api/v1/conversations/{direct}/recurring", new { body = "Hello", schedule = Morning }))).GetProperty("id").GetGuid();
        await MoveAsync(api, bens, TimeSpan.FromMinutes(-1));
        Assert.Equal(1, await RunDueAsync(api));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/users/me/deletion", new { password = Password }));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
            Assert.False(await context.RecurringTasks.AnyAsync(t => t.Id == bens, Ct));
            Assert.False(await context.RecurringRuns.AnyAsync(r => r.TaskId == bens, Ct));
        }
    }

    /// <summary>As if the time had come: this long ago.</summary>
    internal static async Task MoveAsync(RuentisApiFactory api, Guid id, TimeSpan by)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var ticks = (DateTimeOffset.UtcNow + by).UtcTicks;
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().RecurringTasks.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.NextRunTicks, ticks), Ct));
    }

    /// <summary>Runs everything that is due, as the dispatcher does. How many it were.</summary>
    internal static async Task<int> RunDueAsync(RuentisApiFactory api)
    {
        for (var count = 0; ; count++)
        {
            var (task, token) = await ClaimAsync(api);
            if (task is null)
            {
                return count;
            }

            var (due, outcome, result) = await WithAsync(api, runs => runs.RunAsync(task, Ct));
            await WithAsync(api, async runs =>
            {
                await runs.FinishAsync(task, token, due, outcome, result, Ct);
                return 0;
            });
        }
    }

    private static async Task<(RecurringTask? Task, Guid Token)> ClaimAsync(RuentisApiFactory api)
    {
        var token = Guid.NewGuid();
        return (await WithAsync(api, runs => runs.ClaimAsync(token, Ct)), token);
    }

    private static async Task<T> WithAsync<T>(RuentisApiFactory api, Func<RecurringTaskRunService, Task<T>> work)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<RecurringTaskRunService>());
    }

    private static async Task<JsonElement> OneAsync(ApiSession session, Guid id) =>
        (await JsonAsync(await session.GetAsync("/api/v1/recurring"))).EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == id);

    private static async Task<List<string?>> BodiesAsync(ApiSession session, Guid conversationId) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/conversations/{conversationId}/history"))).GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("kind").GetString() == "message").OrderByDescending(i => i.GetProperty("sequence").GetInt64()).Select(i => i.GetProperty("body").GetString()).ToList();

    private static async Task<List<JsonElement>> WaitForRunsAsync(ApiSession session, Guid id, int count)
    {
        for (var i = 0; i < 150; i++)
        {
            var runs = (await JsonAsync(await session.GetAsync($"/api/v1/recurring/{id}/runs"))).EnumerateArray().ToList();
            if (runs.Count >= count)
            {
                return runs;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("The recurring message was not sent.");
    }
}
