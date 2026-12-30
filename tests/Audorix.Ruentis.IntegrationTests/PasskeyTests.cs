using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Passkeys and security keys (Phase 158), with a security key in software.</summary>
public sealed class PasskeyTests
{
    private const string Ada = "ada@example.org";
    private const string Ben = "ben@example.org";
    private const string KeysPath = "/api/v1/users/me/passkeys";
    private const string SignInPath = "/api/v1/auth/passkey";
    private const string Origin = "https://chat.test";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_passkey_signs_in_without_password_and_code_until_it_is_removed(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (ada, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = ada;
        using var key = new SoftwareAuthenticator(Origin);
        Assert.Equal("chat.test", (await JsonAsync(await ada.GetAsync("/api/v1/auth/config"))).GetProperty("passkeyDomain").GetString());
        Assert.Empty(await KeysAsync(ada));

        // The session alone is not enough to add one.
        Assert.Equal("validation_failed", await ErrorCodeAsync(await ada.PostAsync(KeysPath + "/options", new { password = "not the password" })));
        var added = await JsonAsync(await AddAsync(ada, key, name: "  My laptop "));
        Assert.Equal("My laptop", added.GetProperty("name").GetString());
        Assert.Equal(key.IdText, added.GetProperty("id").GetString());
        Assert.Contains("My laptop", Assert.Single(api.Emails.To(Ada, "passkey-added")).TextBody, StringComparison.Ordinal);

        using var other = new ApiSession(api.CreateHttpsClient());
        var signedIn = await SignInAsync(other, key);
        AssertStatus(HttpStatusCode.OK, signedIn, await signedIn.Content.ReadAsStringAsync(Ct));
        Assert.Equal(Ada, (await JsonAsync(signedIn)).GetProperty("email").GetString());
        AssertStatus(HttpStatusCode.OK, await other.GetAsync("/api/v1/conversations"));
        Assert.Single(api.Emails.To(Ada, "new-device"));

        // With two-step sign-in the password still asks for a code; the passkey does not.
        var (secret, _) = await TwoStepTests.EnableAsync(ada, clock);
        using var thief = new ApiSession(api.CreateHttpsClient());
        Assert.Equal("two_step_required", await ErrorCodeAsync(await thief.LoginAsync(Ada, Password)));
        AssertStatus(HttpStatusCode.OK, await SignInAsync(other, key));

        // Adding and removing ask for a code then, too.
        using var second = new SoftwareAuthenticator(Origin);
        Assert.Equal("validation_failed", await ErrorCodeAsync(await ada.PostAsync(KeysPath + "/options", new { password = Password })));
        clock.Advance(TimeSpan.FromMinutes(2)); // Each code works once.
        AssertStatus(HttpStatusCode.OK, await AddAsync(ada, second, code: TotpCodes.Compute(secret, clock.GetUtcNow())));
        Assert.Equal(2, (await KeysAsync(ada)).Count);
        AssertStatus(HttpStatusCode.NoContent, await ada.SendAsync(HttpMethod.Put, $"{KeysPath}/{second.IdText}", new { name = "Blue key" }));
        Assert.Equal("validation_failed", await ErrorCodeAsync(await ada.SendAsync(HttpMethod.Put, $"{KeysPath}/{second.IdText}", new { name = " " })));
        Assert.Equal(["My laptop", "Blue key"], (await KeysAsync(ada)).Select(k => k.GetProperty("name").GetString()));

        Assert.Equal("validation_failed", await ErrorCodeAsync(await ada.PostAsync($"{KeysPath}/{key.IdText}/remove", new { password = Password })));
        clock.Advance(TimeSpan.FromMinutes(2));
        AssertStatus(HttpStatusCode.NoContent, await ada.PostAsync(
            $"{KeysPath}/{key.IdText}/remove", new { password = Password, code = TotpCodes.Compute(secret, clock.GetUtcNow()) }));
        Assert.Contains("My laptop", Assert.Single(api.Emails.To(Ada, "passkey-removed")).TextBody, StringComparison.Ordinal);
        await AssertRefusedAsync(await SignInAsync(thief, key));
        AssertStatus(HttpStatusCode.OK, await SignInAsync(other, second));
    }

    [Fact]
    public async Task Only_a_fresh_answer_of_the_own_key_for_this_address_is_accepted()
    {
        await using var db = new SqliteTestDatabase();
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (ada, _) = await SignedInAsync(api, Ada, "Ada");
        var (ben, _) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = ada;
        using var _2 = ben;
        using var key = new SoftwareAuthenticator(Origin);
        using var browser = new ApiSession(api.CreateHttpsClient());

        // Adding: a false page, a key without finger, face or PIN, and the ticket of someone else.
        key.Origin = "https://chat.test.example.org";
        Assert.Equal("passkey_not_added", await ErrorCodeAsync(await AddAsync(ada, key)));
        key.Origin = Origin;
        key.Verified = false;
        Assert.Equal("passkey_not_added", await ErrorCodeAsync(await AddAsync(ada, key)));
        key.Verified = true;
        var begun = await JsonAsync(await ben.PostAsync(KeysPath + "/options", new { password = Password }));
        Assert.Equal("passkey_not_added", await ErrorCodeAsync(await ada.PostAsync(KeysPath, Answer(begun, key.Create(begun.GetProperty("options"))))));
        Assert.Empty(await KeysAsync(ada));
        AssertStatus(HttpStatusCode.OK, await AddAsync(ada, key));

        // The same key cannot belong to a second person, and nobody reaches another person's keys.
        using var copy = new SoftwareAuthenticator(Origin) { Id = key.Id };
        Assert.Equal("passkey_not_added", await ErrorCodeAsync(await AddAsync(ben, copy)));
        Assert.Equal("passkey_not_found", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"{KeysPath}/{key.IdText}", new { name = "Mine" })));
        Assert.Equal("passkey_not_found", await ErrorCodeAsync(await ben.PostAsync($"{KeysPath}/{key.IdText}/remove", new { password = Password })));

        // Signing in.
        key.Origin = "https://evil.test";
        await AssertRefusedAsync(await SignInAsync(browser, key));
        key.Origin = Origin;
        key.Verified = false;
        await AssertRefusedAsync(await SignInAsync(browser, key));
        key.Verified = true;
        using var unknown = new SoftwareAuthenticator(Origin);
        await AssertRefusedAsync(await SignInAsync(browser, unknown));
        await AssertRefusedAsync(await browser.PostAsync(SignInPath, new { }));
        await AssertRefusedAsync(await browser.PostAsync(SignInPath, new { ticket = "nonsense", credential = new { id = "nonsense" } }));

        // An answer works once, only for its own question, and for five minutes.
        var question = await JsonAsync(await browser.PostAsync(SignInPath + "/options"));
        var another = await JsonAsync(await browser.PostAsync(SignInPath + "/options"));
        var answer = key.Get(question.GetProperty("options"));
        await AssertRefusedAsync(await browser.PostAsync(SignInPath, Answer(another, answer)));
        AssertStatus(HttpStatusCode.OK, await browser.PostAsync(SignInPath, Answer(question, answer)));
        await browser.RefreshCsrfAsync();
        await AssertRefusedAsync(await browser.PostAsync(SignInPath, Answer(question, answer)));
        var late = await JsonAsync(await browser.PostAsync(SignInPath + "/options"));
        clock.Advance(TimeSpan.FromMinutes(6));
        await AssertRefusedAsync(await browser.PostAsync(SignInPath, Answer(late, key.Get(late.GetProperty("options")))));

        // A copy of a hardware key counts for itself and falls behind.
        key.Counter = 0;
        await AssertRefusedAsync(await SignInAsync(browser, key));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_passkey_meets_the_two_step_rule_and_the_password_alone_does_not_get_around_it(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new TwoStepTests.Clock();
        await using var api = await TwoStepTests.StartAsync(db, clock);
        var (ada, adaId) = await SignedInAsync(api, Ada, "Ada");
        var (ben, benId) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = ada;
        using var _2 = ben;
        await AdministrationTests.GrantAsync(api, adaId, Roles.InstallationAdministrator);
        var organizationId = await CreateOrganizationAsync(ada, (ben, Ben));
        using var adaKey = new SoftwareAuthenticator(Origin);
        using var benKey = new SoftwareAuthenticator(Origin);

        // With a passkey someone may set the rule; adding one opens the app for a person who is held back.
        AssertStatus(HttpStatusCode.OK, await AddAsync(ada, adaKey));
        AssertStatus(HttpStatusCode.OK, await ada.SendAsync(
            HttpMethod.Put, $"/api/v1/organizations/{organizationId}/two-step", new { required = true, from = clock.GetUtcNow().ToString("yyyy-MM-dd", null) }));
        AssertStatus(HttpStatusCode.Forbidden, await ben.GetAsync("/api/v1/conversations"));
        AssertStatus(HttpStatusCode.OK, await AddAsync(ben, benKey));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));
        Assert.Equal("passkey", (await JsonAsync(await ada.GetAsync($"/api/v1/admin/users/{benId}"))).GetProperty("twoStep").GetString());
        Assert.Equal(2, (await JsonAsync(await ada.GetAsync("/api/v1/admin/users?filter=twoStepOn"))).GetProperty("items").GetArrayLength());
        Assert.Equal(0, (await JsonAsync(await ada.GetAsync("/api/v1/admin/users?filter=twoStepOff"))).GetProperty("items").GetArrayLength());
        Assert.Equal("passkey_needed", await ErrorCodeAsync(await ben.PostAsync($"{KeysPath}/{benKey.IdText}/remove", new { password = Password })));

        // Someone who knows the password can neither get in nor set up a second step of their own.
        using var thief = new ApiSession(api.CreateHttpsClient());
        using var thiefKey = new SoftwareAuthenticator(Origin);
        var signedIn = await thief.LoginAsync(Ben, Password);
        Assert.Equal("signInAgain", (await JsonAsync(signedIn)).GetProperty("twoStepRule").GetProperty("action").GetString());
        AssertStatus(HttpStatusCode.Forbidden, await thief.GetAsync("/api/v1/conversations"));
        Assert.Equal("passkey_sign_in_first", await ErrorCodeAsync(await thief.PostAsync("/api/v1/users/me/two-step/setup", new { password = Password })));
        Assert.Equal("passkey_sign_in_first", await ErrorCodeAsync(await thief.PostAsync(KeysPath + "/options", new { password = Password })));
        Assert.Equal("passkey_sign_in_first", await ErrorCodeAsync(await thief.PostAsync($"{KeysPath}/{benKey.IdText}/remove", new { password = Password })));
        AssertStatus(HttpStatusCode.OK, await SignInAsync(ben, benKey));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));

        // Codes and a passkey: either may go, not both.
        var setup = await JsonAsync(await ben.PostAsync("/api/v1/users/me/two-step/setup", new { password = Password }));
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync("/api/v1/users/me/two-step/enable",
            new { ticket = setup.GetProperty("ticket").GetString(), code = Totp(setup, clock) }));
        clock.Advance(TimeSpan.FromMinutes(2));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/users/me/two-step/disable", new { password = Password, code = Totp(setup, clock) }));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync("/api/v1/conversations"));

        // Ben lost the device: an administrator removes the passkey, and the rule asks for a new second step.
        Assert.Equal("off", (await JsonAsync(await ada.PostAsync($"/api/v1/admin/users/{benId}/reset-two-step"))).GetProperty("twoStep").GetString());
        await AssertRefusedAsync(await SignInAsync(thief, benKey));
        var again = await ben.LoginAsync(Ben, Password);
        Assert.Equal("setUp", (await JsonAsync(again)).GetProperty("twoStepRule").GetProperty("action").GetString());
        AssertStatus(HttpStatusCode.OK, await AddAsync(ben, thiefKey));

        // The same for the last administrator, with the command on the server.
        await using var scope = api.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<TwoStepService>().TurnOffByOperatorAsync(adaId, Ct));
        Assert.False(await scope.ServiceProvider.GetRequiredService<TwoStepService>().TurnOffByOperatorAsync(adaId, Ct));
        AssertStatus(HttpStatusCode.OK, await ada.LoginAsync(Ada, Password));
        AssertStatus(HttpStatusCode.OK, await AddAsync(ada, adaKey));
    }

    [Fact]
    public async Task The_app_signs_in_through_the_browser()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var (ada, _) = await SignedInAsync(api, Ada, "Ada");
        using var _1 = ada;
        using var key = new SoftwareAuthenticator(Origin);
        AssertStatus(HttpStatusCode.OK, await AddAsync(ada, key));
        using var browser = new ApiSession(api.CreateHttpsClient());
        using var app = new ApiSession(api.CreateHttpsClient());

        var opened = await browser.GetAsync($"{SignInPath}/app?app={AppSignInTests.Challenge}");
        Assert.Equal($"{Origin}/sign-in/passkey?app={AppSignInTests.Challenge}", opened.Headers.Location!.AbsoluteUri);
        AssertStatus(HttpStatusCode.BadRequest, await browser.GetAsync($"{SignInPath}/app?app=short"));

        var question = await JsonAsync(await browser.PostAsync(SignInPath + "/options"));
        var answer = await JsonAsync(await browser.PostAsync(SignInPath + "/app", new
        {
            ticket = question.GetProperty("ticket").GetString(),
            credential = key.Get(question.GetProperty("options")),
            app = AppSignInTests.Challenge,
        }));
        var address = new Uri(answer.GetProperty("address").GetString()!);
        Assert.StartsWith("ruentis://signed-in?code=", address.OriginalString, StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.Unauthorized, await browser.GetAsync("/api/v1/users/me"));

        var code = Uri.UnescapeDataString(address.Query["?code=".Length..]);
        AssertStatus(HttpStatusCode.OK, await app.PostAsync("/api/v1/auth/app/session", new { code, verifier = AppSignInTests.Verifier }));
        await using var scope = api.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().UserSessions
            .AnyAsync(s => s.SignInMethod == Domain.Sessions.SessionSignInMethod.Passkey && s.Persistent, Ct));
    }

    [Fact]
    public async Task Disabled_and_deleted_accounts_do_not_open_and_a_new_password_keeps_the_passkey()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db);
        var (ada, adaId) = await SignedInAsync(api, Ada, "Ada");
        var (ben, benId) = await SignedInAsync(api, Ben, "Ben");
        using var _1 = ada;
        using var _2 = ben;
        await AdministrationTests.GrantAsync(api, adaId, Roles.InstallationAdministrator);
        using var key = new SoftwareAuthenticator(Origin);
        AssertStatus(HttpStatusCode.OK, await AddAsync(ben, key));

        AssertStatus(HttpStatusCode.Accepted, await ben.PostAsync("/api/v1/auth/forgot-password", new { email = Ben, captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink(Ben, "password-reset", "reset-password");
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "another long passphrase 9" }));
        AssertStatus(HttpStatusCode.OK, await SignInAsync(ben, key));

        AssertStatus(HttpStatusCode.OK, await ada.PostAsync($"/api/v1/admin/users/{benId}/disable"));
        await AssertRefusedAsync(await SignInAsync(ben, key));
        AssertStatus(HttpStatusCode.OK, await ada.PostAsync($"/api/v1/admin/users/{benId}/enable"));
        AssertStatus(HttpStatusCode.OK, await SignInAsync(ben, key));
        var deleted = await ben.PostAsync("/api/v1/users/me/deletion", new { password = "another long passphrase 9" });
        Assert.True(deleted.IsSuccessStatusCode, await deleted.Content.ReadAsStringAsync(Ct));
        await AssertRefusedAsync(await SignInAsync(ben, key));
        await using var scope = api.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().UserPasskeys.AnyAsync(Ct));
    }

    [Theory]
    [InlineData("https://192.0.2.10")]
    [InlineData("http://chat.example.org")]
    public async Task An_address_where_browsers_offer_none_says_so(string address)
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db, new() { ["App:PublicBaseUrl"] = address });
        using var browser = new ApiSession(api.CreateHttpsClient());
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await browser.GetAsync("/api/v1/auth/config"))).GetProperty("passkeyDomain").ValueKind);
        Assert.Equal("passkeys_unavailable", await ErrorCodeAsync(await browser.PostAsync(SignInPath + "/options")));
    }

    private static string Totp(JsonElement setup, TimeProvider clock) =>
        TotpCodes.Compute(TwoStepTests.FromBase32(setup.GetProperty("key").GetString()!), clock.GetUtcNow());

    private static object Answer(JsonElement question, object credential, string? name = null) =>
        new { ticket = question.GetProperty("ticket").GetString(), credential, name };

    private static async Task<HttpResponseMessage> AddAsync(ApiSession session, SoftwareAuthenticator key, string? name = null, string? code = null)
    {
        await session.RefreshCsrfAsync();
        var begun = await session.PostAsync(KeysPath + "/options", new { password = Password, code });
        AssertStatus(HttpStatusCode.OK, begun, await begun.Content.ReadAsStringAsync(Ct));
        var question = await JsonAsync(begun);
        return await session.PostAsync(KeysPath, Answer(question, key.Create(question.GetProperty("options")), name));
    }

    private static async Task<HttpResponseMessage> SignInAsync(ApiSession session, SoftwareAuthenticator key)
    {
        await session.RefreshCsrfAsync();
        var question = await JsonAsync(await session.PostAsync(SignInPath + "/options"));
        var response = await session.PostAsync(SignInPath, Answer(question, key.Get(question.GetProperty("options"))));
        await session.RefreshCsrfAsync();
        return response;
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response)
    {
        AssertStatus(HttpStatusCode.Unauthorized, response);
        Assert.Equal("passkey_not_accepted", await ErrorCodeAsync(response));
    }

    private static async Task<List<JsonElement>> KeysAsync(ApiSession session) => [.. (await JsonAsync(await session.GetAsync(KeysPath))).EnumerateArray()];
}
