using System.Data.Common;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Modules;

internal sealed class ModuleHost<TModule>(ModuleCatalog catalog, IModuleDatabase database, OrganizationService organizations, AuditService audit) : IModuleHost<TModule>
    where TModule : RuentisModule
{
    private readonly InstalledModule _module = catalog.Find(typeof(TModule));

    public IModuleDatabase Database => database;

    public Task<bool> HasOrganizationPermissionAsync(Guid userId, Guid organizationId, string permission, CancellationToken cancellationToken) =>
        _module.Permissions.Any(p => p.Name == permission && p.Scope == ModulePermissionScope.Organization)
            ? organizations.HasModulePermissionAsync(userId, organizationId, _module.Key(permission), cancellationToken)
            : throw new ArgumentException($"'{permission}' is not an organization permission of the module.", nameof(permission));

    public Task RecordAuditAsync(string action, Guid? actorUserId, string? targetType, string? targetId,
        IReadOnlyDictionary<string, object?>? details, bool succeeded, CancellationToken cancellationToken) =>
        ModuleRules.AuditAction().IsMatch(action)
            ? audit.RecordAsync(_module.Key(action), actorUserId, targetType, targetId, details, succeeded, cancellationToken)
            : throw new ArgumentException("An action is a dotted lower-case name of up to 32 characters.", nameof(action));
}

internal sealed class ModuleDatabase(RuentisDbContext db, IOptions<DatabaseOptions> options) : IModuleDatabase
{
    public ModuleDatabaseKind Kind => options.Value.ProviderKind == DatabaseProviderKind.Sqlite ? ModuleDatabaseKind.Sqlite : ModuleDatabaseKind.PostgreSql;

    // From the context, so a relative SQLite path means the same file as for the server.
    public string ConnectionString => db.Database.GetConnectionString() ?? throw new InvalidOperationException("The database is not configured.");

    public async Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = DbProviderFactories.GetFactory(db.Database.GetDbConnection())!.CreateConnection()!;
        try
        {
            connection.ConnectionString = ConnectionString;
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
