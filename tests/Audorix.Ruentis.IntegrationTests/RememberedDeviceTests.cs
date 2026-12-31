using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Devices that skip the code for a while, and emails about new devices (Phase 157).</summary>
public sealed class RememberedDeviceTests
{
    private const string Ada = "ada@example.org";
    private const string Ben = "ben@example.org";
    private const string DevicesPath = "/api/v1/users/me/two-step/devices";
    private const string NewPassword = "another long passphrase 9";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_remembered_device_skips_the_code_for_thirty_days_and_no_other_device_does(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (laptop, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = laptop;
        var (key, _) = await TwoStepTests.EnableAsync(laptop, clock);
        Assert.Equal(30, (await JsonAsync(await laptop.GetAsync("/api/v1/auth/config"))).GetProperty("rememberedDeviceDays").GetInt32());

        // Switching it on does not remember the device, and neither does a wrong code or a missing one.
        await SignOutAsync(laptop);
        await AssertAsksForCodeAsync(laptop);
        Assert.Equal("two_step_required", await ErrorCodeAsync(await LoginAsync(laptop, remember: true)));
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await LoginAsync(laptop, "000000", remember: true)));
        await AssertAsksForCodeAsync(laptop);

        clock.Advance(TimeSpan.FromMinutes(2)); // Each code works once.
        AssertStatus(HttpStatusCode.OK, await LoginAsync(laptop, Code(key, clock), remember: true));
        await SignOutAsync(laptop);
        AssertStatus(HttpStatusCode.OK, await LoginAsync(laptop));
        var device = Assert.Single(await DevicesAsync(laptop));
        Assert.True(device.GetProperty("current").GetBoolean());

        // The password is still needed there, and a stolen one is not enough anywhere else.
        await SignOutAsync(laptop);
        Assert.Equal("invalid_credentials", await ErrorCodeAsync(await LoginAsync(laptop, password: "not the password")));
        using var stranger = new ApiSession(api.CreateHttpsClient());
        await AssertAsksForCodeAsync(stranger);

        // Counted from the code, not from the last sign-in.
        clock.Advance(TimeSpan.FromDays(29));
        AssertStatus(HttpStatusCode.OK, await LoginAsync(laptop));
        await SignOutAsync(laptop);
        clock.Advance(TimeSpan.FromDays(1.1));
        await AssertAsksForCodeAsync(laptop);
    }

    [Fact]
    public async Task A_device_belongs_to_one_person()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (browser, _) = await SignedInAsync(api, Ada, "Ada");
        var (other, _) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = browser;
        using var _2 = other;
        var (adaKey, _) = await TwoStepTests.EnableAsync(browser, clock);
        await TwoStepTests.EnableAsync(other, clock, Ben);
        clock.Advance(TimeSpan.FromMinutes(2));
        AssertStatus(HttpStatusCode.OK, await LoginAsync(browser, Code(adaKey, clock), remember: true));
        var id = Assert.Single(await DevicesAsync(browser)).GetProperty("id").GetString();

        // Somebody else can neither see nor forget it, and is not trusted in the same browser.
        Assert.Empty(await DevicesAsync(other));
        Assert.Equal("device_not_found", await ErrorCodeAsync(await other.SendAsync(HttpMethod.Delete, $"{DevicesPath}/{id}")));
        await SignOutAsync(browser);
        await AssertAsksForCodeAsync(browser, Ben);
        AssertStatus(HttpStatusCode.OK, await LoginAsync(browser));
    }

    [Fact]
    public async Task Forgetting_signing_out_from_elsewhere_and_a_new_password_ask_for_a_code_again()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (laptop, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = laptop;
        using var phone = new ApiSession(api.CreateHttpsClient());
        var (key, _) = await TwoStepTests.EnableAsync(laptop, clock);
        async Task RememberAsync(ApiSession session, string password = Password)
        {
            clock.Advance(TimeSpan.FromMinutes(2)); // Each code works once.
            AssertStatus(HttpStatusCode.OK, await LoginAsync(session, Code(key, clock), remember: true, password: password));
        }

        await RememberAsync(laptop);
        await RememberAsync(phone);
        var devices = await DevicesAsync(laptop);
        Assert.Equal(2, devices.Count);

        // One device, from the other: its session goes on.
        var phoneId = devices.Single(d => !d.GetProperty("current").GetBoolean()).GetProperty("id").GetString();
        AssertStatus(HttpStatusCode.NoContent, await laptop.SendAsync(HttpMethod.Delete, $"{DevicesPath}/{phoneId}"));
        AssertStatus(HttpStatusCode.OK, await phone.GetAsync("/api/v1/users/me"));
        await SignOutAsync(phone);
        await AssertAsksForCodeAsync(phone);

        // Ending its session from the list.
        await RememberAsync(phone);
        var session = (await JsonAsync(await laptop.GetAsync("/api/v1/auth/sessions"))).EnumerateArray()
            .OrderByDescending(s => s.GetProperty("createdAtUtc").GetDateTimeOffset()).First(s => !s.GetProperty("current").GetBoolean());
        AssertStatus(HttpStatusCode.NoContent, await laptop.SendAsync(HttpMethod.Delete, $"/api/v1/auth/sessions/{session.GetProperty("id").GetString()}"));
        await AssertAsksForCodeAsync(phone);

        // Signing out the others keeps this one.
        await RememberAsync(phone);
        AssertStatus(HttpStatusCode.OK, await laptop.PostAsync("/api/v1/auth/sessions/revoke-others", new { }));
        await AssertAsksForCodeAsync(phone);
        Assert.Single(await DevicesAsync(laptop));

        // A new password does the same.
        await RememberAsync(phone);
        AssertStatus(HttpStatusCode.NoContent, await laptop.PostAsync("/api/v1/users/me/password", new { currentPassword = Password, newPassword = NewPassword }));
        await AssertAsksForCodeAsync(phone, password: NewPassword);

        // A reset by email also forgets every device: whoever reads the mailbox still needs a code.
        await RememberAsync(phone, NewPassword);
        AssertStatus(HttpStatusCode.Accepted, await phone.PostAsync("/api/v1/auth/forgot-password", new { email = Ada, captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink(Ada, "password-reset", "reset-password");
        AssertStatus(HttpStatusCode.NoContent, await phone.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = Password }));
        await AssertAsksForCodeAsync(phone);
        await AssertAsksForCodeAsync(laptop);

        // All at once.
        await RememberAsync(phone);
        AssertStatus(HttpStatusCode.NoContent, await phone.SendAsync(HttpMethod.Delete, DevicesPath));
        Assert.Empty(await DevicesAsync(phone));
        await SignOutAsync(phone);
        await AssertAsksForCodeAsync(phone);
    }

    [Fact]
    public async Task Switching_two_step_off_and_on_again_forgets_this_device_too()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (laptop, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = laptop;
        var (key, _) = await TwoStepTests.EnableAsync(laptop, clock);
        clock.Advance(TimeSpan.FromMinutes(2));
        AssertStatus(HttpStatusCode.OK, await LoginAsync(laptop, Code(key, clock), remember: true));
        clock.Advance(TimeSpan.FromMinutes(2));
        AssertStatus(HttpStatusCode.NoContent, await laptop.PostAsync("/api/v1/users/me/two-step/disable", new { password = Password, code = Code(key, clock) }));
        await TwoStepTests.EnableAsync(laptop, clock);
        await SignOutAsync(laptop);
        await AssertAsksForCodeAsync(laptop);
    }

    [Fact]
    public async Task With_zero_days_every_sign_in_asks()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock, new() { ["Identity:RememberedDeviceDays"] = "0" });
        var (laptop, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = laptop;
        var (key, _) = await TwoStepTests.EnableAsync(laptop, clock);
        await SignOutAsync(laptop);
        clock.Advance(TimeSpan.FromMinutes(2));
        AssertStatus(HttpStatusCode.OK, await LoginAsync(laptop, Code(key, clock), remember: true));
        Assert.Empty(await DevicesAsync(laptop));
        await SignOutAsync(laptop);
        await AssertAsksForCodeAsync(laptop);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_sign_in_on_a_new_device_is_told_by_email_once(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (laptop, userId) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = laptop;
        await SignOutAsync(laptop);
        AssertStatus(HttpStatusCode.OK, await LoginAsync(laptop));
        Assert.Empty(api.Emails.To(Ada, "new-device")); // The first sign-in is not news.

        using var phone = new ApiSession(api.CreateHttpsClient());
        phone.Client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:130.0) Gecko/20100101 Firefox/130.0");
        Assert.Equal("invalid_credentials", await ErrorCodeAsync(await LoginAsync(phone, password: "not the password")));
        Assert.Empty(api.Emails.To(Ada, "new-device"));
        AssertStatus(HttpStatusCode.OK, await LoginAsync(phone));
        var email = Assert.Single(api.Emails.To(Ada, "new-device"));
        Assert.Contains("Firefox on Windows", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("account?tab=sessions", email.TextBody, StringComparison.Ordinal);
        await SignOutAsync(phone);
        AssertStatus(HttpStatusCode.OK, await LoginAsync(phone));
        Assert.Single(api.Emails.To(Ada, "new-device"));

        // Unused for so long that the cookie is gone.
        clock.Advance(TimeSpan.FromDays(401));
        await using var scope = api.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<DataRetentionService>().ApplyAsync(clock.GetUtcNow(), Ct);
        Assert.Equal(2, result.Devices);
        Assert.False(await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().UserDevices.AnyAsync(d => d.UserId == userId, Ct));
    }

    [Fact]
    public async Task A_mail_server_that_does_not_answer_does_not_hold_up_the_sign_in()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await TwoStepTests.StartAsync(db, new TwoStepTests.Clock());
        var (laptop, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = laptop;
        using var phone = new ApiSession(api.CreateHttpsClient());
        var answer = new TaskCompletionSource();
        api.Emails.Answer = answer.Task;
        AssertStatus(HttpStatusCode.OK, await LoginAsync(phone)); // Would never return if it waited.
        AssertStatus(HttpStatusCode.OK, await phone.Client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), Ct));
        Assert.Empty(api.Emails.To(Ada, "new-device"));

        // The email still goes out when the mail server is slow, although the request is long over.
        answer.SetResult();
        for (var i = 0; i < 100 && api.Emails.To(Ada, "new-device").Count == 0; i++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.Single(api.Emails.To(Ada, "new-device"));
    }

    [Fact]
    public async Task The_email_can_be_switched_off()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await TwoStepTests.StartAsync(db, new TwoStepTests.Clock(), new() { ["Identity:NewDeviceEmail"] = "false" });
        var (laptop, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = laptop;
        using var phone = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.OK, await LoginAsync(phone));
        Assert.Empty(api.Emails.To(Ada, "new-device"));
    }

    private static string Code(byte[] key, TimeProvider clock) => TotpCodes.Compute(key, clock.GetUtcNow());

    private static async Task<HttpResponseMessage> LoginAsync(
        ApiSession session, string? code = null, bool remember = false, string password = Password, string email = Ada)
    {
        await session.RefreshCsrfAsync();
        var response = await session.PostAsync("/api/v1/auth/login", new { email, password, code, rememberDevice = remember });
        await session.RefreshCsrfAsync();
        return response;
    }

    private static async Task AssertAsksForCodeAsync(ApiSession session, string email = Ada, string password = Password) =>
        Assert.Equal("two_step_required", await ErrorCodeAsync(await LoginAsync(session, password: password, email: email)));

    private static async Task SignOutAsync(ApiSession session)
    {
        await session.RefreshCsrfAsync();
        AssertStatus(HttpStatusCode.NoContent, await session.PostAsync("/api/v1/auth/logout", new { }));
    }

    private static async Task<List<JsonElement>> DevicesAsync(ApiSession session) =>
        [.. (await JsonAsync(await session.GetAsync(DevicesPath))).EnumerateArray()];
}
