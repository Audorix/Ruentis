namespace Audorix.Ruentis.Domain.Authorization;

/// <summary>
/// The permissions of this server: the built-in catalog and those of installed modules (Phase 173). Without modules it is
/// the catalog.
/// </summary>
public sealed class PermissionRegistry
{
    public PermissionRegistry(IEnumerable<PermissionDefinition> modulePermissions)
    {
        Modules = modulePermissions.ToList();
        All = [.. PermissionCatalog.All, .. Modules];
        Installation = [.. Permissions.All, .. Modules.Where(p => p.Scope == PermissionScopes.Installation).Select(p => p.Key)];
    }

    public IReadOnlyList<PermissionDefinition> Modules { get; }

    public IReadOnlyList<PermissionDefinition> All { get; }

    /// <summary>Keys that can be granted for the whole server.</summary>
    public IReadOnlyList<string> Installation { get; }

    public PermissionDefinition? Find(string key) => All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.Ordinal));
}
