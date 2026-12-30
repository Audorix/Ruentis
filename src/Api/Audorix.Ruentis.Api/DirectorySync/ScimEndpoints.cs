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
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private const long MaxBodyBytes = 256 * 1024;
    private const long MaxGroupBytes = 2 * 1024 * 1024;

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

        directory.MapGet("/groups", async (Guid organizationId, HttpContext http, DirectoryAccessService service, CancellationToken ct) =>
        {
            var view = await service.ListAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.Ok(new DirectoryGroupsResponse(
                view.Groups.Select(ToResponse).ToList(),
                view.AccessGroups.Select(g => new DirectoryChoiceResponse(g.Id, g.Name)).ToList(),
                view.Workspaces.Select(w => new DirectoryChoiceResponse(w.Id, w.Name)).ToList()));
        }).WithSummary("The directory's groups and what each gives (owners).");
        directory.MapPost("/groups/{groupId:guid}/preview", async (
            Guid organizationId, Guid groupId, DirectoryGroupRule request, HttpContext http, DirectoryAccessService service, CancellationToken ct) =>
        {
            var preview = await service.PreviewAsync(http.User.RequireUserId(), organizationId, groupId, ToRule(request), ct);
            return TypedResults.Ok(new DirectoryGroupPreviewResponse(preview.Version, preview.People, preview.Given, preview.Taken,
                preview.Changes.Select(c => new DirectoryAccessChangeResponse(c.User.DisplayName, DirectoryAccessService.NameOf(c.Kind), c.Name, c.Give)).ToList()));
        }).WithSummary("What would change for whom if a group gave this. Changes nothing (owners).");
        directory.MapPut("/groups/{groupId:guid}", async (
            Guid organizationId, Guid groupId, SaveDirectoryGroupRequest request, HttpContext http, DirectoryAccessService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.SaveAsync(http.User.RequireUserId(), organizationId, groupId, ToRule(request.Gives), request.Version, ct))))
            .WithSummary("Saves what a group gives and applies it at once (owners). Needs the version of a preview; 409 directory_preview_outdated when that no longer holds.");
        return v1;
    }

    private static DirectoryRule ToRule(DirectoryGroupRule? rule) => rule is null
        ? throw new RequestValidationException("gives", "required")
        : new DirectoryRule(rule.Administrator, rule.AccessGroupId, (rule.Workspaces ?? []).Select(w => new DirectoryRuleWorkspace(w.WorkspaceId, w.Administrator)).ToList());

    private static DirectoryGroupResponse ToResponse(DirectoryGroupView view) => new(view.Group.Id, view.Group.DisplayName, view.People, new DirectoryGroupRule(
        view.Rule.Administrator, view.Rule.AccessGroupId, view.Rule.Workspaces.Select(w => new DirectoryGroupRuleWorkspace(w.WorkspaceId, w.Administrator)).ToList()));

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

        // A group can be sent with everyone in it, so it may be larger.
        var groups = scim.MapGroup("/Groups").WithMetadata(new RequestSizeLimitAttribute(MaxGroupBytes));
        groups.MapGet("", async (string? filter, string? startIndex, string? count, string? excludedAttributes, HttpContext http, DirectoryGroupsService service,
            IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            var start = Math.Max(Number(startIndex, 1), 1);
            var (page, total) = await service.ListAsync(Organization(http), filter, start, Number(count, DefaultPageSize), WithMembers(excludedAttributes), ct);
            return List(page.Select(g => (JsonNode)ToGroup(g, urls.Value)), total, start);
        });
        groups.MapGet("/{id}", async (string id, string? excludedAttributes, HttpContext http, DirectoryGroupsService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
            Json(ToGroup(await service.GetAsync(Organization(http), Id(id), WithMembers(excludedAttributes), ct), urls.Value)));
        groups.MapPost("", async (HttpContext http, DirectoryGroupsService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            using var body = await ReadAsync(http, ct);
            var group = ToGroup(await service.CreateAsync(Organization(http), ScimGroupReader.ReadGroup(body.RootElement), ct), urls.Value);
            http.Response.Headers.Location = group["meta"]!["location"]!.GetValue<string>();
            return Json(group, StatusCodes.Status201Created);
        });
        groups.MapPut("/{id}", async (string id, HttpContext http, DirectoryGroupsService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            using var body = await ReadAsync(http, ct);
            await service.ChangeAsync(Organization(http), Id(id), ScimGroupReader.ReadGroup(body.RootElement), ct);
            return Json(ToGroup(await service.GetAsync(Organization(http), Id(id), true, ct), urls.Value));
        });
        groups.MapPatch("/{id}", async (string id, HttpContext http, DirectoryGroupsService service, CancellationToken ct) =>
        {
            using var body = await ReadAsync(http, ct);
            await service.ChangeAsync(Organization(http), Id(id), ScimGroupReader.ReadChanges(body.RootElement), ct);
            return Results.NoContent();
        });
        groups.MapDelete("/{id}", async (string id, HttpContext http, DirectoryGroupsService service, CancellationToken ct) =>
        {
            await service.RemoveAsync(Organization(http), Id(id), ct);
            return Results.NoContent();
        });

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
        scim.MapGet("/ResourceTypes", (IOptions<PublicUrlSettings> urls) => List([UserType(urls.Value), GroupType(urls.Value)], 2, 1));
        scim.MapGet("/ResourceTypes/User", (IOptions<PublicUrlSettings> urls) => Json(UserType(urls.Value)));
        scim.MapGet("/ResourceTypes/Group", (IOptions<PublicUrlSettings> urls) => Json(GroupType(urls.Value)));
        scim.MapGet("/Schemas", (IOptions<PublicUrlSettings> urls) => List([UserAttributes(urls.Value), GroupAttributes(urls.Value)], 2, 1));
        scim.MapGet("/Schemas/" + UserSchema, (IOptions<PublicUrlSettings> urls) => Json(UserAttributes(urls.Value)));
        scim.MapGet("/Schemas/" + GroupSchema, (IOptions<PublicUrlSettings> urls) => Json(GroupAttributes(urls.Value)));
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

    private static bool WithMembers(string? excludedAttributes) =>
        excludedAttributes?.Split(',', StringSplitOptions.TrimEntries).Any(a => a.Equals("members", StringComparison.OrdinalIgnoreCase)
            || a.Equals(GroupSchema + ":members", StringComparison.OrdinalIgnoreCase)) != true;

    private static JsonObject ToGroup(ScimGroupView view, PublicUrlSettings urls)
    {
        var group = new JsonObject { ["schemas"] = new JsonArray(GroupSchema), ["id"] = view.Group.Id.ToString() };
        Add(group, "externalId", view.Group.ExternalId);
        group["displayName"] = view.Group.DisplayName;
        if (view.Members is { } members)
        {
            group["members"] = new JsonArray(members.Select(id => (JsonNode)new JsonObject { ["value"] = id.ToString() }).ToArray());
        }

        group["meta"] = new JsonObject
        {
            ["resourceType"] = "Group", ["created"] = Time(view.Group.CreatedAtTicks), ["lastModified"] = Time(view.Group.UpdatedAtTicks),
            ["location"] = Address(urls, "/Groups/" + view.Group.Id),
        };
        return group;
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

    private static JsonObject GroupType(PublicUrlSettings urls) => new()
    {
        ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:ResourceType"),
        ["id"] = "Group", ["name"] = "Group", ["endpoint"] = "/Groups", ["schema"] = GroupSchema,
        ["meta"] = new JsonObject { ["resourceType"] = "ResourceType", ["location"] = Address(urls, "/ResourceTypes/Group") },
    };

    private static JsonObject GroupAttributes(PublicUrlSettings urls) => new()
    {
        ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:Schema"),
        ["id"] = GroupSchema, ["name"] = "Group", ["description"] = "A group of members. An owner chooses what it gives.",
        ["attributes"] = new JsonArray(
            Attribute("displayName", required: true, uniqueness: "server"),
            Attribute("externalId", caseExact: true),
            Attribute("members", "complex", multiValued: true, parts: [Attribute("value", caseExact: true)])),
        ["meta"] = new JsonObject { ["resourceType"] = "Schema", ["location"] = Address(urls, "/Schemas/" + GroupSchema) },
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

    private static Guid Id(string id) => Guid.TryParse(id, out var value) ? value : throw new ScimException(StatusCodes.Status404NotFound, null, "There is nobody and nothing with this id.");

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
