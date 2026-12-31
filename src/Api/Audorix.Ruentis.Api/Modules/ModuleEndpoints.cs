using Audorix.Ruentis.Contracts.V1.Modules;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Modules;
using Microsoft.AspNetCore.Authorization;

namespace Audorix.Ruentis.Api.Modules;

internal static class ModuleEndpoints
{
    public static RouteGroupBuilder MapModuleEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/modules", async (HttpContext http, ModuleCatalog catalog, IAuthorizationService authorization) =>
        {
            var pages = new List<ModulePageResponse>();
            foreach (var module in catalog.All.Where(m => m.State == ModuleState.Running))
            {
                foreach (var page in module.Pages)
                {
                    if ((await authorization.AuthorizeAsync(http.User, http, module.Key(page.Permission)).ConfigureAwait(false)).Succeeded)
                    {
                        pages.Add(new ModulePageResponse(module.Id, page.Name, ModuleRules.Text(page.Title), FileUrl(module, page.Script)!, FileUrl(module, page.Style)));
                    }
                }
            }

            return TypedResults.Ok(new ModulesResponse(pages, catalog.Working.SelectMany(m => m.Permissions
                .Where(p => p.Scope == ModulePermissionScope.Organization)
                .Select(p => new ModulePermissionResponse(m.Key(p.Name), $"{m.Name}: {ModuleRules.Text(p.Description)}"))).ToList()));
        }).RequireAuthorization().WithTags("Modules")
            .WithSummary("Administration pages of installed modules that you may open, and the permissions they add to organization roles.");

        group.MapGet("/admin/modules", (ModuleCatalog catalog) => TypedResults.Ok(catalog.All
                .Select(m => new InstalledModuleResponse(m.Id, m.Name, m.Version, StateName(m.State), m.Problem)).ToList()))
            .RequireAuthorization(Permissions.InstallationRead).WithTags("Modules")
            .WithSummary("Installed modules and whether they work.");

        group.MapGet("/module-files/{id}/{**path}", async Task<IResult> (string id, string? path, HttpContext http, ModuleCatalog catalog, IAuthorizationService authorization) =>
        {
            if (catalog.Find(id) is not { State: ModuleState.Running } module || !ModuleRules.WebFile().IsMatch(path ?? string.Empty))
            {
                return TypedResults.NotFound();
            }

            foreach (var permission in module.Pages.Select(p => p.Permission).Distinct(StringComparer.Ordinal))
            {
                if (!(await authorization.AuthorizeAsync(http.User, http, module.Key(permission)).ConfigureAwait(false)).Succeeded)
                {
                    continue;
                }

                var file = new FileInfo(Path.Combine(module.WebFolder, path!));
                if (!file.Exists)
                {
                    return TypedResults.NotFound();
                }

                // Asked again each time: the files change with the module, their names need not.
                http.Response.Headers.CacheControl = "private, no-cache";
                return TypedResults.PhysicalFile(file.FullName, ContentType(file.Extension), lastModified: file.LastWriteTimeUtc);
            }

            return TypedResults.NotFound();
        }).RequireAuthorization().ExcludeFromDescription();
        return group;
    }

    private static string? FileUrl(InstalledModule module, string? file) =>
        file is null ? null : $"/api/v1/module-files/{module.Id}/{file}?v={Uri.EscapeDataString(module.Version)}";

    private static string StateName(ModuleState state) => state switch
    {
        ModuleState.Running => "running",
        ModuleState.NeedsDatabaseUpdate => "needs_database_update",
        ModuleState.DatabaseError => "database_error",
        ModuleState.Failed => "failed",
        _ => "starting",
    };

    private static string ContentType(string extension) => extension switch
    {
        ".js" => "text/javascript",
        ".css" => "text/css",
        ".json" => "application/json",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" => "image/jpeg",
        ".webp" => "image/webp",
        ".woff2" => "font/woff2",
        _ => "application/octet-stream",
    };
}
