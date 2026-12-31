using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Contracts.V1.Conversations;
using Audorix.Ruentis.Domain.Integrations;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Integrations;

/// <summary>Incoming messages (Phase 169, ADR-072): managing a channel's addresses, and posting to one.</summary>
internal static class IncomingMessageEndpoints
{
    public const string RateLimitPolicy = "incoming-messages";
    public const int MaxBodyBytes = 64 * 1024;

    /// <summary>Per client address, whatever secret it tries. Several systems can share one address.</summary>
    private const int RequestsPerMinute = 300;

    public static void AddRateLimit(IServiceCollection services) =>
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(RateLimitPolicy, context =>
        {
            var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var counter = context.RequestServices.GetRequiredService<IRateCounter>();
            return RateLimitPartition.Get($"incoming|{address}", _ => new ScaleOut.CounterRateLimiter(counter, $"incoming-ip:{address}", RequestsPerMinute, TimeSpan.FromMinutes(1)));
        }));

    public static void MapIncomingAddressEndpoints(this RouteGroupBuilder v1)
    {
        var addresses = v1.MapGroup("/channels/{channelId:guid}/incoming-addresses").RequireAuthorization().WithTags("Channels");
        addresses.MapGet(string.Empty, async (Guid channelId, HttpContext http, IncomingMessageService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(http.User.RequireUserId(), channelId, ct)).Select(ToResponse).ToList()))
            .WithSummary("The secret web addresses other systems post to, without the secrets (managers).");
        addresses.MapPost(string.Empty, async (
            Guid channelId, CreateIncomingAddressRequest request, HttpContext http, IncomingMessageService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            var (address, secret) = await service.CreateAsync(http.User.RequireUserId(), channelId, request.Name, ct);
            return TypedResults.Created($"/api/v1/channels/{channelId}/incoming-addresses", ToSecret(address, secret, urls.Value));
        }).WithSummary("Makes an address (managers). The whole address is shown only in this answer.");
        addresses.MapPost("/{addressId:guid}/secret", async (
            Guid channelId, Guid addressId, HttpContext http, IncomingMessageService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            var (address, secret) = await service.ReplaceAsync(http.User.RequireUserId(), channelId, addressId, ct);
            return TypedResults.Ok(ToSecret(address, secret, urls.Value));
        }).WithSummary("Replaces an address (managers). The previous one stops working at once.");
        addresses.MapDelete("/{addressId:guid}", async (Guid channelId, Guid addressId, HttpContext http, IncomingMessageService service, CancellationToken ct) =>
        {
            await service.RemoveAsync(http.User.RequireUserId(), channelId, addressId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes an address (managers). Its messages stay.");
    }

    /// <summary>Outside the group with antiforgery tokens: the secret in the address is what allows the request.</summary>
    public static void MapIncomingMessages(this WebApplication app) =>
        app.MapPost("/api/v1/incoming/{secret}", async (string secret, HttpContext http, IncomingMessageService service, CancellationToken ct) =>
        {
            await service.PostAsync(secret, await ReadTextAsync(http.Request, ct), ct);
            return Results.NoContent();
        })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicy)
            .WithTags("Channels")
            .Produces(StatusCodes.Status204NoContent)
            .WithSummary("Posts a message in the channel the secret address belongs to: JSON with \"text\", a form with the field text, or plain text.");

    private static async Task<string> ReadTextAsync(HttpRequest request, CancellationToken ct)
    {
        var buffer = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        if (length > MaxBodyBytes)
        {
            throw new PayloadTooLargeException("incoming_message_too_large");
        }

        var body = Encoding.UTF8.GetString(buffer, 0, length).TrimStart('\uFEFF');
        var type = request.ContentType ?? string.Empty;
        if (type.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase))
        {
            return body;
        }

        // Many tools send JSON without saying so, some of them as a form.
        if (type.Contains("json", StringComparison.OrdinalIgnoreCase) || body.AsSpan().TrimStart().StartsWith("{"))
        {
            return TextOf(body);
        }

        return type.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)
            ? QueryHelpers.ParseQuery(body).TryGetValue("text", out var text) ? text.ToString() : throw Unreadable()
            : type.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) ? throw Unreadable() : body;
    }

    private static string TextOf(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
                ? text.GetString()!
                : throw Unreadable();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw Unreadable(); // Not JSON, or a text with half a character.
        }
    }

    private static RequestValidationException Unreadable() => new("text", "incoming_message_unreadable");

    private static IncomingAddressSecretResponse ToSecret(IncomingAddress address, string secret, PublicUrlSettings urls) =>
        new(ToResponse(address), new Uri(urls.BaseUri, "api/v1/incoming/" + secret).AbsoluteUri);

    private static IncomingAddressResponse ToResponse(IncomingAddress address) => new(
        address.Id, address.Name, address.SecretEnding, new DateTimeOffset(address.CreatedAtTicks, TimeSpan.Zero),
        address.LastUsedAtTicks is { } used ? new DateTimeOffset(used, TimeSpan.Zero) : null);
}
