using System.Globalization;
using System.Text.RegularExpressions;
using Audorix.Ruentis.Domain.Authorization;
using Audorix.Ruentis.Modules;

namespace Audorix.Ruentis.Api.Modules;

/// <summary>Optional modules (Phase 173, docs/modules.md), bound from <c>Modules</c>.</summary>
internal static class ModuleSettings
{
    /// <summary>The folder with one folder for each module. Empty: no modules. Only the operator can set it.</summary>
    public const string FolderKey = "Modules:Folder";

    public static string SettingsSection(string id) => $"Modules:Settings:{id}";
}

internal enum ModuleState
{
    /// <summary>Its database has not been checked yet.</summary>
    Starting,
    Running,

    /// <summary>Its tables have to be created or changed with the <c>migrate</c> command.</summary>
    NeedsDatabaseUpdate,

    /// <summary>The check or the change of its tables failed; tried again from time to time.</summary>
    DatabaseError,

    /// <summary>Switched off until the server is restarted.</summary>
    Failed,
}

/// <summary>Why a module is switched off. The details are in the server's log.</summary>
internal static class ModuleProblems
{
    public const string Manifest = "manifest";
    public const string Version = "version";
    public const string Duplicate = "duplicate";
    public const string Load = "load";
    public const string Definition = "definition";
    public const string Services = "services";
    public const string Routes = "routes";
}

/// <summary>One folder below <c>Modules:Folder</c>, also when nothing in it works.</summary>
internal sealed class InstalledModule(string id, string name, string version, string folder)
{
    private volatile ModuleState _state = ModuleState.Starting;

    public string Id { get; } = id;

    public string Name { get; } = name;

    public string Version { get; } = version;

    public string Folder { get; } = folder;

    public string WebFolder => Path.Combine(Folder, "web");

    /// <summary>Null when it could not be loaded.</summary>
    public RuentisModule? Module { get; private set; }

    /// <summary>Read once, so an error in the module's own members can only happen while loading.</summary>
    public IReadOnlyList<ModulePermission> Permissions { get; private set; } = [];

    public IReadOnlyList<ModulePage> Pages { get; private set; } = [];

    public IReadOnlyList<Type> Workers { get; private set; } = [];

    public IReadOnlyList<ModuleTask> Tasks { get; private set; } = [];

    public IReadOnlyList<ModuleAiUse> AiUses { get; private set; } = [];

    public ModuleWebsiteAssistant? WebsiteAssistant { get; private set; }

    public ModuleState State { get => _state; set => _state = value; }

    public string? Problem { get; private set; }

    public string Key(string permission) => $"{Domain.Authorization.Permissions.ModulePrefix}{Id}.{permission}";

    public void Loaded(RuentisModule module, IReadOnlyList<ModulePermission> permissions, IReadOnlyList<ModulePage> pages, IReadOnlyList<Type> workers, IReadOnlyList<ModuleTask> tasks,
        IReadOnlyList<ModuleAiUse> aiUses, ModuleWebsiteAssistant? websiteAssistant) =>
        (Module, Permissions, Pages, Workers, Tasks, AiUses, WebsiteAssistant) = (module, permissions, pages, workers, tasks, aiUses, websiteAssistant);

    public void Fail(string problem)
    {
        Problem = problem;
        State = ModuleState.Failed;
        Module = null;
        Permissions = [];
        Pages = [];
        Workers = [];
        Tasks = [];
        AiUses = [];
        WebsiteAssistant = null;
    }
}

/// <summary>The modules of this server, in the order of their folders.</summary>
internal sealed class ModuleCatalog(IReadOnlyList<InstalledModule> modules)
{
    public IReadOnlyList<InstalledModule> All { get; } = modules;

    public IEnumerable<InstalledModule> Working => All.Where(m => m.State != ModuleState.Failed);

    public InstalledModule? Find(string id) => Working.FirstOrDefault(m => m.Id == id);

    public InstalledModule Find(Type moduleType) => Working.FirstOrDefault(m => m.Module?.GetType() == moduleType)
        ?? throw new InvalidOperationException($"{moduleType.Name} is not an installed module.");

    public PermissionRegistry CreateRegistry() => new(Working.SelectMany(m => m.Permissions.Select(p => new PermissionDefinition(
        m.Key(p.Name), "modules",
        p.Scope == ModulePermissionScope.Installation ? PermissionScopes.Installation : PermissionScopes.Organization,
        PermissionCatalog.Implemented, $"{m.Name}: {p.Description.English}"))));
}

internal static partial class ModuleRules
{
    /// <summary>Fits into permission keys (100 characters) and audit actions (64).</summary>
    [GeneratedRegex("^[a-z][a-z0-9_]{1,23}$", RegexOptions.CultureInvariant)]
    public static partial Regex Id();

    [GeneratedRegex("^[a-z][a-z0-9_.]{0,39}$", RegexOptions.CultureInvariant)]
    public static partial Regex PermissionName();

    [GeneratedRegex("^[a-z][a-z0-9_.]{0,31}$", RegexOptions.CultureInvariant)]
    public static partial Regex AuditAction();

    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant)]
    public static partial Regex PageName();

    /// <summary>A file in the module's web folder: no steps up, no hidden files, only kinds a page needs.</summary>
    [GeneratedRegex(@"^(?:[A-Za-z0-9_-][A-Za-z0-9_.-]*/)*[A-Za-z0-9_-][A-Za-z0-9_.-]*\.(?:js|css|json|svg|png|jpg|webp|woff2)\z", RegexOptions.CultureInvariant)]
    public static partial Regex WebFile();

    public static string Text(ModuleText text) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? text.Spanish : text.English;

    /// <summary>The first mistake in what the module says about itself, or null.</summary>
    public static string? FindMistake(string id, RuentisModule module, IReadOnlyList<ModulePermission> permissions, IReadOnlyList<ModulePage> pages, IReadOnlyList<Type> workers,
        IReadOnlyList<ModuleTask> tasks, IReadOnlyList<ModuleAiUse> aiUses, ModuleWebsiteAssistant? websiteAssistant, string webFolder)
    {
        if (module.Id != id)
        {
            return $"Its id is '{module.Id}' in the code and '{id}' in module.json.";
        }

        if (permissions.FirstOrDefault(p => !PermissionName().IsMatch(p.Name) || !Enum.IsDefined(p.Scope) || !IsText(p.Description)) is { } permission)
        {
            return $"The permission '{permission.Name}' has an invalid name, scope or description.";
        }

        if (permissions.GroupBy(p => p.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            return $"The permission '{twice.Key}' is there twice.";
        }

        if (pages.GroupBy(p => p.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } pageTwice)
        {
            return $"The page '{pageTwice.Key}' is there twice.";
        }

        foreach (var page in pages)
        {
            if (!PageName().IsMatch(page.Name) || !IsText(page.Title))
            {
                return $"The page '{page.Name}' has an invalid name or title.";
            }

            if (!permissions.Any(p => p.Name == page.Permission && p.Scope == ModulePermissionScope.Installation))
            {
                return $"The page '{page.Name}' needs an installation permission of the module.";
            }

            foreach (var file in new[] { page.Script, page.Style })
            {
                if (file is not null && (!WebFile().IsMatch(file) || !File.Exists(Path.Combine(webFolder, file))))
                {
                    return $"The file '{file}' of the page '{page.Name}' is missing in the web folder, or its name is invalid.";
                }
            }
        }

        if (tasks.FirstOrDefault(t => !PermissionName().IsMatch(t.Name) || !typeof(IModuleTaskHandler).IsAssignableFrom(t.Handler) || t.Handler.IsAbstract) is { } task)
        {
            return $"The task '{task.Name}' has an invalid name, or its handler does not implement {nameof(IModuleTaskHandler)}.";
        }

        if (tasks.GroupBy(t => t.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } taskTwice)
        {
            return $"The task '{taskTwice.Key}' is there twice.";
        }

        if (aiUses.Any(u => !Enum.IsDefined(u.Function) || !IsText(u.Purpose)) || aiUses.GroupBy(u => u.Function).Any(g => g.Count() > 1))
        {
            return "What it uses AI for needs a text in both languages, once for each function.";
        }

        if (websiteAssistant is not null
            && (!IsText(websiteAssistant.Description) || !typeof(IModuleWebsiteAssistant).IsAssignableFrom(websiteAssistant.Handler) || websiteAssistant.Handler.IsAbstract))
        {
            return $"The website assistant needs a description in both languages and a handler that implements {nameof(IModuleWebsiteAssistant)}.";
        }

        return workers.FirstOrDefault(w => !typeof(IModuleWorker).IsAssignableFrom(w) || w.IsAbstract) is { } worker
            ? $"The worker '{worker.Name}' does not implement {nameof(IModuleWorker)}."
            : null;
    }

    private static bool IsText(ModuleText? text) =>
        text is { English.Length: > 0 and <= 200, Spanish.Length: > 0 and <= 200 };
}
