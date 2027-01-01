using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Diagnostics;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Domain.Diagnostics;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 146: crash reports of the mobile app: who sends and reads them, counting, limits and erasing.</summary>
public sealed class AppCrashTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task The_same_crash_is_counted_and_only_administrators_read_it(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (admin, adminId) = await SignedInAsync(api, "admin@example.org", "Admin");
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = admin;
        using var _2 = ana;
        await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);

        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync("/api/v1/app-crashes", Crash("first", device: "Pixel 8")));
        AssertStatus(HttpStatusCode.NoContent, await admin.PostAsync("/api/v1/app-crashes", Crash("se\u0000cond", device: "Galaxy")));
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync("/api/v1/app-crashes", Crash("other", stack: "at b (2:2)\r\n" + new string('x', 9000))));
        Assert.Equal("app_crash_platform_invalid", await FieldErrorAsync(await ana.PostAsync("/api/v1/app-crashes", Crash("x", platform: "windows"))));

        AssertStatus(HttpStatusCode.Forbidden, await ana.GetAsync("/api/v1/admin/app-crashes"));
        AssertStatus(HttpStatusCode.Forbidden, await ana.SendAsync(HttpMethod.Delete, "/api/v1/admin/app-crashes"));

        var text = await (await admin.GetAsync("/api/v1/admin/app-crashes")).Content.ReadAsStringAsync(Ct);
        // Nobody is named.
        Assert.DoesNotContain(anaId.ToString(), text, StringComparison.OrdinalIgnoreCase);
        var list = JsonDocument.Parse(text).RootElement;
        Assert.Equal(2, list.GetArrayLength());
        var (latest, counted) = (list[0], list[1]);
        Assert.Equal(AppCrash.StackMaxLength, latest.GetProperty("stack").GetString()!.Length);
        Assert.StartsWith("at b (2:2)\nx", latest.GetProperty("stack").GetString(), StringComparison.Ordinal);
        Assert.Equal((2, "se cond", "Galaxy"), (counted.GetProperty("count").GetInt32(), counted.GetProperty("message").GetString(), counted.GetProperty("device").GetString()));

        AssertStatus(HttpStatusCode.NoContent, await admin.SendAsync(HttpMethod.Delete, $"/api/v1/admin/app-crashes/{latest.GetProperty("id").GetGuid()}"));
        Assert.Equal(1, (await JsonAsync(await admin.GetAsync("/api/v1/admin/app-crashes"))).GetArrayLength());

        // Erased when nobody reported it again for 90 days.
        Assert.Equal(0, await RetainAsync(api, 89));
        Assert.Equal(1, await RetainAsync(api, 91));

        // So late, the sign-in has been erased too.
        AssertStatus(HttpStatusCode.OK, await admin.LoginAsync("admin@example.org", Password));
        Assert.Equal(0, (await JsonAsync(await admin.GetAsync("/api/v1/admin/app-crashes"))).GetArrayLength());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Reports_are_limited_per_person_and_the_oldest_make_room(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        for (var i = 0; i < 20; i++)
        {
            AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync("/api/v1/app-crashes", Crash("m", stack: $"at {i}")));
        }

        AssertStatus(HttpStatusCode.TooManyRequests, await ana.PostAsync("/api/v1/app-crashes", Crash("m")));

        await using var scope = api.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAppCrashStore>();
        await store.TrimAsync(5, Ct);
        Assert.Equal(["at 19", "at 18", "at 17", "at 16", "at 15"], (await store.ListAsync(50, Ct)).Select(c => c.Stack));

        // Two reports of a new crash at the same moment: the second is refused and then counted.
        var details = AppCrashDetails.Clean("ios", "1", "1", "18", null, null, "E", "m", "s");
        Assert.True(await store.TryAddAsync(AppCrash.Create(Guid.NewGuid(), AppCrashService.Fingerprint(details), details, DateTimeOffset.UtcNow), Ct));
        await using var other = api.Services.CreateAsyncScope();
        Assert.False(await other.ServiceProvider.GetRequiredService<IAppCrashStore>()
            .TryAddAsync(AppCrash.Create(Guid.NewGuid(), AppCrashService.Fingerprint(details), details, DateTimeOffset.UtcNow), Ct));
    }

    private static object Crash(string message, string platform = "android", string device = "Pixel 8", string stack = "at a (1:1)") => new
    {
        platform, appVersion = "1.3.0", build = "7", osVersion = "15", device, screen = "/conversations/[id]", name = "TypeError", message, stack,
    };

    private static async Task<int> RetainAsync(RuentisApiFactory api, int days)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<DataRetentionService>().ApplyAsync(DateTimeOffset.UtcNow.AddDays(days), Ct)).Crashes;
    }

    private static async Task<string?> FieldErrorAsync(HttpResponseMessage response)
    {
        AssertStatus(HttpStatusCode.BadRequest, response);
        return (await JsonAsync(response)).GetProperty("errors").GetProperty("platform")[0].GetString();
    }
}
