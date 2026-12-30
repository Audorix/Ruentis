using System.Text.Json;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Contracts.V1.Auth;
using Audorix.Ruentis.Contracts.V1.Users;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Audorix.Ruentis.Api.Endpoints;

/// <summary>Starts adding a passkey or signing in with one (Phase 158).</summary>
/// <param name="Options">For the browser: <c>navigator.credentials.create</c> or <c>get</c>, as WebAuthn JSON.</param>
/// <param name="Ticket">Send it back with the browser's answer. It works once, for five minutes.</param>
internal sealed record PasskeyRequestResponse(JsonElement Options, string Ticket);

/// <param name="Credential">The browser's answer as WebAuthn JSON.</param>
internal sealed record PasskeySignInRequest(string? Ticket, JsonElement? Credential, bool RememberMe = false);

/// <param name="App">The SHA-256 the mobile app started the sign-in with.</param>
internal sealed record PasskeyAppSignInRequest(string? Ticket, JsonElement? Credential, string? App);

/// <param name="Name">Empty: named after the browser, for example "Firefox on Windows".</param>
internal sealed record AddPasskeyRequest(string? Ticket, JsonElement? Credential, string? Name);

/// <summary><c>/api/v1/users/me/passkeys</c>: the signed-in person's passkeys and security keys (Phase 158).</summary>
internal static class PasskeyEndpoints
{
    public static void MapPasskeyEndpoints(this RouteGroupBuilder me)
    {
        var group = me.MapGroup("/passkeys").WithMetadata(new AllowedWithoutTwoStep());
        group.MapGet(string.Empty, ListAsync).WithSummary("The caller's passkeys and security keys.");
        group.MapPut("/{id}", RenameAsync).WithSummary("Renames a passkey.");

        var limited = group.MapGroup(string.Empty).RequireRateLimiting(IdentitySetup.AuthRateLimitPolicy);
        limited.MapPost("/options", BeginAsync).WithSummary("Starts adding a passkey after confirming the password, and a code with two-step sign-in: what the browser's navigator.credentials.create needs. Nothing changes yet.");
        limited.MapPost(string.Empty, AddAsync).WithSummary("Adds the passkey the browser created and tells the person by email. At most 20 per person.");
        limited.MapPost("/{id}/remove", RemoveAsync).WithSummary("Removes a passkey after confirming the password, and a code with two-step sign-in. Sessions go on.");
    }

    internal static PasskeyRequestResponse ToResponse(PasskeyRequest request) =>
        new(JsonSerializer.Deserialize<JsonElement>(request.OptionsJson), request.Ticket);

    private static async Task<Ok<IReadOnlyList<PasskeyResponse>>> ListAsync(HttpContext context, PasskeyService passkeys, CancellationToken cancellationToken)
    {
        IReadOnlyList<PasskeyResponse> list = (await passkeys.ListAsync(context.User.RequireUserId(), cancellationToken).ConfigureAwait(false)).Select(ToResponse).ToList();
        return TypedResults.Ok(list);
    }

    private static async Task<Ok<PasskeyRequestResponse>> BeginAsync(
        ConfirmPasskeyRequest request, HttpContext context, PasskeyService passkeys, CancellationToken cancellationToken)
    {
        var begun = await passkeys.BeginAddingAsync(
            context.User.RequireUserId(), context.User.RequireSessionId(), request.Password, request.Code, cancellationToken).ConfigureAwait(false);
        context.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(ToResponse(begun));
    }

    private static async Task<Ok<PasskeyResponse>> AddAsync(
        AddPasskeyRequest request, HttpContext context, PasskeyService passkeys, CancellationToken cancellationToken) =>
        TypedResults.Ok(ToResponse(await passkeys.AddAsync(
            context.User.RequireUserId(), context.User.RequireSessionId(), request.Ticket, request.Credential?.GetRawText(), request.Name,
            ClientDescription.FromUserAgent(context.Request.Headers.UserAgent), cancellationToken).ConfigureAwait(false)));

    private static async Task<NoContent> RenameAsync(
        string id, RenamePasskeyRequest request, HttpContext context, PasskeyService passkeys, CancellationToken cancellationToken)
    {
        await passkeys.RenameAsync(context.User.RequireUserId(), id, request.Name, cancellationToken).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> RemoveAsync(
        string id, ConfirmPasskeyRequest request, HttpContext context, PasskeyService passkeys, CancellationToken cancellationToken)
    {
        await passkeys.RemoveAsync(
            context.User.RequireUserId(), context.User.RequireSessionId(), id, request.Password, request.Code, cancellationToken).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static PasskeyResponse ToResponse(Passkey passkey) => new(passkey.Id, passkey.Name, passkey.CreatedAtUtc, passkey.Synced);
}
