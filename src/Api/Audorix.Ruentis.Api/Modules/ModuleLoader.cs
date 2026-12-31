using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Audorix.Ruentis.Modules;

namespace Audorix.Ruentis.Api.Modules;

/// <summary>
/// Modules are loaded before the server's log exists, so what goes wrong is kept until <see cref="WriteTo"/>.
/// </summary>
internal sealed class ModuleLog
{
    private readonly List<Action<ILogger>> _waiting = [];
    private ILogger? _logger;

    public void FolderUnreadable(string folder, Exception exception) => Write(logger => logger.LogError(
        "{Setting}: the folder {Folder} cannot be read ({ExceptionType}). The server runs without modules.", ModuleSettings.FolderKey, folder, exception.GetType().Name));

    /// <summary>Switches the module off.</summary>
    public void Failed(InstalledModule module, string problem, string reason, Exception? exception)
    {
        module.Fail(problem);
        Write(logger => logger.LogError(exception, "The module {Module} in {Folder} is switched off. {Reason}", module.Id, module.Folder, reason));
    }

    public void WriteTo(ILogger logger)
    {
        _logger = logger;
        _waiting.ForEach(write => write(logger));
        _waiting.Clear();
    }

    private void Write(Action<ILogger> write)
    {
        if (_logger is { } logger)
        {
            write(logger);
        }
        else
        {
            _waiting.Add(write);
        }
    }
}

/// <summary>Reads the module folders and loads their code. A mistake in one folder never reaches the others or the server.</summary>
internal static class ModuleLoader
{
    public const string ManifestFile = "module.json";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <param name="Api">The <see cref="ModuleApi.Version"/> it was built for.</param>
    /// <param name="Assembly">The DLL in the same folder that contains the <see cref="RuentisModule"/>.</param>
    private sealed record Manifest(string? Id, string? Name, string? Version, int Api, string? Assembly);

    public static ModuleCatalog Load(string? folder, string contentRoot, ModuleLog log)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return new ModuleCatalog([]);
        }

        var root = Path.GetFullPath(folder.Trim(), contentRoot);
        string[] folders;
        try
        {
            folders = Directory.GetDirectories(root).Order(StringComparer.Ordinal).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.FolderUnreadable(root, ex);
            return new ModuleCatalog([]);
        }

        var modules = new List<InstalledModule>();
        foreach (var path in folders.Where(f => !Path.GetFileName(f).StartsWith('.')))
        {
            modules.Add(LoadOne(path, modules, log));
        }

        return new ModuleCatalog(modules);
    }

    private static InstalledModule LoadOne(string folder, IReadOnlyList<InstalledModule> before, ModuleLog log)
    {
        var name = Path.GetFileName(folder);
        Manifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(Path.Combine(folder, ManifestFile)), Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Failed(new InstalledModule(name, name, string.Empty, folder), ModuleProblems.Manifest, $"Its {ManifestFile} is missing or cannot be read.", ex, log);
        }

        if (manifest is null || manifest.Id is null || !ModuleRules.Id().IsMatch(manifest.Id) || manifest.Name is not { Length: > 0 and <= 80 }
            || manifest.Version is not { Length: > 0 and <= 40 }
            || manifest.Assembly is not { Length: > 4 } file || Path.GetFileName(file) != file || !file.EndsWith(".dll", StringComparison.Ordinal))
        {
            return Failed(new InstalledModule(name, name, string.Empty, folder), ModuleProblems.Manifest,
                $"Its {ManifestFile} needs a valid id, name, version, api and assembly.", null, log);
        }

        var module = new InstalledModule(manifest.Id, manifest.Name, manifest.Version, folder);
        if (before.Any(m => m.Id == module.Id))
        {
            return Failed(module, ModuleProblems.Duplicate, "Another folder has a module with the same id.", null, log);
        }

        if (manifest.Api != ModuleApi.Version)
        {
            return Failed(module, ModuleProblems.Version, $"It was built for version {manifest.Api} of the module interfaces, and this server has version {ModuleApi.Version}.", null, log);
        }

        try
        {
            var types = new ModuleLoadContext(Path.Combine(folder, file)).LoadModule().GetExportedTypes()
                .Where(t => typeof(RuentisModule).IsAssignableFrom(t) && !t.IsAbstract).ToList();
            if (types.Count != 1)
            {
                return Failed(module, ModuleProblems.Load, $"{file} has to contain exactly one public {nameof(RuentisModule)}; it has {types.Count}.", null, log);
            }

            var instance = (RuentisModule)Activator.CreateInstance(types[0])!;
            var (permissions, pages, workers, tasks, aiUses) =
                (instance.Permissions.ToList(), instance.Pages.ToList(), instance.Workers.ToList(), instance.Tasks.ToList(), instance.AiUses.ToList());
            var websiteAssistant = instance.WebsiteAssistant;
            if (ModuleRules.FindMistake(module.Id, instance, permissions, pages, workers, tasks, aiUses, websiteAssistant, module.WebFolder) is { } mistake)
            {
                return Failed(module, ModuleProblems.Definition, mistake, null, log);
            }

            module.Loaded(instance, permissions, pages, workers, tasks, aiUses, websiteAssistant);
            return module;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever the module's code throws: it stays off, and the server starts.
            return Failed(module, ModuleProblems.Load, "Its code could not be loaded.", ex, log);
        }
    }

    private static InstalledModule Failed(InstalledModule module, string problem, string message, Exception? exception, ModuleLog log)
    {
        log.Failed(module, problem, message, exception);
        return module;
    }

    /// <summary>
    /// The module's own libraries come from its folder. What the server has already comes from the server, so both mean the
    /// same types.
    /// </summary>
    private sealed class ModuleLoadContext(string assemblyPath) : AssemblyLoadContext("Ruentis module " + Path.GetFileNameWithoutExtension(assemblyPath))
    {
        private readonly AssemblyDependencyResolver _resolver = new(assemblyPath);

        public Assembly LoadModule() => LoadFromAssemblyPath(assemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            try
            {
                return Default.LoadFromAssemblyName(assemblyName);
            }
            catch (FileNotFoundException)
            {
                return _resolver.ResolveAssemblyToPath(assemblyName) is { } path ? LoadFromAssemblyPath(path) : null;
            }
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
            _resolver.ResolveUnmanagedDllToPath(unmanagedDllName) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
}
