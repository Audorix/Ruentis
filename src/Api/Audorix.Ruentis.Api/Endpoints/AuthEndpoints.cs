using Audorix.Ruentis.Application.Administration;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Realtime;
using Audorix.Ruentis.Application.Sessions;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Contracts.Errors;
using Audorix.Ruentis.Contracts.V1.Auth;
using Audorix.Ruentis.Contracts.V1.Users;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Domain.Sessions;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.AspNetCore.Antiforgery;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Endpoints;

/// <summary>
/// <c>/api/v1/auth</c>: configuration, CSRF token, registration, email confirmation, sign-in/out,
/// password recovery, external providers and session management.
/// </summary>
internal static class AuthEndpoints
{
    private static readonly AcceptedResponse Accepted = new("accepted");

    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder v1)
    {
        var auth = v1.MapGroup("/auth").WithTags("Authentication");

        auth.MapGet("/config", GetConfiguration).WithSummary("Public sign-in configuration (captcha site key, enabled providers) and the mobile app versions this server works with.");
        auth.MapGet("/csrf", GetCsrfToken).WithSummary("Issues the antiforgery token required on state-changing requests.");

        var limited = auth.MapGroup(string.Empty).RequireRateLimiting(IdentitySetup.AuthRateLimitPolicy);
        limited.MapPost("/register", RegisterAsync).WithSummary("Creates a local account and sends a confirmation email.");
        limited.MapPost("/confirm-email", ConfirmEmailAsync).WithSummary("Confirms an email address from an emailed link. An account with a password needs it too (password_required without it), so nobody confirms an account that someone else created with their address.");
        limited.MapPost("/resend-confirmation", ResendConfirmationAsync).WithSummary("Sends a new confirmation link if the account is unconfirmed.");
        limited.MapPost("/login", LoginAsync).WithSummary("Signs in with email and password; sets the session cookie. With two-step sign-in the first answer is 401 two_step_required: repeat the request with the code.");
        limited.MapPost("/forgot-password", ForgotPasswordAsync).WithSummary("Emails a password reset link if the account exists.");
        limited.MapPost("/reset-password", ResetPasswordAsync).WithSummary("Sets a new password from an emailed link; signs out all sessions.");
        limited.MapGet("/external/{provider}", ExternalChallenge).WithSummary("Starts sign-in with an enabled external provider (google, microsoft).");
        limited.MapGet("/external/callback", ExternalCallbackAsync).WithSummary("Completes external sign-in and redirects to the web app.").ExcludeFromDescription();
        limited.MapGet("/organization-sso/{organizationId:guid}", OrganizationSsoChallengeAsync)
            .WithSummary("Starts sign-in through an organization's configured identity provider.");
        limited.MapGet("/organization-sso/complete/{organizationId:guid}", OrganizationSsoCompleteAsync)
            .WithSummary("Completes an organization SSO sign-in.").ExcludeFromDescription();

        limited.MapGet("/organization-sso/connect", DescribeOrganizationSsoConnectionAsync).RequireAuthorization()
            .WithSummary("Whose sign-in is about to be connected to the caller's account (the ticket comes from a first sign-in through that organization).");
        limited.MapPost("/organization-sso/connect", ConnectOrganizationSsoAsync).RequireAuthorization()
            .WithSummary("Connects an organization's sign-in to the caller's existing account. It is never connected by email address alone.");

        // Phase 158: passkeys and security keys.
        limited.MapPost("/passkey/options", BeginPasskeySignInAsync).WithSummary("Starts signing in with a passkey: what the browser's navigator.credentials.get needs, and a ticket that works once, for five minutes.");
        limited.MapPost("/passkey", PasskeySignInAsync).WithSummary("Signs in with the browser's answer; sets the session cookie. Counts as two-step sign-in.");
        limited.MapGet("/passkey/app", OpenPasskeyPageForApp).WithSummary("Where the mobile app sends the phone's browser: redirects to the web page that asks for the passkey.");
        limited.MapPost("/passkey/app", PasskeySignInForAppAsync).WithSummary("Checks the browser's answer for the mobile app: the address that opens the app with a code for POST /auth/app/session. The browser gets no session.");

        // Phase 134: the mobile app signs in through the phone's browser.
        limited.MapGet("/organization-sso", FindOrganizationSsoAsync)
            .WithSummary("The organization whose identity provider signs in addresses of an email domain (domain=example.org); 404 without one.");
        limited.MapPost("/app/session", CompleteAppSignInAsync)
            .WithSummary("Exchanges the code a browser sign-in returned to the app, with the secret that started it, for a session cookie. A code works once, for two minutes.");

        auth.MapPost("/logout", LogoutAsync).RequireAuthorization().WithMetadata(new AllowedWithoutTwoStep()).WithSummary("Ends the current session.");

        var sessions = auth.MapGroup("/sessions").RequireAuthorization().WithMetadata(new AllowedWithoutTwoStep());
        sessions.MapGet(string.Empty, ListSessionsAsync).WithSummary("Lists the caller's active sessions.");
        sessions.MapDelete("/{sessionId:guid}", RevokeSessionAsync).WithSummary("Revokes one of the caller's sessions.");
        sessions.MapPost("/revoke-others", RevokeOtherSessionsAsync).WithSummary("Revokes every session except the current one.");

        return v1;
    }

    private static Ok<AuthConfigurationResponse> GetConfiguration(
        IOptionsSnapshot<AccountSettings> account,
        IOptions<ExternalAuthenticationSettings> external,
        IOptions<PublicUrlSettings> urls,
        IOptions<Application.Demo.DemoDataSettings> demo,
        ICaptchaVerifier captcha,
        Administration.BrandingLicense branding)
    {
        var settings = account.Value;
        return TypedResults.Ok(new AuthConfigurationResponse(
            settings.EffectiveRegistrationMode != RegistrationModes.Closed,
            settings.RequireConfirmedEmail,
            settings.PasswordMinimumLength,
            new CaptchaConfigurationResponse(captcha.ClientConfiguration.Provider, captcha.ClientConfiguration.SiteKey),
            external.Value.EnabledProviders,
            settings.AutoConfirmEmail,
            demo.Value.Enabled,
            settings.EffectiveRegistrationMode,
            branding.Evaluate().Removed,
            AppSignIn: true,
            App: AppCompatibility.Describe(),
            RememberedDeviceDays: settings.RememberedDeviceDays,
            PasskeyDomain: urls.Value.PasskeyDomain));
    }

    private static Ok<CsrfTokenResponse> GetCsrfToken(HttpContext context, IAntiforgery antiforgery)
    {
        context.Response.Headers.CacheControl = "no-store";
        var tokens = antiforgery.GetAndStoreTokens(context);
        return TypedResults.Ok(new CsrfTokenResponse(tokens.RequestToken!, IdentitySetup.CsrfHeaderName));
    }

    private static async Task<Accepted<AcceptedResponse>> RegisterAsync(
        RegisterRequest request, HttpContext context, AccountService accounts, AuditService audit, CancellationToken cancellationToken)
    {
        await accounts.RegisterAsync(
            new RegisterCommand(request.Email, request.Password, request.DisplayName, request.Language, request.CaptchaToken, RemoteIp(context)),
            cancellationToken).ConfigureAwait(false);

        // Recorded without the address: the response must not reveal whether it was a new account.
        await audit.RecordAsync(AuditActions.Registered, null, cancellationToken: cancellationToken).ConfigureAwait(false);
        return TypedResults.Accepted((string?)null, Accepted);
    }

    private static async Task<NoContent> ConfirmEmailAsync(ConfirmEmailRequest request, AccountService accounts, AuditService audit, CancellationToken cancellationToken)
    {
        await accounts.ConfirmEmailAsync(request.UserId, request.Token ?? string.Empty, request.Password, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.EmailConfirmed, request.UserId, "user", request.UserId.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static async Task<Accepted<AcceptedResponse>> ResendConfirmationAsync(
        EmailActionRequest request, HttpContext context, AccountService accounts, CancellationToken cancellationToken)
    {
        await accounts.ResendConfirmationAsync(request.Email ?? string.Empty, request.CaptchaToken, RemoteIp(context), cancellationToken).ConfigureAwait(false);
        return TypedResults.Accepted((string?)null, Accepted);
    }

    private static async Task<Accepted<AcceptedResponse>> ForgotPasswordAsync(
        EmailActionRequest request, HttpContext context, AccountService accounts, CancellationToken cancellationToken)
    {
        await accounts.ForgotPasswordAsync(request.Email ?? string.Empty, request.CaptchaToken, RemoteIp(context), cancellationToken).ConfigureAwait(false);
        return TypedResults.Accepted((string?)null, Accepted);
    }

    private static async Task<NoContent> ResetPasswordAsync(ResetPasswordRequest request, AccountService accounts, AuditService audit, CancellationToken cancellationToken)
    {
        await accounts.ResetPasswordAsync(request.UserId, request.Token ?? string.Empty, request.NewPassword ?? string.Empty, cancellationToken)
            .ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.PasswordReset, request.UserId, "user", request.UserId.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<CurrentUserResponse>, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        HttpContext context,
        UserManager<RuentisUser> users,
        SignInManager<RuentisUser> signIn,
        SessionService sessions,
        UserProfileService profiles,
        AuditService audit,
        OrganizationDomainEnrollmentService domainEnrollment,
        ITwoStepCredentials twoStep,
        DeviceService devices,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim();
        var user = string.IsNullOrEmpty(email) || string.IsNullOrEmpty(request.Password) || request.Password.Length > AccountService.PasswordMaxLength
            ? null
            : await users.FindByEmailAsync(email).ConfigureAwait(false);
        if (user is null)
        {
            // As much work as for an account, so the time taken does not tell whether there is one.
            _ = users.PasswordHasher.VerifyHashedPassword(NoAccount, NoAccountHash.Value, request.Password is { Length: <= AccountService.PasswordMaxLength } given ? given : "-");

            // The attempted address is not recorded: it may be personal data of someone without an account.
            await AuditSignInAsync(audit, null, false, "unknown_account", cancellationToken).ConfigureAwait(false);
            return Problem(StatusCodes.Status401Unauthorized, ErrorCodes.InvalidCredentials);
        }

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password!, lockoutOnFailure: true).ConfigureAwait(false);
        if (result.IsNotAllowed)
        {
            // Only reachable with the correct password, so it does not reveal account existence.
            await AuditSignInAsync(audit, user.Id, false, "email_not_confirmed", cancellationToken).ConfigureAwait(false);
            return Problem(StatusCodes.Status403Forbidden, ErrorCodes.EmailNotConfirmed);
        }

        if (!result.Succeeded)
        {
            // Wrong password, lock-out and disabled accounts are indistinguishable to the caller.
            var reason = user.DisabledAtUtc is not null ? "disabled" : result.IsLockedOut ? "locked_out" : "wrong_password";
            await AuditSignInAsync(audit, user.Id, false, reason, cancellationToken).ConfigureAwait(false);
            return Problem(StatusCodes.Status401Unauthorized, ErrorCodes.InvalidCredentials);
        }

        IReadOnlyDictionary<string, object?>? details = null;
        var remember = false;
        if (user.TwoFactorEnabled)
        {
            // Only reachable with the correct password.
            var secondStep = "remembered_device";
            if (!string.IsNullOrWhiteSpace(request.Code))
            {
                var check = await twoStep.CheckCodeAsync(user.Id, request.Code.Length > 64 ? string.Empty : request.Code, cancellationToken).ConfigureAwait(false);
                if (check is TwoStepCheck.Wrong or TwoStepCheck.Locked)
                {
                    await AuditSignInAsync(audit, user.Id, false, "wrong_code", cancellationToken).ConfigureAwait(false);
                    return Problem(StatusCodes.Status401Unauthorized, check == TwoStepCheck.Locked ? ErrorCodes.TwoStepLocked : ErrorCodes.TwoStepCodeInvalid);
                }

                secondStep = check == TwoStepCheck.AcceptedRecoveryCode ? "recovery_code" : "app";
                remember = request.RememberDevice;
            }
            else if (!await devices.IsRememberedAsync(user.Id, DeviceCookie.Read(context, user.Id), cancellationToken).ConfigureAwait(false))
            {
                return Problem(StatusCodes.Status401Unauthorized, ErrorCodes.TwoStepRequired);
            }

            details = new Dictionary<string, object?> { ["second_step"] = secondStep };
        }

        var sessionId = await SessionSignIn.SignInAsync(
            context, signIn, sessions, user, request.RememberMe, details is null ? SessionSignInMethod.Password : SessionSignInMethod.TwoStep, cancellationToken, remember).ConfigureAwait(false);
        await domainEnrollment.EnrollIfEligibleAsync(user.Id, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.SignIn, user.Id, "user", user.Id.ToString(), details, cancellationToken: cancellationToken).ConfigureAwait(false);
        var current = await profiles.GetCurrentAsync(user.Id, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(await UserEndpoints.DescribeAsync(context, current, sessionId, cancellationToken).ConfigureAwait(false));
    }

    private const string PasskeyProvider = "passkey";

    private static readonly RuentisUser NoAccount = new();
    private static readonly Lazy<string> NoAccountHash = new(() => new PasswordHasher<RuentisUser>().HashPassword(NoAccount, Guid.NewGuid().ToString()));

    private static async Task<Ok<PasskeyRequestResponse>> BeginPasskeySignInAsync(HttpContext context, PasskeyService passkeys, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(PasskeyEndpoints.ToResponse(await passkeys.BeginSignInAsync(cancellationToken).ConfigureAwait(false)));
    }

    private static async Task<Results<Ok<CurrentUserResponse>, ProblemHttpResult>> PasskeySignInAsync(
        PasskeySignInRequest request, HttpContext context, PasskeyService passkeys, UserManager<RuentisUser> users, SignInManager<RuentisUser> signIn,
        SessionService sessions, UserProfileService profiles, AuditService audit, OrganizationDomainEnrollmentService domainEnrollment, CancellationToken cancellationToken)
    {
        var (user, problem) = await CheckPasskeyAsync(request.Ticket, request.Credential, passkeys, users, signIn, audit, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return problem!;
        }

        var sessionId = await SessionSignIn.SignInAsync(context, signIn, sessions, user, request.RememberMe, SessionSignInMethod.Passkey, cancellationToken).ConfigureAwait(false);
        await domainEnrollment.EnrollIfEligibleAsync(user.Id, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.SignIn, user.Id, "user", user.Id.ToString(),
            new Dictionary<string, object?> { ["provider"] = PasskeyProvider }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var current = await profiles.GetCurrentAsync(user.Id, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(await UserEndpoints.DescribeAsync(context, current, sessionId, cancellationToken).ConfigureAwait(false));
    }

    private static Results<RedirectHttpResult, ProblemHttpResult> OpenPasskeyPageForApp(string? app, IOptions<PublicUrlSettings> urls) =>
        AppSignIn.IsChallenge(app)
            ? TypedResults.Redirect(urls.Value.Link("sign-in/passkey", ("app", app!)).AbsoluteUri)
            : Problem(StatusCodes.Status400BadRequest, ErrorCodes.AppSignInInvalid);

    private static async Task<Results<Ok<PasskeyAppSignInResponse>, ProblemHttpResult>> PasskeySignInForAppAsync(
        PasskeyAppSignInRequest request, PasskeyService passkeys, UserManager<RuentisUser> users, SignInManager<RuentisUser> signIn,
        AppSignIn appSignIn, AuditService audit, OrganizationDomainEnrollmentService domainEnrollment, CancellationToken cancellationToken)
    {
        if (!AppSignIn.IsChallenge(request.App))
        {
            return Problem(StatusCodes.Status400BadRequest, ErrorCodes.AppSignInInvalid);
        }

        var (user, problem) = await CheckPasskeyAsync(request.Ticket, request.Credential, passkeys, users, signIn, audit, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return problem!;
        }

        await domainEnrollment.EnrollIfEligibleAsync(user.Id, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new PasskeyAppSignInResponse(appSignIn.SuccessAddress(user.Id, PasskeyProvider, request.App!)));
    }

    /// <summary>The account behind a valid passkey that may sign in now, or what to answer instead.</summary>
    private static async Task<(RuentisUser? User, ProblemHttpResult? Problem)> CheckPasskeyAsync(
        string? ticket, JsonElement? credential, PasskeyService passkeys, UserManager<RuentisUser> users, SignInManager<RuentisUser> signIn,
        AuditService audit, CancellationToken cancellationToken)
    {
        var userId = await passkeys.CheckSignInAsync(ticket, credential?.GetRawText(), cancellationToken).ConfigureAwait(false);
        var user = userId is { } id ? await users.FindByIdAsync(id.ToString()).ConfigureAwait(false) : null;
        var refused = user switch
        {
            null => "passkey_not_accepted",
            { DisabledAtUtc: not null } => "disabled",
            _ when await users.IsLockedOutAsync(user).ConfigureAwait(false) => "locked_out",
            _ when !await signIn.CanSignInAsync(user).ConfigureAwait(false) => "email_not_confirmed",
            _ => null,
        };
        if (refused is null)
        {
            return (user, null);
        }

        await AuditSignInAsync(audit, user?.Id, false, refused, cancellationToken).ConfigureAwait(false);
        return (null, refused == "email_not_confirmed"
            ? Problem(StatusCodes.Status403Forbidden, ErrorCodes.EmailNotConfirmed)
            : Problem(StatusCodes.Status401Unauthorized, ErrorCodes.PasskeyNotAccepted));
    }

    private static async Task<NoContent> LogoutAsync(
        HttpContext context, SignInManager<RuentisUser> signIn, SessionService sessions, RealtimeService realtime,
        Application.PrivateChats.PrivateChatService privateChats, AuditService audit, CancellationToken cancellationToken)
    {
        var userId = context.User.RequireUserId();
        await audit.RecordAsync(AuditActions.SignOut, userId, "user", userId.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        if (context.User.GetSessionId() is { } sessionId)
        {
            await sessions.RevokeAsync(userId, sessionId, forgetDevice: false, cancellationToken).ConfigureAwait(false);

            // Private chats live as long as the session that started them; end them while the
            // connections are still open, so both people are told.
            await privateChats.EndForSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
            realtime.CloseSession(sessionId);
        }

        await signIn.SignOutAsync().ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static Results<ChallengeHttpResult, ProblemHttpResult> ExternalChallenge(
        string provider, string? returnUrl, string? app, IOptions<ExternalAuthenticationSettings> external, SignInManager<RuentisUser> signIn)
    {
        if (app is not null && !AppSignIn.IsChallenge(app))
        {
            return Problem(StatusCodes.Status400BadRequest, ErrorCodes.AppSignInInvalid);
        }

        var selected = ExternalProviders.Find(provider);
        if (selected is null || !external.Value.EnabledProviders.Contains(selected.Name))
        {
            return Problem(StatusCodes.Status404NotFound, ErrorCodes.ExternalProviderNotEnabled);
        }

        var callback = $"/api/v1/auth/external/callback?{Target(returnUrl, app)}";
        var properties = signIn.ConfigureExternalAuthenticationProperties(selected.Scheme, callback);
        if (app is not null)
        {
            properties.Items[AppSignIn.PropertyName] = "1";
            if (selected != ExternalProviders.Apple)
            {
                // The browser may still be signed in there: ask which account, never pick one silently.
                properties.SetParameter("prompt", "select_account");
            }
        }

        return TypedResults.Challenge(properties, [selected.Scheme]);
    }

    private static string Target(string? returnUrl, string? app) => app is null
        ? $"returnUrl={Uri.EscapeDataString(LocalReturnUrl.Normalize(returnUrl))}"
        : $"app={app}";

    private static RedirectHttpResult SignInFailed(PublicUrlSettings urls, string? app, string code) => TypedResults.Redirect(
        app is null ? urls.Link("sign-in", ("error", code)).AbsoluteUri : AppSignIn.FailureAddress(code));

    private static async Task<Results<Ok<OrganizationSsoSignInResponse>, ProblemHttpResult>> FindOrganizationSsoAsync(
        string? domain, OrganizationDomainService organizations, CancellationToken cancellationToken) =>
        await organizations.FindSsoByEmailDomainAsync(domain, cancellationToken).ConfigureAwait(false) is { } organization
            ? TypedResults.Ok(new OrganizationSsoSignInResponse(organization.Id, organization.Name))
            : Problem(StatusCodes.Status404NotFound, ErrorCodes.OrganizationSsoNotFound);

    private static async Task<Results<Ok<CurrentUserResponse>, ProblemHttpResult>> CompleteAppSignInAsync(
        AppSignInRequest request, HttpContext context, AppSignIn appSignIn, UserManager<RuentisUser> users,
        SignInManager<RuentisUser> signIn, SessionService sessions, UserProfileService profiles, AuditService audit,
        CancellationToken cancellationToken)
    {
        var ticket = appSignIn.Redeem(request.Code, request.Verifier);
        var user = ticket is null ? null : await users.FindByIdAsync(ticket.UserId.ToString()).ConfigureAwait(false);
        if (user is null || user.DisabledAtUtc is not null || await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            await AuditSignInAsync(audit, user?.Id, false, "app_sign_in_invalid", cancellationToken).ConfigureAwait(false);
            return Problem(StatusCodes.Status400BadRequest, ErrorCodes.AppSignInInvalid);
        }

        var sessionId = await SessionSignIn.SignInAsync(context, signIn, sessions, user, persistent: true,
            ticket!.Provider == PasskeyProvider ? SessionSignInMethod.Passkey : SessionSignInMethod.Provider, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.SignIn, user.Id, "user", user.Id.ToString(),
            new Dictionary<string, object?> { ["provider"] = ticket.Provider, ["app"] = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var current = await profiles.GetCurrentAsync(user.Id, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(await UserEndpoints.DescribeAsync(context, current, sessionId, cancellationToken).ConfigureAwait(false));
    }

    private static async Task<RedirectHttpResult> ExternalCallbackAsync(
        string? returnUrl,
        string? app,
        string? remoteError,
        HttpContext context,
        UserManager<RuentisUser> users,
        SignInManager<RuentisUser> signIn,
        SessionService sessions,
        AccountService accounts,
        IOptions<PublicUrlSettings> urls,
        OrganizationDomainEnrollmentService domainEnrollment,
        AppSignIn appSignIn,
        IDataProtectionProvider protection,
        CancellationToken cancellationToken)
    {
        app = AppSignIn.IsChallenge(app) ? app : null;
        RedirectHttpResult Fail(string code) => SignInFailed(urls.Value, app, code);

        if (!string.IsNullOrEmpty(remoteError))
        {
            return Fail("external_sign_in_cancelled");
        }

        var info = await signIn.GetExternalLoginInfoAsync().ConfigureAwait(false);
        if (info is null || ExternalProviders.FindByScheme(info.LoginProvider) is not { } provider)
        {
            return Fail("external_sign_in_failed");
        }

        try
        {
            var user = await users.FindByLoginAsync(info.LoginProvider, info.ProviderKey).ConfigureAwait(false);
            if (user is null)
            {
                var provisioned = await accounts.ProvisionExternalAccountAsync(
                    new ExternalLoginReference(info.LoginProvider, info.ProviderKey, info.Principal.FindFirstValue(ClaimTypes.Name) ?? string.Empty),
                    info.Principal.FindFirstValue(ClaimTypes.Email),
                    provider.VouchesForEmail(info.Principal),
                    invitationRequired: true,
                    context.Request.Headers.AcceptLanguage.ToString().Split(',', 2)[0].Split('-', 2)[0],
                    cancellationToken).ConfigureAwait(false);
                if (!provisioned.Succeeded)
                {
                    return Fail(provisioned.ErrorCode!);
                }

                user = await users.FindByIdAsync(provisioned.UserId!.Value.ToString()).ConfigureAwait(false);
            }

            if (user is null || await users.IsLockedOutAsync(user).ConfigureAwait(false))
            {
                return Fail("external_sign_in_failed");
            }

            if (!user.EmailConfirmed && users.Options.SignIn.RequireConfirmedEmail)
            {
                return Fail(ErrorCodes.EmailNotConfirmed);
            }

            await AppleSignIn.KeepRefreshTokenAsync(users, user, info, protection).ConfigureAwait(false);
            await domainEnrollment.EnrollIfEligibleAsync(user.Id, cancellationToken).ConfigureAwait(false);
            if (app is not null)
            {
                // The browser gets no session of its own: only the app does.
                return TypedResults.Redirect(appSignIn.SuccessAddress(user.Id, provider.Name, app));
            }

            await SessionSignIn.SignInAsync(context, signIn, sessions, user, persistent: true, SessionSignInMethod.Provider, cancellationToken).ConfigureAwait(false);
            return TypedResults.Redirect(LocalReturnUrl.Resolve(urls.Value.BaseUri, returnUrl));
        }
        finally
        {
            await context.SignOutAsync(IdentityConstants.ExternalScheme).ConfigureAwait(false);
        }
    }

    private static async Task<Results<ChallengeHttpResult, RedirectHttpResult, ProblemHttpResult>> OrganizationSsoChallengeAsync(
        Guid organizationId, string? returnUrl, string? app, OrganizationDomainService organizations,
        IDataProtectionProvider protection, OrganizationOidcSchemeManager schemes, SignInManager<RuentisUser> signIn, IOptions<PublicUrlSettings> urls,
        ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (app is not null && !AppSignIn.IsChallenge(app)) return Problem(StatusCodes.Status400BadRequest, ErrorCodes.AppSignInInvalid);
        var settings = await organizations.GetSsoForSignInAsync(organizationId, cancellationToken).ConfigureAwait(false);
        if (settings is null) return SignInFailed(urls.Value, app, "external_sign_in_failed");

        try
        {
            var secret = protection.CreateProtector("Audorix.KnockTwice.OrganizationSso.ClientSecret.v1")
                .Unprotect(settings.ProtectedClientSecret);
            await schemes.EnsureRegisteredAsync(settings, secret).ConfigureAwait(false);
            if (!await schemes.CanReachAsync(organizationId, loggers.CreateLogger<OrganizationOidcSchemeManager>(), cancellationToken).ConfigureAwait(false))
            {
                return SignInFailed(urls.Value, app, "external_sign_in_failed");
            }
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return SignInFailed(urls.Value, app, "external_sign_in_failed");
        }

        var complete = $"/api/v1/auth/organization-sso/complete/{organizationId:D}?{Target(returnUrl, app)}";
        var scheme = OrganizationOidcSchemeRegistry.SchemeName(organizationId);

        // Names the provider in the external cookie; without it the completion finds no sign-in.
        var properties = signIn.ConfigureExternalAuthenticationProperties(scheme, complete);
        if (app is not null) properties.Items[AppSignIn.PropertyName] = "1";
        return TypedResults.Challenge(properties, [scheme]);
    }

    private static async Task<RedirectHttpResult> OrganizationSsoCompleteAsync(
        Guid organizationId, string? returnUrl, string? app, HttpContext context, UserManager<RuentisUser> users,
        SignInManager<RuentisUser> signIn, AccountService accounts, SessionService sessions,
        OrganizationDomainService organizations, OrganizationDomainEnrollmentService enrollment,
        AuditService audit, IOptions<PublicUrlSettings> urls, AppSignIn appSignIn, OrganizationSsoConnection connection,
        Application.DirectorySync.DirectoryPeopleService directory, CancellationToken cancellationToken)
    {
        app = AppSignIn.IsChallenge(app) ? app : null;
        RedirectHttpResult Fail() => SignInFailed(urls.Value, app, "external_sign_in_failed");
        try
        {
            var settings = await organizations.GetSsoForSignInAsync(organizationId, cancellationToken).ConfigureAwait(false);
            var info = await signIn.GetExternalLoginInfoAsync().ConfigureAwait(false);
            if (settings is null || info is null
                || !string.Equals(info.LoginProvider, OrganizationOidcSchemeRegistry.SchemeName(organizationId), StringComparison.Ordinal))
                return Fail();

            var email = info.Principal.FindFirstValue(ClaimTypes.Email) ?? info.Principal.FindFirstValue("email");
            var subject = info.ProviderKey;
            var verified = info.Principal.FindFirstValue("email_verified");
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(subject)
                || !string.Equals(verified, "true", StringComparison.OrdinalIgnoreCase)
                || !EmailMatchesOrganizationDomain(email, settings.VerifiedDomains))
                return Fail();

            var loginProvider = OrganizationSsoConnection.LoginProvider(organizationId);
            var providerKey = Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(settings.Issuer + "\n" + subject)));
            var user = await users.FindByLoginAsync(loginProvider, providerKey).ConfigureAwait(false);
            if (user is null)
            {
                user = await users.FindByEmailAsync(email.Trim()).ConfigureAwait(false);
                if (user is not null)
                {
                    if (!user.EmailConfirmed || !string.Equals(user.Email, email.Trim(), StringComparison.OrdinalIgnoreCase)) return Fail();

                    // Whoever runs the identity provider can name any address of the domain. The person connects their
                    // account themselves, signed in the way they used until now (Phase 163). An account that the
                    // organization's own directory created, and that has no way to sign in yet, needs no such step (Phase 164).
                    if (!await directory.IsUnusedAccountOfAsync(organizationId, user.Id, cancellationToken).ConfigureAwait(false))
                    {
                        var ticket = ("ticket", connection.CreateTicket(user.Id, organizationId, providerKey));
                        return TypedResults.Redirect((app is null
                            ? urls.Value.Link("connect-sign-in", ticket)
                            : urls.Value.Link("connect-sign-in", ticket, ("app", "1"))).AbsoluteUri);
                    }

                    if (user.DisabledAtUtc is not null
                        || !(await users.AddLoginAsync(user, new UserLoginInfo(loginProvider, providerKey, settings.OrganizationName)).ConfigureAwait(false)).Succeeded) return Fail();
                }
                else
                {
                    if (!settings.AutomaticEnrollmentEnabled) return Fail();
                    var displayName = info.Principal.FindFirstValue(ClaimTypes.Name) ?? info.Principal.FindFirstValue("name") ?? string.Empty;
                    var provisioned = await accounts.ProvisionExternalAccountAsync(
                        new ExternalLoginReference(loginProvider, providerKey, displayName), email, emailVerified: true, invitationRequired: false,
                        context.Request.Headers.AcceptLanguage.ToString().Split(',', 2)[0].Split('-', 2)[0], cancellationToken).ConfigureAwait(false);
                    if (!provisioned.Succeeded) return Fail();
                    user = await users.FindByIdAsync(provisioned.UserId!.Value.ToString()).ConfigureAwait(false);
                }
            }

            if (user is null || !user.EmailConfirmed || user.DisabledAtUtc is not null
                || await users.IsLockedOutAsync(user).ConfigureAwait(false)) return Fail();

            await enrollment.EnrollIfEligibleAsync(user.Id, cancellationToken).ConfigureAwait(false);
            if (!await enrollment.HasActiveMembershipAsync(organizationId, user.Id, cancellationToken).ConfigureAwait(false)) return Fail();
            if (app is not null) return TypedResults.Redirect(appSignIn.SuccessAddress(user.Id, "organization_sso", app));

            await SessionSignIn.SignInAsync(context, signIn, sessions, user, persistent: true, SessionSignInMethod.Provider, cancellationToken).ConfigureAwait(false);
            await audit.RecordAsync(AuditActions.SignIn, user.Id, "organization", organizationId.ToString(),
                new Dictionary<string, object?> { ["provider"] = "organization_sso" }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return TypedResults.Redirect(LocalReturnUrl.Resolve(urls.Value.BaseUri, returnUrl));
        }
        finally
        {
            await context.SignOutAsync(IdentityConstants.ExternalScheme).ConfigureAwait(false);
        }
    }

    private static async Task<Results<Ok<OrganizationSsoConnectResponse>, ProblemHttpResult>> DescribeOrganizationSsoConnectionAsync(
        string? ticket, HttpContext context, OrganizationSsoConnection connection, CancellationToken cancellationToken) =>
        await connection.FindOrganizationAsync(context.User.RequireUserId(), ticket, cancellationToken).ConfigureAwait(false) is { } organization
            ? TypedResults.Ok(new OrganizationSsoConnectResponse(organization.OrganizationName))
            : Problem(StatusCodes.Status400BadRequest, ErrorCodes.OrganizationSsoConnectInvalid);

    private static async Task<Results<NoContent, ProblemHttpResult>> ConnectOrganizationSsoAsync(
        ConnectOrganizationSsoRequest request, HttpContext context, OrganizationSsoConnection connection, CancellationToken cancellationToken) =>
        await connection.ConnectAsync(context.User.RequireUserId(), request.Ticket, cancellationToken).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : Problem(StatusCodes.Status400BadRequest, ErrorCodes.OrganizationSsoConnectInvalid);

    private static bool EmailMatchesOrganizationDomain(string email, IReadOnlyList<string> verifiedDomains)
    {
        var at = email.LastIndexOf('@');
        if (at <= 0 || at == email.Length - 1) return false;
        string domain;
        try { domain = VerifiedOrganizationDomain.NormalizeDomain(email[(at + 1)..]); }
        catch (DomainRuleException) { return false; }
        return verifiedDomains.Contains(domain, StringComparer.OrdinalIgnoreCase);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task<Ok<IReadOnlyList<SessionResponse>>> ListSessionsAsync(
        HttpContext context, SessionService sessions, CancellationToken cancellationToken)
    {
        var current = context.User.GetSessionId();
        var list = await sessions.ListActiveAsync(context.User.RequireUserId(), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<SessionResponse> response = list
            .Select(s => new SessionResponse(s.Id, s.Description, s.CreatedAtUtc, s.LastSeenAtUtc, s.ExpiresAtUtc, s.Persistent, s.Id == current))
            .ToList();
        return TypedResults.Ok(response);
    }

    private static async Task<NoContent> RevokeSessionAsync(
        Guid sessionId, HttpContext context, SessionService sessions, SignInManager<RuentisUser> signIn, RealtimeService realtime,
        Application.PrivateChats.PrivateChatService privateChats, AuditService audit, CancellationToken cancellationToken)
    {
        await sessions.RevokeAsync(context.User.RequireUserId(), sessionId, forgetDevice: true, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.SessionRevoked, context.User.RequireUserId(), "session", sessionId.ToString(), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await privateChats.EndForSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
        realtime.CloseSession(sessionId);
        if (context.User.GetSessionId() == sessionId)
        {
            await signIn.SignOutAsync().ConfigureAwait(false);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Ok<RevokedSessionsResponse>> RevokeOtherSessionsAsync(
        HttpContext context, SessionService sessions, RealtimeService realtime, Application.PrivateChats.PrivateChatService privateChats,
        AuditService audit, CancellationToken cancellationToken)
    {
        var revoked = await sessions.RevokeAllAsync(context.User.RequireUserId(), context.User.RequireSessionId(), cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.OtherSessionsRevoked, context.User.RequireUserId(), "user", context.User.RequireUserId().ToString(),
            new Dictionary<string, object?> { ["count"] = revoked }, cancellationToken: cancellationToken).ConfigureAwait(false);
        await privateChats.SweepAsync(cancellationToken).ConfigureAwait(false);
        await realtime.CloseRevokedSessionsAsync(cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new RevokedSessionsResponse(revoked));
    }

    private static Task AuditSignInAsync(AuditService audit, Guid? userId, bool succeeded, string? reason, CancellationToken cancellationToken) =>
        audit.RecordAsync(AuditActions.SignIn, userId, userId is null ? null : "user", userId?.ToString(),
            reason is null ? null : new Dictionary<string, object?> { ["reason"] = reason }, succeeded, cancellationToken);

    internal static ProblemHttpResult Problem(int status, string code) =>
        TypedResults.Problem(statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });

    private static string? RemoteIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString();
}

/// <summary>Starts a server-side session and issues the authentication cookie that references it.</summary>
internal static class SessionSignIn
{
    /// <summary>Returns the id of the new session.</summary>
    public static async Task<Guid> SignInAsync(
        HttpContext context, SignInManager<RuentisUser> signIn, SessionService sessions, RuentisUser user, bool persistent, SessionSignInMethod method,
        CancellationToken cancellationToken, bool rememberDevice = false)
    {
        var client = ClientDescription.FromUserAgent(context.Request.Headers.UserAgent);
        var device = await context.RequestServices.GetRequiredService<DeviceService>()
            .RecordSignInAsync(user.Id, DeviceCookie.Read(context, user.Id), client, rememberDevice, cancellationToken).ConfigureAwait(false);
        DeviceCookie.Write(context, user.Id, device.Secret);
        var session = await sessions.StartAsync(user.Id, client, persistent, method, device.DeviceId, cancellationToken).ConfigureAwait(false);
        await ReissueCookieAsync(signIn, user, session.Id, persistent).ConfigureAwait(false);
        return session.Id;
    }

    /// <summary>Issues a fresh cookie for an existing session (for example after the security stamp changed).</summary>
    public static Task ReissueCookieAsync(SignInManager<RuentisUser> signIn, RuentisUser user, Guid sessionId, bool persistent) =>
        signIn.SignInWithClaimsAsync(user, new AuthenticationProperties { IsPersistent = persistent }, [new Claim(RuentisClaims.SessionId, sessionId.ToString())]);
}
