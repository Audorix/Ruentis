using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.DirectorySync;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Contracts.V1.Organizations;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.DirectorySync;

/// <summary>
/// Phase 164: an organization's directory, such as Microsoft Entra ID or Okta, manages its members with SCIM 2.0
/// (RFC 7643 and 7644) below <c>/api/scim/v2</c>. The token says which organization. Owners connect the directory
/// below <c>/api/v1/organizations/{id}/directory</c>.
/// </summary>
internal static class ScimEndpoints
{
    public const string BasePath = "/api/scim/v2";

    private const string ContentType = "application/scim+json";
    private const string RateLimitPolicy = "scim";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const int DefaultPageSize = 100;
    private const long MaxBodyBytes = 256 * 1024;

    /// <summary>A directory sends many requests in a row when it is connected; Microsoft asks for 25 a second.</summary>
    private const int RequestsPerMinute = 3000;

    public static IServiceCollection AddRuentisDirectorySync(this IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, DirectoryAuthenticationHandler>(DirectoryAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder().AddPolicy(DirectoryAuthenticationHandler.Policy, p =>
            p.AddAuthenticationSchemes(DirectoryAuthenticationHandler.SchemeName).RequireAuthenticatedUser());
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(RateLimitPolicy, context =>
        {
            var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var counter = context.RequestServices.GetRequiredService<IRateCounter>();
            return RateLimitPartition.Get($"scim|{address}", _ => new ScaleOut.CounterRateLimiter(counter, $"scim:{address}", RequestsPerMinute, TimeSpan.FromMinutes(1)));
        }));
        return services;
    }

    public static RouteGroupBuilder MapDirectoryEndpoints(this RouteGroupBuilder v1)
    {
        var directory = v1.MapGroup("/organizations/{organizationId:guid}/directory").RequireAuthorization().WithTags("Organizations");
        directory.MapGet("", async (Guid organizationId, HttpContext http, DirectoryConnectionService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetAsync(http.User.RequireUserId(), organizationId, ct), urls.Value)))
            .WithSummary("The organization's connection to its directory, without the token (owners).");
        directory.MapPost("/token", async (Guid organizationId, HttpContext http, DirectoryConnectionService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            var (view, token) = await service.ConnectAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.Ok(new OrganizationDirectoryTokenResponse(ToResponse(view, urls.Value), token));
        }).WithSummary("Connects a directory or makes a new token (owners). The token is in this answer only; the previous one stops working at once.");
        directory.MapDelete("", async (Guid organizationId, HttpContext http, DirectoryConnectionService service, CancellationToken ct) =>
        {
            await service.DisconnectAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Disconnects the directory (owners). Its token stops working at once; members stay as they are.");
        return v1;
    }

    /// <summary>Outside <c>/api/v1</c>: the contract is the standard's, and there is no browser that needs an antiforgery token.</summary>
    public static void MapRuentisScim(this WebApplication app)
    {
        var scim = app.MapGroup(BasePath).RequireAuthorization(DirectoryAuthenticationHandler.Policy).RequireRateLimiting(RateLimitPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes)).ExcludeFromDescription();
        scim.AddEndpointFilter(async (context, next) =>
        {
            try
            {
                return await next(context);
            }
            catch (ScimException exception)
            {
                return Error(exception.Status, exception.ScimType, exception.Message);
            }
            catch (DomainRuleException exception)
            {
                return Error(StatusCodes.Status400BadRequest, "invalidValue", exception.Message);
            }
            catch (ConflictException exception)
            {
                return Error(StatusCodes.Status409Conflict, null, exception.Message);
            }
            catch (JsonException)
            {
                return Error(StatusCodes.Status400BadRequest, "invalidSyntax", "The request is not valid JSON.");
            }
            catch (BadHttpRequestException exception)
            {
                return Error(exception.StatusCode, null, "The request could not be read.");
            }
        });

        scim.MapGet("/Users", async (string? filter, string? startIndex, string? count, HttpContext http, DirectoryPeopleService people, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            var start = Math.Max(Number(startIndex, 1), 1);
            var (page, total) = await people.ListAsync(Organization(http), filter, start, Number(count, DefaultPageSize), ct);
            return List(page.Select(p => (JsonNode)ToUser(p, urls.Value)), total, start);
        });
        scim.MapGet("/Users/{id}", async (string id, HttpContext http, DirectoryPeopleService people, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
            Json(ToUser(await people.GetAsync(Organization(http), Id(id), ct), urls.Value)));
        scim.MapPost("/Users", async (HttpContext http, DirectoryPeopleService people, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            using var body = await ReadAsync(http, ct);
            var user = ToUser(await people.CreateAsync(Organization(http), ScimReader.ReadPerson(body.RootElement), ct), urls.Value);
            http.Response.Headers.Location = user["meta"]!["location"]!.GetValue<string>();
            return Json(user, StatusCodes.Status201Created);
        });
        scim.MapPut("/Users/{id}", async (string id, HttpContext http, DirectoryPeopleService people, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            using var body = await ReadAsync(http, ct);
            return Json(ToUser(await people.ReplaceAsync(Organization(http), Id(id), ScimReader.ReadPerson(body.RootElement), ct), urls.Value));
        });
        scim.MapPatch("/Users/{id}", async (string id, HttpContext http, DirectoryPeopleService people, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            using var body = await ReadAsync(http, ct);
            var current = await people.GetAsync(Organization(http), Id(id), ct);
            return Json(ToUser(await people.ReplaceAsync(Organization(http), current.Person.Id, ScimReader.ReadChanges(body.RootElement, current.Person.Values), ct), urls.Value));
        });
        scim.MapDelete("/Users/{id}", async (string id, HttpContext http, DirectoryPeopleService people, CancellationToken ct) =>
        {
            await people.RemoveAsync(Organization(http), Id(id), ct);
            return Results.NoContent();
        });

        // Groups come with Phase 165. Directories ask for them while testing the connection, so the list is empty rather than missing.
        scim.MapGet("/Groups", () => List([], 0, 1));
        scim.MapPost("/Groups", () => Error(StatusCodes.Status501NotImplemented, null, "Groups are not supported. Switch them off in the directory."));

        scim.MapGet("/ServiceProviderConfig", (IOptions<PublicUrlSettings> urls) => Json(new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig"),
            ["patch"] = Supported(true),
            ["bulk"] = new JsonObject { ["supported"] = false, ["maxOperations"] = 0, ["maxPayloadSize"] = 0 },
            ["filter"] = new JsonObject { ["supported"] = true, ["maxResults"] = DirectoryPeopleService.MaxPageSize },
            ["changePassword"] = Supported(false),
            ["sort"] = Supported(false),
            ["etag"] = Supported(false),
            ["authenticationSchemes"] = new JsonArray(new JsonObject
            {
                ["type"] = "oauthbearertoken", ["name"] = "Token", ["description"] = "The token from the organization's settings, as a bearer token.",
            }),
            ["meta"] = new JsonObject { ["resourceType"] = "ServiceProviderConfig", ["location"] = Address(urls.Value, "/ServiceProviderConfig") },
        }));
        scim.MapGet("/ResourceTypes", (IOptions<PublicUrlSettings> urls) => List([UserType(urls.Value)], 1, 1));
        scim.MapGet("/ResourceTypes/User", (IOptions<PublicUrlSettings> urls) => Json(UserType(urls.Value)));
        scim.MapGet("/Schemas", (IOptions<PublicUrlSettings> urls) => List([UserAttributes(urls.Value)], 1, 1));
        scim.MapGet("/Schemas/" + UserSchema, (IOptions<PublicUrlSettings> urls) => Json(UserAttributes(urls.Value)));
        scim.MapFallback(() => Error(StatusCodes.Status404NotFound, null, "There is nothing at this address."));
    }

    /// <summary>An error as RFC 7644 (3.12) describes it; the status is a text there.</summary>
    internal static IResult Error(int status, string? scimType, string detail)
    {
        var error = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:Error"),
            ["status"] = status.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["detail"] = detail,
        };
        if (scimType is not null)
        {
            error["scimType"] = scimType;
        }

        return Json(error, status);
    }

    private static OrganizationDirectoryResponse ToResponse(DirectoryConnectionView view, PublicUrlSettings urls) => new(
        view.Directory is not null, Address(urls, string.Empty), view.Directory?.TokenEnding,
        view.Directory is { } directory ? new DateTimeOffset(directory.CreatedAtTicks, TimeSpan.Zero) : null,
        view.Directory?.LastUsedAtTicks is { } used ? new DateTimeOffset(used, TimeSpan.Zero) : null,
        view.People, view.HasVerifiedDomain, view.CanCreateAccounts);

    /// <summary>Only what the directory sent itself: nothing about an account it did not know.</summary>
    private static JsonObject ToUser(DirectoryPersonView view, PublicUrlSettings urls)
    {
        var person = view.Person;
        var user = new JsonObject { ["schemas"] = new JsonArray(UserSchema), ["id"] = person.Id.ToString() };
        Add(user, "externalId", person.ExternalId);
        Add(user, "userName", person.UserName);
        Add(user, "displayName", person.DisplayName);
        var name = new JsonObject();
        Add(name, "formatted", person.FormattedName);
        Add(name, "givenName", person.GivenName);
        Add(name, "familyName", person.FamilyName);
        if (name.Count > 0)
        {
            user["name"] = name;
        }

        if (person.Email is { } email)
        {
            user["emails"] = new JsonArray(new JsonObject { ["value"] = email, ["type"] = "work", ["primary"] = true });
        }

        user["active"] = view.Active;
        user["meta"] = new JsonObject
        {
            ["resourceType"] = "User", ["created"] = Time(person.CreatedAtTicks), ["lastModified"] = Time(person.UpdatedAtTicks),
            ["location"] = Address(urls, "/Users/" + person.Id),
        };
        return user;
    }

    private static void Add(JsonObject target, string name, string? value)
    {
        if (value is not null)
        {
            target[name] = value;
        }
    }

    private static JsonObject UserType(PublicUrlSettings urls) => new()
    {
        ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:ResourceType"),
        ["id"] = "User", ["name"] = "User", ["endpoint"] = "/Users", ["schema"] = UserSchema,
        ["meta"] = new JsonObject { ["resourceType"] = "ResourceType", ["location"] = Address(urls, "/ResourceTypes/User") },
    };

    private static JsonObject UserAttributes(PublicUrlSettings urls) => new()
    {
        ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:Schema"),
        ["id"] = UserSchema, ["name"] = "User", ["description"] = "A member of the organization",
        ["attributes"] = new JsonArray(
            Attribute("userName", required: true, uniqueness: "server"),
            Attribute("externalId", caseExact: true),
            Attribute("displayName"),
            Attribute("name", "complex", parts: [Attribute("formatted"), Attribute("givenName"), Attribute("familyName")]),
            Attribute("emails", "complex", multiValued: true, parts: [Attribute("value"), Attribute("type"), Attribute("primary", "boolean")]),
            Attribute("active", "boolean")),
        ["meta"] = new JsonObject { ["resourceType"] = "Schema", ["location"] = Address(urls, "/Schemas/" + UserSchema) },
    };

    private static JsonObject Attribute(
        string name, string type = "string", bool multiValued = false, bool required = false, bool caseExact = false, string uniqueness = "none", JsonNode[]? parts = null)
    {
        var attribute = new JsonObject
        {
            ["name"] = name, ["type"] = type, ["multiValued"] = multiValued, ["required"] = required, ["caseExact"] = caseExact,
            ["mutability"] = "readWrite", ["returned"] = "default", ["uniqueness"] = uniqueness,
        };
        if (parts is not null)
        {
            attribute["subAttributes"] = new JsonArray(parts);
        }

        return attribute;
    }

    private static JsonObject Supported(bool supported) => new() { ["supported"] = supported };

    private static IResult List(IEnumerable<JsonNode> resources, int total, int startIndex)
    {
        var items = new JsonArray(resources.ToArray());
        return Json(new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:ListResponse"),
            ["totalResults"] = total, ["startIndex"] = startIndex, ["itemsPerPage"] = items.Count, ["Resources"] = items,
        });
    }

    private static IResult Json(JsonObject body, int status = StatusCodes.Status200OK) => Results.Content(body.ToJsonString(), ContentType, statusCode: status);

    private static Task<JsonDocument> ReadAsync(HttpContext http, CancellationToken cancellationToken) =>
        JsonDocument.ParseAsync(http.Request.Body, new JsonDocumentOptions { MaxDepth = 16 }, cancellationToken);

    private static Guid Organization(HttpContext http) => Guid.Parse(http.User.FindFirstValue(DirectoryAuthenticationHandler.OrganizationClaim)!);

    private static Guid Id(string id) => Guid.TryParse(id, out var value) ? value : throw new ScimException(StatusCodes.Status404NotFound, null, "There is no such person.");

    private static int Number(string? value, int otherwise) =>
        string.IsNullOrEmpty(value) ? otherwise
            : int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number
            : throw new ScimException(StatusCodes.Status400BadRequest, "invalidValue", "startIndex and count must be numbers.");

    private static string Address(PublicUrlSettings urls, string path) => urls.BaseUri.AbsoluteUri.TrimEnd('/') + BasePath + path;

    private static string Time(long ticks) => new DateTime(ticks, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>A directory's token in <c>Authorization: Bearer</c>. It opens <c>/api/scim/v2</c> only.</summary>
internal sealed class DirectoryAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Directory";
    public const string Policy = "directory";
    public const string OrganizationClaim = "ruentis:directory-organization";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var service = Context.RequestServices.GetRequiredService<DirectoryConnectionService>();
        // No user identifier: nothing that works for a person can take this for one.
        return await service.AuthenticateAsync(header["Bearer ".Length..].Trim(), Context.RequestAborted).ConfigureAwait(false) is { } organizationId
            ? AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(OrganizationClaim, organizationId.ToString())], SchemeName)), SchemeName))
            : AuthenticateResult.Fail("The token is not valid.");
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return ScimEndpoints.Error(StatusCodes.Status401Unauthorized, null, "The token is missing or no longer valid.").ExecuteAsync(Context);
    }
}
