using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.DirectorySync;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.MicrosoftAccount;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>
/// Phase 134: signing in through the phone's browser (Google, Apple and an organization's identity
/// provider) and handing the result to the app. Only the providers themselves are faked: the
/// redirects, state, correlation cookies and token checks are the real handlers.
/// </summary>
public sealed class AppSignInTests
{
    internal const string Verifier = "a-secret-only-the-app-knows-0123456789-abcdefgh";
    private const string AppReturn = "ruentis://signed-in";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string Challenge => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.UTF8.GetBytes(Verifier)));

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task The_app_gets_its_own_session_and_the_browser_gets_none(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());
        using var app = new ApiSession(api.CreateHttpsClient());

        var config = await JsonAsync(await app.Client.GetAsync(Uri("/api/v1/auth/config"), Ct));
        Assert.True(config.GetProperty("appSignIn").GetBoolean());
        // Phase 135: before signing in, the app learns whether it and this server work together.
        Assert.Equal(1, config.GetProperty("app").GetProperty("apiLevel").GetInt32());
        Assert.Equal("1.3.0", config.GetProperty("app").GetProperty("minimumVersion").GetString());
        Assert.Equal(JsonValueKind.Null, config.GetProperty("app").GetProperty("nextMinimumVersion").ValueKind);

        var challenge = await browser.Client.GetAsync(Uri($"/api/v1/auth/external/google?app={Challenge}"), Ct);
        // The browser may be signed in at Google: it must still ask which account.
        Assert.Equal("select_account", Query(challenge.Headers.Location!)["prompt"]);
        var returned = await GoogleAsync(browser, challenge);

        Assert.StartsWith(AppReturn + "?code=", returned, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct)).StatusCode);

        // Someone who caught the code has no use for it without the app's secret, and does not spoil it.
        var code = Query(new Uri(returned))["code"];
        await AssertRefusedAsync(await browser.PostAsync("/api/v1/auth/app/session", new { code, verifier = "another secret" }));
        await AssertRefusedAsync(await browser.PostAsync("/api/v1/auth/app/session", new { code }));

        var signedIn = await app.PostAsync("/api/v1/auth/app/session", new { code, verifier = Verifier });
        AssertStatus(HttpStatusCode.OK, signedIn, await signedIn.Content.ReadAsStringAsync(Ct));
        Assert.Equal("grace@example.org", (await JsonAsync(signedIn)).GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync(Uri("/api/v1/users/me"), Ct)).StatusCode);

        // A code works once.
        await AssertRefusedAsync(await browser.PostAsync("/api/v1/auth/app/session", new { code, verifier = Verifier }));
    }

    [Fact]
    public async Task On_the_web_an_external_sign_in_still_opens_a_session_in_the_browser()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());

        var challenge = await browser.Client.GetAsync(Uri("/api/v1/auth/external/google?returnUrl=/account"), Ct);
        Assert.False(Query(challenge.Headers.Location!).ContainsKey("prompt"));

        Assert.Equal("https://chat.test/account", await GoogleAsync(browser, challenge));
        Assert.Equal(HttpStatusCode.OK, (await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct)).StatusCode);

        // Phase 156: an organization chooses whether the second step of Google is enough for its rule.
        var organizationId = await TestUsers.CreateOrganizationAsync(browser);
        Task<HttpResponseMessage> RequireAsync(bool byProvider) => browser.SendAsync(
            HttpMethod.Put, $"/api/v1/organizations/{organizationId}/two-step", new { required = true, from = "2026-01-01", byProvider });
        Assert.Equal("two_step_yourself_first", await ErrorCodeAsync(await RequireAsync(false)));
        AssertStatus(HttpStatusCode.OK, await RequireAsync(true));
        AssertStatus(HttpStatusCode.OK, await browser.Client.GetAsync(Uri("/api/v1/conversations"), Ct));

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.RuentisDbContext>();
            (await data.Organizations.SingleAsync(Ct)).RequireTwoStep(new DateOnly(2026, 1, 1), byProvider: false, DateTimeOffset.UtcNow);
            await data.SaveChangesAsync(Ct);
            scope.ServiceProvider.GetRequiredService<Application.Identity.TwoStepRuleCache>().Clear();
        }

        Assert.Equal("two_step_setup_required", await ErrorCodeAsync(await browser.Client.GetAsync(Uri("/api/v1/conversations"), Ct)));
        var rule = (await JsonAsync(await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct))).GetProperty("twoStepRule");
        Assert.Equal("addPassword", rule.GetProperty("action").GetString());
    }

    [Fact]
    public async Task Cancelling_and_failures_return_to_where_the_sign_in_started()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());

        async Task<string> CancelAsync(string query)
        {
            var challenge = await browser.Client.GetAsync(Uri($"/api/v1/auth/external/google{query}"), Ct);
            var state = Uri_(Query(challenge.Headers.Location!)["state"]);
            var response = await browser.Client.GetAsync(Uri($"/api/v1/auth/external/signin-google?error=access_denied&state={state}"), Ct);
            return response.Headers.Location!.OriginalString;
        }

        Assert.Equal(AppReturn + "?error=external_sign_in_cancelled", await CancelAsync($"?app={Challenge}"));
        Assert.Equal("https://chat.test/sign-in?error=external_sign_in_cancelled", await CancelAsync(""));

        // The address belongs to an account with a password: never linked by itself.
        await RegisterAsync(api, "grace@example.org");
        var taken = await GoogleAsync(browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/external/google?app={Challenge}"), Ct));
        Assert.Equal(AppReturn + "?error=external_account_exists", taken);

        foreach (var challenge in new[] { "", "short", Challenge + "x", new string('%', 43) })
        {
            var refused = await browser.Client.GetAsync(Uri($"/api/v1/auth/external/google?app={Uri_(challenge)}"), Ct);
            Assert.Equal((HttpStatusCode.BadRequest, "app_sign_in_invalid"), (refused.StatusCode, await ErrorCodeAsync(refused)));
        }
    }

    [Fact]
    public async Task A_code_expires_and_a_disabled_account_gets_no_session()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        var clock = new ShiftedClock();
        await using var api = await StartAsync(db, idp, services => services.AddSingleton<TimeProvider>(clock));
        using var browser = new ApiSession(api.CreateHttpsClient());

        async Task<string> CodeAsync() => Query(new Uri(await GoogleAsync(
            browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/external/google?app={Challenge}"), Ct))))["code"]!;

        var late = await CodeAsync();
        clock.Shift = TimeSpan.FromSeconds(121);
        await AssertRefusedAsync(await browser.PostAsync("/api/v1/auth/app/session", new { code = late, verifier = Verifier }));

        var code = await CodeAsync();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
            data.Users.Single(u => u.Email == "grace@example.org").DisabledAtUtc = DateTimeOffset.UtcNow;
            await data.SaveChangesAsync(Ct);
        }

        await AssertRefusedAsync(await browser.PostAsync("/api/v1/auth/app/session", new { code, verifier = Verifier }));
    }

    [Fact]
    public async Task Apple_signs_in_names_the_account_and_is_told_when_it_is_deleted()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());
        using var app = new ApiSession(api.CreateHttpsClient());

        var config = await JsonAsync(await browser.Client.GetAsync(Uri("/api/v1/auth/config"), Ct));
        Assert.Contains("apple", config.GetProperty("externalProviders").EnumerateArray().Select(p => p.GetString()));

        var challenge = await browser.Client.GetAsync(Uri($"/api/v1/auth/external/apple?app={Challenge}"), Ct);
        var asked = Query(challenge.Headers.Location!);
        Assert.StartsWith("https://idp.test/authorize", challenge.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(("form_post", "openid name email", "org.example.chat"), (asked["response_mode"], asked["scope"], asked["client_id"]));
        Assert.Equal("https://localhost/api/v1/auth/external/signin-apple", asked["redirect_uri"]);

        var returned = await OidcAsync(idp, browser, challenge, "/api/v1/auth/external/signin-apple",
            new() { ["sub"] = "apple-1", ["email"] = "x1@privaterelay.appleid.com", ["email_verified"] = "true" },
            user: """{"name":{"firstName":"Hedy","lastName":"Lamarr"},"email":"x1@privaterelay.appleid.com"}""");
        var signedIn = await app.PostAsync("/api/v1/auth/app/session", new { code = Query(new Uri(returned))["code"], verifier = Verifier });
        AssertStatus(HttpStatusCode.OK, signedIn, returned);
        var me = await JsonAsync(signedIn);
        Assert.Equal(("Hedy Lamarr", "x1@privaterelay.appleid.com"), (me.GetProperty("displayName").GetString(), me.GetProperty("email").GetString()));
        Assert.Equal(["apple"], me.GetProperty("externalProviders").EnumerateArray().Select(p => p.GetString()));

        // Apple's "client secret" is a short-lived token signed with the developer account's key.
        AssertAppleSecret(idp.Forms.Single(f => f.Path == "/token").Values["client_secret"]);

        // Later sign-ins carry no name, and find the same account.
        var again = await OidcAsync(idp, browser, await browser.Client.GetAsync(Uri("/api/v1/auth/external/apple"), Ct), "/api/v1/auth/external/signin-apple",
            new() { ["sub"] = "apple-1", ["email"] = "x1@privaterelay.appleid.com", ["email_verified"] = true });
        Assert.StartsWith("https://chat.test/", again, StringComparison.Ordinal);
        Assert.Equal(me.GetProperty("id").GetString(),
            (await JsonAsync(await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct))).GetProperty("id").GetString());

        // Stored encrypted, not readable in the database.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var stored = scope.ServiceProvider.GetRequiredService<RuentisDbContext>().UserTokens.Single().Value;
            Assert.DoesNotContain("refresh", stored, StringComparison.Ordinal);
        }

        await app.RefreshCsrfAsync();
        idp.RevokeStatus = HttpStatusCode.InternalServerError; // Apple's trouble never keeps an account alive.
        AssertStatus(HttpStatusCode.NoContent, await app.PostAsync("/api/v1/users/me/deletion", new { confirmEmail = "x1@privaterelay.appleid.com" }));
        var revoked = idp.Forms.Single(f => f.Path == "/auth/revoke").Values;
        Assert.Equal(("refresh-2", "refresh_token", "org.example.chat"), (revoked["token"], revoked["token_type_hint"], revoked["client_id"]));
        AssertAppleSecret(revoked["client_secret"]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.GetAsync(Uri("/api/v1/users/me"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Apple_without_a_verified_address_or_with_a_forged_token_signs_nobody_in()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());
        async Task<string> TryAsync(Dictionary<string, object> claims, string? nonce = null) => await OidcAsync(
            idp, browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/external/apple?app={Challenge}"), Ct), "/api/v1/auth/external/signin-apple", claims, nonce: nonce);

        Assert.Equal(AppReturn + "?error=external_email_missing",
            await TryAsync(new() { ["sub"] = "a", ["email"] = "a@example.org", ["email_verified"] = "false" }));
        Assert.Equal(AppReturn + "?error=external_sign_in_failed",
            await TryAsync(new() { ["sub"] = "a", ["email"] = "a@example.org", ["email_verified"] = "true" }, nonce: "another sign-in"));
    }

    [Fact]
    public async Task An_organization_is_found_by_email_domain_and_signs_its_people_in_to_the_app()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());
        using var app = new ApiSession(api.CreateHttpsClient());
        var organizationId = await CreateAcmeAsync(api);

        var found = await app.Client.GetAsync(Uri("/api/v1/auth/organization-sso?domain=ACME.example"), Ct);
        AssertStatus(HttpStatusCode.OK, found);
        var match = await JsonAsync(found);
        Assert.Equal((organizationId.ToString(), "Acme"), (match.GetProperty("organizationId").GetString(), match.GetProperty("name").GetString()));
        foreach (var unknown in new[] { "claimed.example", "example.org", "", "@", "a/b" })
        {
            var none = await app.Client.GetAsync(Uri($"/api/v1/auth/organization-sso?domain={Uri_(unknown)}"), Ct);
            Assert.Equal((HttpStatusCode.NotFound, "organization_sso_not_found"), (none.StatusCode, await ErrorCodeAsync(none)));
        }

        async Task<string> SignInAsync(string email) => await OidcAsync(
            idp, browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/organization-sso/{organizationId}?app={Challenge}"), Ct),
            $"/api/v1/auth/organization-sso/callback/{organizationId}",
            new() { ["sub"] = email, ["email"] = email, ["email_verified"] = "true", ["name"] = "Joan Clarke" });

        var signedIn = await app.PostAsync("/api/v1/auth/app/session",
            new { code = Query(new Uri(await SignInAsync("joan@acme.example")))["code"], verifier = Verifier });
        AssertStatus(HttpStatusCode.OK, signedIn);
        Assert.Equal("joan@acme.example", (await JsonAsync(signedIn)).GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct)).StatusCode);

        Assert.Equal(AppReturn + "?error=external_sign_in_failed", await SignInAsync("joan@elsewhere.example"));
        var missing = await browser.Client.GetAsync(Uri($"/api/v1/auth/organization-sso/{Guid.NewGuid()}?app={Challenge}"), Ct);
        Assert.Equal(AppReturn + "?error=external_sign_in_failed", missing.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task An_organizations_sign_in_opens_an_existing_account_only_after_its_owner_agreed()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        var organizationId = await CreateAcmeAsync(api);
        var ada = await RegisterAsync(api, "ada@acme.example");
        await RegisterAsync(api, "mallory@acme.example");
        using var browser = new ApiSession(api.CreateHttpsClient());
        const string Connect = "/api/v1/auth/organization-sso/connect";
        async Task<string> SignInAsync(string query = "", string subject = "ada") => await OidcAsync(
            idp, browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/organization-sso/{organizationId}{query}"), Ct),
            $"/api/v1/auth/organization-sso/callback/{organizationId}",
            new() { ["sub"] = subject, ["email"] = "ada@acme.example", ["email_verified"] = "true" });

        // Whoever runs the identity provider names Ada's address: no session, in the browser or the app.
        var target = await SignInAsync();
        Assert.StartsWith("https://chat.test/connect-sign-in?ticket=", target, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct)).StatusCode);
        Assert.EndsWith("&app=1", await SignInAsync($"?app={Challenge}"), StringComparison.Ordinal);

        // The ticket alone is worth nothing, and nothing to anybody but Ada.
        var ticket = Query(new Uri(target))["ticket"];
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync(Connect, new { ticket })).StatusCode);
        using (var mallory = new ApiSession(api.CreateHttpsClient()))
        {
            AssertStatus(HttpStatusCode.OK, await mallory.LoginAsync("mallory@acme.example", "correct horse battery"));
            Assert.Equal("organization_sso_connect_invalid", await ErrorCodeAsync(await mallory.PostAsync(Connect, new { ticket })));
        }

        AssertStatus(HttpStatusCode.OK, await browser.LoginAsync("ada@acme.example", "correct horse battery"));
        Assert.Equal("Acme", (await JsonAsync(await browser.Client.GetAsync(Uri($"{Connect}?ticket={Uri_(ticket)}"), Ct))).GetProperty("organizationName").GetString());
        Assert.Equal("organization_sso_connect_invalid", await ErrorCodeAsync(await browser.PostAsync(Connect, new { ticket = ticket + "x" })));
        AssertStatus(HttpStatusCode.NoContent, await browser.PostAsync(Connect, new { ticket }));
        AssertStatus(HttpStatusCode.NoContent, await browser.PostAsync(Connect, new { ticket }));
        Assert.Contains("Acme", Assert.Single(api.Emails.To("ada@acme.example", "organization-sso-connected")).TextBody, StringComparison.Ordinal);

        // From now on it signs Ada in; another person at the provider with the same address still does not.
        await browser.PostAsync("/api/v1/auth/logout");
        Assert.Equal("https://chat.test/", await SignInAsync());
        Assert.Equal(ada, (await JsonAsync(await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct))).GetProperty("id").GetGuid());
        await browser.RefreshCsrfAsync();
        await browser.PostAsync("/api/v1/auth/logout");
        Assert.StartsWith("https://chat.test/connect-sign-in?ticket=", await SignInAsync(subject: "someone else"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_account_the_organizations_directory_created_opens_with_its_sign_in_until_the_person_has_their_own()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        var organizationId = await CreateAcmeAsync(api);
        foreach (var name in new[] { "ada", "grace" })
        {
            await using var scope = api.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DirectoryPeopleService>()
                .CreateAsync(organizationId, new ScimPerson(new() { UserName = name + "@acme.example" }, true), Ct);
        }

        async Task<string> SignInAsync(ApiSession browser, string name, string? subject = null) => await OidcAsync(
            idp, browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/organization-sso/{organizationId}"), Ct),
            $"/api/v1/auth/organization-sso/callback/{organizationId}",
            new() { ["sub"] = subject ?? name, ["email"] = name + "@acme.example", ["email_verified"] = "true" });

        using var ada = new ApiSession(api.CreateHttpsClient());
        Assert.Equal("https://chat.test/", await SignInAsync(ada, "ada"));
        Assert.Equal("ada@acme.example", (await JsonAsync(await ada.Client.GetAsync(Uri("/api/v1/users/me"), Ct))).GetProperty("email").GetString());

        // From then on another subject with the same address has to ask, and so does the first one when the person chose a password.
        using var other = new ApiSession(api.CreateHttpsClient());
        Assert.StartsWith("https://chat.test/connect-sign-in?ticket=", await SignInAsync(other, "ada", "someone else"), StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.Accepted, await other.PostAsync("/api/v1/auth/forgot-password", new { email = "grace@acme.example", captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink("grace@acme.example", "password-reset", "reset-password");
        AssertStatus(HttpStatusCode.NoContent, await other.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "correct horse battery" }));
        Assert.StartsWith("https://chat.test/connect-sign-in?ticket=", await SignInAsync(other, "grace"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("microsoft", "joan@example.org")]
    [InlineData("google", "grace@example.org")]
    public async Task An_address_the_provider_does_not_vouch_for_is_confirmed_by_email_first(string provider, string email)
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider { GoogleVerified = false };
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());
        async Task<string> SignInAsync(string query = "") => await ReturnAsync(
            browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/external/{provider}{query}"), Ct), provider);

        Assert.Equal("https://chat.test/sign-in?error=email_not_confirmed", await SignInAsync());
        Assert.Equal(AppReturn + "?error=email_not_confirmed", await SignInAsync($"?app={Challenge}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct)).StatusCode);

        // An account without a password needs nothing but the link.
        var (userId, token) = api.Emails.LatestLink(email, "email-confirmation", "verify-email");
        AssertStatus(HttpStatusCode.NoContent, await browser.PostAsync("/api/v1/auth/confirm-email", new { userId, token }));
        Assert.Equal("https://chat.test/", await SignInAsync());
        Assert.Equal(email, (await JsonAsync(await browser.Client.GetAsync(Uri("/api/v1/users/me"), Ct))).GetProperty("email").GetString());
    }

    [Fact]
    public async Task Resetting_the_password_of_an_unconfirmed_account_drops_the_sign_in_someone_else_added()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());
        async Task<string> SignInAsync() => await ReturnAsync(
            browser, await browser.Client.GetAsync(Uri("/api/v1/auth/external/microsoft"), Ct), "microsoft");
        Assert.EndsWith("email_not_confirmed", await SignInAsync(), StringComparison.Ordinal);

        AssertStatus(HttpStatusCode.Accepted, await browser.PostAsync("/api/v1/auth/forgot-password", new { email = "joan@example.org", captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink("joan@example.org", "password-reset", "reset-password");
        AssertStatus(HttpStatusCode.NoContent, await browser.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "a much better password" }));
        Assert.EndsWith("external_account_exists", await SignInAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("closed", "registration_disabled")]
    [InlineData("invitation", "registration_invitation_required")]
    public async Task Closed_registration_and_invitations_also_hold_for_other_ways_to_sign_in(string mode, string error)
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp, settings: new() { ["Identity:RegistrationMode"] = mode });
        using var browser = new ApiSession(api.CreateHttpsClient());
        Assert.Equal($"https://chat.test/sign-in?error={error}",
            await GoogleAsync(browser, await browser.Client.GetAsync(Uri("/api/v1/auth/external/google"), Ct)));
    }

    [Fact]
    public async Task After_an_external_sign_in_the_browser_stays_on_this_installation()
    {
        await using var db = new SqliteTestDatabase();
        using var idp = new FakeProvider();
        await using var api = await StartAsync(db, idp);
        using var browser = new ApiSession(api.CreateHttpsClient());
        Assert.Equal("https://chat.test/", await GoogleAsync(
            browser, await browser.Client.GetAsync(Uri("/api/v1/auth/external/google?returnUrl=/https://evil.example/x"), Ct)));
    }

    [Theory]
    [InlineData("", "must be set together")]
    [InlineData("not a key", "not a usable key")]
    public void Incomplete_or_wrong_Apple_settings_are_refused_with_a_clear_reason(string key, string reason)
    {
        var settings = new ExternalAuthenticationSettings
        {
            Apple = new() { ClientId = "org.example.chat", TeamId = "TEAM123456", KeyId = "KEY1234567", PrivateKey = key },
        };
        Assert.Contains(reason, Assert.Single(settings.Validate()), StringComparison.Ordinal);
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);

    private static string Uri_(string? value) => System.Uri.EscapeDataString(value ?? string.Empty);

    private static Dictionary<string, string?> Query(Uri uri) =>
        QueryHelpers.ParseQuery(uri.Query).ToDictionary(p => p.Key, p => (string?)p.Value.ToString());

    private static async Task AssertRefusedAsync(HttpResponseMessage response) =>
        Assert.Equal((HttpStatusCode.BadRequest, "app_sign_in_invalid"), (response.StatusCode, await ErrorCodeAsync(response)));

    /// <summary>Google sends the browser back; follows the server's redirects to where the sign-in ends.</summary>
    private static Task<string> GoogleAsync(ApiSession browser, HttpResponseMessage challenge) => ReturnAsync(browser, challenge, "google");

    private static async Task<string> ReturnAsync(ApiSession browser, HttpResponseMessage challenge, string provider)
    {
        var state = Uri_(Query(challenge.Headers.Location!)["state"]);
        return await FollowAsync(browser, await browser.Client.GetAsync(Uri($"/api/v1/auth/external/signin-{provider}?code=c&state={state}"), Ct));
    }

    internal static async Task<string> OidcAsync(
        FakeProvider idp, ApiSession browser, HttpResponseMessage challenge, string callback, Dictionary<string, object> claims, string? user = null, string? nonce = null)
    {
        var asked = Query(challenge.Headers.Location!);
        idp.Next = (claims, asked["client_id"]!, nonce ?? asked["nonce"]!);
        var form = new Dictionary<string, string> { ["code"] = "c", ["state"] = asked["state"]! };
        if (user is not null)
        {
            form["user"] = user;
        }

        using var content = new FormUrlEncodedContent(form);
        return await FollowAsync(browser, await browser.Client.PostAsync(Uri(callback), content, Ct));
    }

    private static async Task<string> FollowAsync(ApiSession browser, HttpResponseMessage response)
    {
        AssertStatus(HttpStatusCode.Redirect, response, await response.Content.ReadAsStringAsync(Ct));
        var location = response.Headers.Location!.OriginalString;
        if (location.StartsWith("/api/", StringComparison.Ordinal))
        {
            response = await browser.Client.GetAsync(Uri(location), Ct);
            AssertStatus(HttpStatusCode.Redirect, response);
            location = response.Headers.Location!.OriginalString;
        }

        return location;
    }

    private static void AssertAppleSecret(string secret)
    {
        var token = new JsonWebToken(secret);
        Assert.Equal(("ES256", "KEY1234567", "TEAM123456", "org.example.chat", "https://appleid.apple.com"),
            (token.Alg, token.Kid, token.Issuer, token.Subject, token.Audiences.Single()));
        Assert.InRange(token.ValidTo - token.IssuedAt, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10));
        var signed = Encoding.ASCII.GetBytes(secret[..secret.LastIndexOf('.')]);
        Assert.True(FakeProvider.AppleKey.VerifyData(signed, WebEncoders.Base64UrlDecode(token.EncodedSignature), HashAlgorithmName.SHA256));
    }

    /// <summary>An organization with a verified domain, its own sign-in and automatic membership.</summary>
    private static async Task<Guid> CreateAcmeAsync(RuentisApiFactory api)
    {
        var owner = await RegisterAsync(api, "owner@acme.example");
        var organizationId = Guid.CreateVersion7();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var now = DateTimeOffset.UtcNow;
            var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
            var secret = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("Audorix.KnockTwice.OrganizationSso.ClientSecret.v1").Protect("sso-secret");
            var organization = Organization.Create(organizationId, "Acme", owner, now);
            organization.ConfigureSso("https://idp.test", "acme-client", secret, hasVerifiedDomain: true, now);
            organization.ConfigureAutomaticEnrollment(true, hasVerifiedDomain: true, now);
            var verified = VerifiedOrganizationDomain.Create(Guid.CreateVersion7(), organizationId, "acme.example", "token", now);
            verified.MarkVerified(now);
            data.AddRange(organization, verified,
                VerifiedOrganizationDomain.Create(Guid.CreateVersion7(), organizationId, "claimed.example", "token", now));
            await data.SaveChangesAsync(Ct);
        }

        return organizationId;
    }

    private static async Task<Guid> RegisterAsync(RuentisApiFactory api, string email)
    {
        using var browser = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.Accepted, await browser.PostAsync("/api/v1/auth/register",
            new { email, password = "correct horse battery", displayName = "Someone", captchaToken = "t" }));
        var (userId, token) = api.Emails.LatestLink(email, "email-confirmation", "verify-email");
        AssertStatus(HttpStatusCode.NoContent, await browser.PostAsync("/api/v1/auth/confirm-email", new { userId, token, password = "correct horse battery" }));
        return userId;
    }

    internal static async Task<RuentisApiFactory> StartAsync(
        TestDatabase db, FakeProvider idp, Action<IServiceCollection>? extra = null, Dictionary<string, string?>? settings = null)
    {
        var all = new Dictionary<string, string?>
        {
            ["Database:Provider"] = db.Provider,
            ["Database:ConnectionString"] = db.ConnectionString,
            ["Authentication:Google:ClientId"] = "google-client",
            ["Authentication:Google:ClientSecret"] = "google-secret",
            ["Authentication:Microsoft:ClientId"] = "microsoft-client",
            ["Authentication:Microsoft:ClientSecret"] = "microsoft-secret",
            ["Authentication:Apple:ClientId"] = "org.example.chat",
            ["Authentication:Apple:TeamId"] = "TEAM123456",
            ["Authentication:Apple:KeyId"] = "KEY1234567",
            // As in an environment variable: one line, with \n for the line breaks.
            ["Authentication:Apple:PrivateKey"] = FakeProvider.AppleKey.ExportPkcs8PrivateKeyPem().Replace("\n", "\\n", StringComparison.Ordinal),
        };
        foreach (var (key, value) in settings ?? [])
        {
            all[key] = value;
        }

        await using (var standalone = RuentisServices.Build(db.Provider, db.ConnectionString))
        await using (var scope = standalone.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DatabaseMigrator>().MigrateAsync(Ct);
        }

        return new RuentisApiFactory(all)
        {
            ExtraServices = services =>
            {
                services.Configure<GoogleOptions>("Google", o => o.BackchannelHttpHandler = idp);
                services.Configure<MicrosoftAccountOptions>("Microsoft", o => o.BackchannelHttpHandler = idp);
                services.ConfigureAll<OpenIdConnectOptions>(o =>
                {
                    o.BackchannelHttpHandler = idp;
                    o.Configuration = new OpenIdConnectConfiguration
                    {
                        Issuer = "https://idp.test",
                        AuthorizationEndpoint = "https://idp.test/authorize",
                        TokenEndpoint = "https://idp.test/token",
                        UserInfoEndpoint = "https://idp.test/userinfo",
                    };
                    o.Configuration.SigningKeys.Add(new RsaSecurityKey(FakeProvider.TokenKey) { KeyId = "k" });
                });
                services.AddHttpClient("apple-sign-in").ConfigurePrimaryHttpMessageHandler(() => idp);
                extra?.Invoke(services);
            },
        };
    }

    private sealed class ShiftedClock : TimeProvider
    {
        public TimeSpan Shift { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Shift;
    }

    /// <summary>Google, Apple and a company's identity provider in one.</summary>
    internal sealed class FakeProvider : HttpMessageHandler
    {
        private int _tokens;

        public static RSA TokenKey { get; } = RSA.Create(2048);

        public static ECDsa AppleKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        /// <summary>Who signs in next.</summary>
        public (Dictionary<string, object> Claims, string ClientId, string Nonce) Next { get; set; }

        public List<(string Path, Dictionary<string, string> Values)> Forms { get; } = [];

        public bool GoogleVerified { get; set; } = true;

        public HttpStatusCode RevokeStatus { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Content is not null)
            {
                var form = QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(cancellationToken));
                if (request.RequestUri.Host is not ("oauth2.googleapis.com" or "login.microsoftonline.com"))
                {
                    Forms.Add((path, form.ToDictionary(p => p.Key, p => p.Value.ToString())));
                }
            }

            return (request.RequestUri.Host, path) switch
            {
                ("oauth2.googleapis.com", _) => Json(new { access_token = "a", token_type = "Bearer" }),
                ("www.googleapis.com", _) => Json(new { sub = "google-1", id = "google-1", name = "Grace Hopper", email = "grace@example.org", email_verified = GoogleVerified }),
                ("login.microsoftonline.com", _) => Json(new { access_token = "a", token_type = "Bearer" }),
                ("graph.microsoft.com", _) => Json(new { id = "microsoft-1", displayName = "Not Joan", mail = "joan@example.org", userPrincipalName = "x@tenant.example" }),
                ("idp.test", "/token") => Json(new { access_token = "a", token_type = "Bearer", id_token = IdToken(), refresh_token = $"refresh-{++_tokens}" }),
                ("idp.test", "/userinfo") => Json(Next.Claims),
                ("appleid.apple.com", "/auth/revoke") => new HttpResponseMessage(RevokeStatus),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }

        private string IdToken() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://idp.test",
            Audience = Next.ClientId,
            Claims = new Dictionary<string, object>(Next.Claims) { ["nonce"] = Next.Nonce },
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(TokenKey) { KeyId = "k" }, SecurityAlgorithms.RsaSha256),
        });

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }
}
