using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Two-step sign-in with an authenticator app (Phase 155), through the real HTTP pipeline.</summary>
public sealed class TwoStepTests
{
    private const string Password = "correct horse battery";
    private const string NewPassword = "new staple battery horse";
    private const string Email = "ada@example.org";
    private const string Path = "/api/v1/users/me/two-step";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Switch_on_sign_in_with_code_and_switch_off(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new Clock();
        await using var api = await StartAsync(db, clock);
        var userId = await CreateConfirmedUserAsync(api);
        using var laptop = new ApiSession(api.CreateHttpsClient());
        using var phone = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.OK, await laptop.LoginAsync(Email, Password));
        AssertStatus(HttpStatusCode.OK, await phone.LoginAsync(Email, Password));

        // Setting up needs the password and a first code; until then nothing changes.
        Assert.Contains("password_incorrect", await (await laptop.PostAsync(Path + "/setup", new { password = "wrong wrong wrong" })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var setup = await JsonAsync(await laptop.PostAsync(Path + "/setup", new { password = Password }));
        var key = FromBase32(setup.GetProperty("key").GetString()!);
        var ticket = setup.GetProperty("ticket").GetString();
        Assert.StartsWith("otpauth://totp/Ruentis:ada%40example.org?secret=", setup.GetProperty("address").GetString(), StringComparison.Ordinal);
        Assert.Contains("two_step_code_invalid", await (await laptop.PostAsync(Path + "/enable", new { ticket, code = "000000" })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.False((await StateAsync(laptop)).GetProperty("enabled").GetBoolean());

        var first = TotpCodes.Compute(key, clock.GetUtcNow());
        var enabled = await laptop.PostAsync(Path + "/enable", new { ticket, code = first });
        AssertStatus(HttpStatusCode.OK, enabled, await enabled.Content.ReadAsStringAsync(Ct));
        var recovery = (await JsonAsync(enabled)).GetProperty("codes").EnumerateArray().Select(c => c.GetString()!).ToList();
        Assert.Equal(10, recovery.Distinct().Count());

        // This session goes on, the others ended, and the person is told.
        Assert.Equal(10, (await StateAsync(laptop)).GetProperty("recoveryCodesLeft").GetInt32());
        AssertStatus(HttpStatusCode.Unauthorized, await phone.Client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), Ct));
        Assert.Single(api.Emails.To(Email, "two-step-on"));
        Assert.Equal("two_step_already_on", await ErrorCodeAsync(await laptop.PostAsync(Path + "/setup", new { password = Password })));

        // The password alone no longer opens the account, and a wrong password does not mention the code.
        Assert.Equal("two_step_required", await ErrorCodeAsync(await phone.LoginAsync(Email, Password)));
        AssertStatus(HttpStatusCode.Unauthorized, await phone.Client.GetAsync(new Uri("/api/v1/users/me", UriKind.Relative), Ct));
        Assert.Equal("invalid_credentials", await ErrorCodeAsync(await phone.LoginAsync(Email, "wrong wrong wrong")));

        // The code used for setting up, and any code used before, does not work again.
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await SignInAsync(phone, Password, first)));
        clock.Advance(TimeSpan.FromSeconds(30));
        var second = TotpCodes.Compute(key, clock.GetUtcNow());
        AssertStatus(HttpStatusCode.OK, await SignInAsync(phone, Password, $"{second[..3]} {second[3..]}"));
        using var thief = new ApiSession(api.CreateHttpsClient());
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await SignInAsync(thief, Password, second)));

        // Neither the key nor a recovery code is readable in the database.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().UserTokens.Where(x => x.UserId == userId).ToListAsync(Ct);
            Assert.Equal(3, stored.Count);
            var all = string.Join(' ', stored.Select(x => x.Value));
            Assert.DoesNotContain(Convert.ToBase64String(key), all, StringComparison.Ordinal);
            Assert.DoesNotContain(recovery[0].Replace("-", "", StringComparison.Ordinal), all, StringComparison.Ordinal);
        }

        // Switching off needs the password and a code as well.
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("validation_failed", await ErrorCodeAsync(await laptop.PostAsync(Path + "/disable", new { password = Password })));
        AssertStatus(HttpStatusCode.NoContent, await laptop.PostAsync(Path + "/disable", new { password = Password, code = TotpCodes.Compute(key, clock.GetUtcNow()) }));
        Assert.Single(api.Emails.To(Email, "two-step-off"));
        AssertStatus(HttpStatusCode.OK, await phone.LoginAsync(Email, Password));
    }

    [Fact]
    public async Task Recovery_codes_work_once_and_new_ones_replace_them()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new Clock();
        await using var api = await StartAsync(db, clock);
        await CreateConfirmedUserAsync(api);
        using var laptop = new ApiSession(api.CreateHttpsClient());
        var (_, codes) = await EnableAsync(laptop, clock);

        using var phone = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.OK, await SignInAsync(phone, Password, codes[0].ToLowerInvariant()));
        Assert.Equal(9, (await StateAsync(phone)).GetProperty("recoveryCodesLeft").GetInt32());
        using var other = new ApiSession(api.CreateHttpsClient());
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await SignInAsync(other, Password, codes[0])));

        // At the same moment, one code still signs in only once.
        using var one = new ApiSession(api.CreateHttpsClient());
        using var two = new ApiSession(api.CreateHttpsClient());
        await one.RefreshCsrfAsync();
        await two.RefreshCsrfAsync();
        var body = new { email = Email, password = Password, code = codes[1] };
        var both = await Task.WhenAll(one.PostAsync("/api/v1/auth/login", body), two.PostAsync("/api/v1/auth/login", body));
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.OK);

        var replaced = (await JsonAsync(await laptop.PostAsync(Path + "/recovery-codes", new { password = Password, code = codes[2] }))).GetProperty("codes")
            .EnumerateArray().Select(c => c.GetString()!).ToList();
        Assert.Equal(10, replaced.Count);
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await SignInAsync(other, Password, codes[3])));
        AssertStatus(HttpStatusCode.OK, await SignInAsync(other, Password, replaced[0]));
    }

    [Fact]
    public async Task An_accepted_code_signs_in_even_when_another_request_changes_the_account_meanwhile()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new Clock();
        await using var api = await StartAsync(db, clock);
        var userId = await CreateConfirmedUserAsync(api);
        using var laptop = new ApiSession(api.CreateHttpsClient());
        var (_, codes) = await EnableAsync(laptop, clock);
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await SignInAsync(laptop, Password, "AAAAA-AAAAA")));

        // Right after the code is used up, a request with the same code counts its failure.
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        var interfered = 0;
        context.SavedChanges += (_, _) =>
        {
            if (interfered++ == 0)
            {
                using var other = api.Services.CreateScope();
                other.ServiceProvider.GetRequiredService<RuentisDbContext>().Users.Where(u => u.Id == userId)
                    .ExecuteUpdate(u => u.SetProperty(x => x.AccessFailedCount, 2).SetProperty(x => x.ConcurrencyStamp, "changed"));
            }
        };
        Assert.Equal(TwoStepCheck.AcceptedRecoveryCode, await scope.ServiceProvider.GetRequiredService<ITwoStepCredentials>().CheckCodeAsync(userId, codes[0], Ct));
        Assert.Equal(1, interfered);

        // The sign-in goes on to save the session with the same context: nothing outdated may be left in it.
        await context.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Wrong_codes_lock_the_account_and_a_new_password_does_not_skip_the_code()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new Clock();
        await using var api = await StartAsync(db, clock, new() { ["Identity:MaxFailedAccessAttempts"] = "3" });
        await CreateConfirmedUserAsync(api);
        using var laptop = new ApiSession(api.CreateHttpsClient());
        var (_, codes) = await EnableAsync(laptop, clock);

        using var thief = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.Accepted, await thief.PostAsync("/api/v1/auth/forgot-password", new { email = Email, captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink(Email, "password-reset", "reset-password");
        AssertStatus(HttpStatusCode.NoContent, await thief.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = NewPassword }));
        Assert.Equal("two_step_required", await ErrorCodeAsync(await thief.LoginAsync(Email, NewPassword)));

        // Entering the right password in between does not start the count again.
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await SignInAsync(thief, NewPassword, "000001")));
        Assert.Equal("two_step_required", await ErrorCodeAsync(await thief.LoginAsync(Email, NewPassword)));
        Assert.Equal("two_step_code_invalid", await ErrorCodeAsync(await SignInAsync(thief, NewPassword, "AAAAA-AAAAA")));
        Assert.Equal("two_step_locked", await ErrorCodeAsync(await SignInAsync(thief, NewPassword, "000002")));
        Assert.Equal("invalid_credentials", await ErrorCodeAsync(await SignInAsync(thief, NewPassword, codes[0])));
    }

    [Fact]
    public async Task A_setup_ticket_expires_and_belongs_to_one_person()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new Clock();
        await using var api = await StartAsync(db, clock);
        await CreateConfirmedUserAsync(api);
        await CreateConfirmedUserAsync(api, "eve@example.org");
        using var ada = new ApiSession(api.CreateHttpsClient());
        using var eve = new ApiSession(api.CreateHttpsClient());
        await ada.LoginAsync(Email, Password);
        await eve.LoginAsync("eve@example.org", Password);
        var setup = await JsonAsync(await ada.PostAsync(Path + "/setup", new { password = Password }));
        var ticket = setup.GetProperty("ticket").GetString();
        var key = FromBase32(setup.GetProperty("key").GetString()!);

        Assert.Equal("two_step_setup_expired", await ErrorCodeAsync(await eve.PostAsync(Path + "/enable", new { ticket, code = TotpCodes.Compute(key, clock.GetUtcNow()) })));
        Assert.Equal("two_step_setup_expired", await ErrorCodeAsync(await ada.PostAsync(Path + "/enable", new { ticket = "nonsense", code = "123456" })));
        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal("two_step_setup_expired", await ErrorCodeAsync(await ada.PostAsync(Path + "/enable", new { ticket, code = TotpCodes.Compute(key, clock.GetUtcNow()) })));
        Assert.Equal("two_step_not_on", await ErrorCodeAsync(await ada.PostAsync(Path + "/disable", new { password = Password, code = "123456" })));
    }

    [Fact]
    public async Task The_operator_can_turn_it_off_for_someone_who_lost_everything()
    {
        await using var db = new SqliteTestDatabase();
        await using (var api = await StartAsync(db, new Clock()))
        {
            await CreateConfirmedUserAsync(api);
            using var laptop = new ApiSession(api.CreateHttpsClient());
            await EnableAsync(laptop, api.Services.GetRequiredService<TimeProvider>());

            var environment = new Dictionary<string, string?> { ["Database__Provider"] = db.Provider, ["Database__ConnectionString"] = db.ConnectionString, ["App__PublicBaseUrl"] = "https://chat.example.org" };
            var unknown = await CommandLineTests.RunApiAsync(["turn-off-two-step", "nobody@example.org"], environment);
            Assert.Equal(3, unknown.ExitCode);
            var usage = await CommandLineTests.RunApiAsync(["turn-off-two-step"], environment);
            Assert.Equal(64, usage.ExitCode);
            var done = await CommandLineTests.RunApiAsync(["turn-off-two-step", Email], environment);
            Assert.True(done.ExitCode == 0, done.Output);
            Assert.Contains("Two-step sign-in is off for account", done.Output, StringComparison.Ordinal);

            using var phone = new ApiSession(api.CreateHttpsClient());
            AssertStatus(HttpStatusCode.OK, await phone.LoginAsync(Email, Password));
        }
    }

    internal static Task<RuentisApiFactory> StartAsync(TestDatabase db, Clock clock, Dictionary<string, string?>? extra = null) =>
        TestUsers.StartAsync(db, extra, services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });

    private static async Task<Guid> CreateConfirmedUserAsync(RuentisApiFactory api, string email = Email)
    {
        using var browser = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.Accepted, await browser.PostAsync("/api/v1/auth/register", new { email, password = Password, displayName = "Ada", captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink(email, "email-confirmation", "verify-email");
        AssertStatus(HttpStatusCode.NoContent, await browser.PostAsync("/api/v1/auth/confirm-email", new { userId, token, password = Password }));
        return userId;
    }

    internal static async Task<(byte[] Key, List<string> Codes)> EnableAsync(ApiSession session, TimeProvider clock, string email = Email)
    {
        AssertStatus(HttpStatusCode.OK, await session.LoginAsync(email, Password));
        var setup = await JsonAsync(await session.PostAsync(Path + "/setup", new { password = Password }));
        var key = FromBase32(setup.GetProperty("key").GetString()!);
        var answer = await session.PostAsync(Path + "/enable", new { ticket = setup.GetProperty("ticket").GetString(), code = TotpCodes.Compute(key, clock.GetUtcNow()) });
        AssertStatus(HttpStatusCode.OK, answer, await answer.Content.ReadAsStringAsync(Ct));
        return (key, (await JsonAsync(answer)).GetProperty("codes").EnumerateArray().Select(c => c.GetString()!).ToList());
    }

    internal static async Task<HttpResponseMessage> SignInAsync(ApiSession session, string password, string code, string email = Email)
    {
        await session.RefreshCsrfAsync();
        var response = await session.PostAsync("/api/v1/auth/login", new { email, password, code });
        if (response.IsSuccessStatusCode)
        {
            await session.RefreshCsrfAsync();
        }

        return response;
    }

    private static async Task<JsonElement> StateAsync(ApiSession session) =>
        await JsonAsync(await session.Client.GetAsync(new Uri(Path, UriKind.Relative), Ct));

    internal static byte[] FromBase32(string text)
    {
        var bits = string.Concat(text.Select(c => Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c, StringComparison.Ordinal), 2).PadLeft(5, '0')));
        return Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
    }

    internal sealed class Clock : TimeProvider
    {
        private TimeSpan _shift;

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _shift;

        public void Advance(TimeSpan by) => _shift += by;
    }
}
