using System.Security.Claims;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Audorix.Ruentis.Modules;

/// <summary>The version of these interfaces. A module names the one it was built for in its <c>module.json</c>.</summary>
public static class ModuleApi
{
    /// <summary>Additions keep the number. It grows only when existing modules would stop working.</summary>
    public const int Version = 1;
}

/// <summary>
/// An optional part of a Ruentis server, installed by its operator as a folder (docs/modules.md). The server creates one
/// instance with the parameterless constructor. An error in any member switches this module off; the server keeps running.
/// </summary>
public abstract class RuentisModule
{
    /// <summary>
    /// The same id as in <c>module.json</c>: 2 to 24 lower-case letters, digits or underscores, starting with a letter.
    /// It is part of addresses, permission keys and the audit log, so it never changes.
    /// </summary>
    public abstract string Id { get; }

    /// <summary>What people may be allowed to do. Administrators see these beside the server's own permissions.</summary>
    public virtual IReadOnlyList<ModulePermission> Permissions => [];

    /// <summary>Pages in the administration, under "Modules".</summary>
    public virtual IReadOnlyList<ModulePage> Pages => [];

    /// <summary>Work in the background: classes that implement <see cref="IModuleWorker"/>.</summary>
    public virtual IReadOnlyList<Type> Workers => [];

    /// <summary>What <see cref="IModuleSchedule{TModule}"/> can repeat at chosen times, once for all servers together.</summary>
    public virtual IReadOnlyList<ModuleTask> Tasks => [];

    /// <summary>What the module uses AI for. Owners read it before they switch it on; <see cref="IModuleAi{TModule}"/> refuses anything else.</summary>
    public virtual IReadOnlyList<ModuleAiUse> AiUses => [];

    /// <summary>An assistant for the website chat, or null.</summary>
    public virtual ModuleWebsiteAssistant? WebsiteAssistant => null;

    /// <summary>
    /// Adds the module's own services. Services of the server cannot be replaced, and hosted services are refused: an error
    /// in one of them would stop the server. Use <see cref="Workers"/>.
    /// </summary>
    /// <param name="settings">The section <c>Modules:Settings:{id}</c> of the server's configuration.</param>
    public virtual void AddServices(IServiceCollection services, IConfiguration settings)
    {
    }

    /// <summary>
    /// Adds addresses below <c>/api/v1/modules/{id}</c>. All of them need a signed-in person, also with
    /// <c>AllowAnonymous</c>, and changes need the antiforgery token. Name the permission with
    /// <c>RequireAuthorization(PermissionKey("name"))</c>.
    /// </summary>
    public virtual void MapRoutes(IEndpointRouteBuilder routes)
    {
    }

    /// <summary>
    /// Whether <see cref="UpdateDatabaseAsync"/> has something to do. Asked when the server starts; until it is done, the
    /// module does not answer and its workers wait.
    /// </summary>
    public virtual Task<bool> NeedsDatabaseUpdateAsync(IServiceProvider services, IModuleDatabase database, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    /// <summary>
    /// Creates or changes the module's own tables, named <c>module_{id}_…</c>. Runs with the <c>migrate</c> command after the
    /// server's own tables are up to date, and has to work when repeated.
    /// </summary>
    public virtual Task UpdateDatabaseAsync(IServiceProvider services, IModuleDatabase database, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>The full key of one of this module's permissions, for example <c>module.notes.read</c>.</summary>
    public string PermissionKey(string name) => $"module.{Id}.{name}";
}

/// <summary>A text in the languages of the server.</summary>
public sealed record ModuleText(string English, string Spanish);

public enum ModulePermissionScope
{
    /// <summary>
    /// For the whole server. Installation administrators have it from the start; others get it from a role, and a role
    /// can also take it away.
    /// </summary>
    Installation,

    /// <summary>
    /// For one organization. Who manages the organization has it until a role of that organization decides about it. Ask with
    /// <see cref="IModuleHost{TModule}.HasOrganizationPermissionAsync"/>.
    /// </summary>
    Organization,
}

/// <param name="Name">Up to 40 lower-case letters, digits, dots or underscores, for example <c>read</c>. The full key is <c>module.{id}.{name}</c>.</param>
#pragma warning disable CA1711 // "Permission" is the domain term, as for OrganizationPermission.
public sealed record ModulePermission(string Name, ModulePermissionScope Scope, ModuleText Description);
#pragma warning restore CA1711

/// <summary>
/// A page in the administration. Its files lie in the module's <c>web</c> folder. The script is a JavaScript module that
/// exports <c>mount(element, context)</c> and may return a function that cleans up.
/// </summary>
/// <param name="Name">Part of the address: lower-case letters, digits or hyphens.</param>
/// <param name="Permission">Name of an installation permission of this module. Others do not see the page and cannot load its files.</param>
/// <param name="Script">For example <c>notes.js</c>.</param>
/// <param name="Style">An optional style sheet, for example <c>notes.css</c>.</param>
public sealed record ModulePage(string Name, ModuleText Title, string Permission, string Script, string? Style = null);

/// <summary>
/// Work in the background. The server creates the object with its services, in a scope of its own, and starts it again after
/// a pause when it ends with an error. With several servers it runs on each of them.
/// </summary>
public interface IModuleWorker
{
    /// <summary>Works until the token is cancelled. Returning earlier means: finished.</summary>
    Task RunAsync(CancellationToken cancellationToken);
}

/// <param name="Name">Up to 40 lower-case letters, digits, dots or underscores. It is stored with each task, so it never changes.</param>
/// <param name="Handler">A class that implements <see cref="IModuleTaskHandler"/>.</param>
/// <param name="RunWhenMissed">
/// Whether it still runs, once, when its time passed while the server was off. Otherwise it is skipped after an hour.
/// </param>
public sealed record ModuleTask(string Name, Type Handler, bool RunWhenMissed = false);

/// <summary>Does the work of a <see cref="ModuleTask"/>. The server creates the object for each run, in a scope of its own.</summary>
public interface IModuleTaskHandler
{
    /// <summary>
    /// Has 5 minutes. An error counts as a failed run; after three in a row the task is paused. When a server stops in the
    /// middle, the same run comes again: <see cref="ModuleTaskRun.TaskId"/> and <see cref="ModuleTaskRun.DueAtUtc"/> tell.
    /// </summary>
    Task RunAsync(ModuleTaskRun run, CancellationToken cancellationToken);
}

/// <param name="OrganizationId">Null for a task of the whole server.</param>
/// <param name="Data">What the module stored with the task.</param>
/// <param name="DueAtUtc">The time for which it runs.</param>
public sealed record ModuleTaskRun(Guid TaskId, Guid? OrganizationId, string Data, DateTimeOffset DueAtUtc);

public enum ModuleRepeat
{
    Daily,
    Weekly,
    Monthly,
}

/// <summary>At a time of day in a time zone, so 9:00 stays 9:00 when the clocks change.</summary>
/// <param name="TimeZone">For example <c>Europe/Madrid</c>.</param>
/// <param name="Weekdays">For <see cref="ModuleRepeat.Weekly"/>.</param>
/// <param name="DayOfMonth">For <see cref="ModuleRepeat.Monthly"/>: 1 to 31. Shorter months use their last day.</param>
public sealed record ModuleTimes(ModuleRepeat Repeat, TimeOnly Time, string TimeZone, IReadOnlyList<DayOfWeek>? Weekdays = null, int DayOfMonth = 1);

/// <param name="PauseCode">Why the server paused it, or null.</param>
public sealed record ModuleTaskInfo(Guid Id, string Name, string Data, ModuleTimes Times, bool IsPaused, string? PauseCode, DateTimeOffset NextRunAtUtc);

/// <param name="Outcome"><c>done</c>, <c>failed</c> or <c>skipped</c>.</param>
public sealed record ModuleTaskResult(DateTimeOffset DueAtUtc, DateTimeOffset FinishedAtUtc, string Outcome);

/// <summary>
/// The module's recurring tasks. Every call names the organization the task belongs to (null: the whole server); tasks of
/// others are not found. The module checks first whether the person may do this. Deleting an organization deletes its tasks.
/// </summary>
/// <exception cref="ArgumentException">The task's name, times or data are not valid.</exception>
public interface IModuleSchedule<TModule>
    where TModule : RuentisModule
{
    /// <summary>At most 100 tasks for each organization.</summary>
    /// <param name="data">Up to 4,000 characters, given to the handler. No passwords or keys.</param>
    Task<Guid> AddAsync(string task, Guid? organizationId, ModuleTimes times, string data, CancellationToken cancellationToken);

    Task<IReadOnlyList<ModuleTaskInfo>> ListAsync(Guid? organizationId, CancellationToken cancellationToken);

    /// <summary>False when there is no such task.</summary>
    Task<bool> ChangeAsync(Guid id, Guid? organizationId, ModuleTimes times, string data, CancellationToken cancellationToken);

    /// <summary>False when there is no such task.</summary>
    Task<bool> SetPausedAsync(Guid id, Guid? organizationId, bool paused, CancellationToken cancellationToken);

    /// <summary>False when there is no such task.</summary>
    Task<bool> DeleteAsync(Guid id, Guid? organizationId, CancellationToken cancellationToken);

    /// <summary>The last 20 runs, newest first. Empty when there is no such task.</summary>
    Task<IReadOnlyList<ModuleTaskResult>> ListRunsAsync(Guid id, Guid? organizationId, CancellationToken cancellationToken);
}

/// <summary>What the server offers a module. Take it as a constructor or route parameter: <c>IModuleHost&lt;MyModule&gt;</c>.</summary>
public interface IModuleHost<TModule>
    where TModule : RuentisModule
{
    IModuleDatabase Database { get; }

    /// <summary>
    /// Whether an active member may do this in an organization. False for people outside the organization and for guests.
    /// </summary>
    /// <param name="permission">The short name of an organization permission of this module.</param>
    Task<bool> HasOrganizationPermissionAsync(Guid userId, Guid organizationId, string permission, CancellationToken cancellationToken);

    /// <summary>
    /// Adds an entry to the audit log, named <c>module.{id}.{action}</c>. Never put message texts, passwords or keys in
    /// <paramref name="details"/>.
    /// </summary>
    /// <param name="action">Up to 32 lower-case letters, digits, dots or underscores.</param>
    /// <param name="actorUserId">Who did it; null for the module itself.</param>
    Task RecordAuditAsync(string action, Guid? actorUserId, string? targetType = null, string? targetId = null,
        IReadOnlyDictionary<string, object?>? details = null, bool succeeded = true, CancellationToken cancellationToken = default);
}

public enum ModuleDatabaseKind
{
    Sqlite,
    PostgreSql,
}

/// <summary>
/// The server's database. A module only touches its own tables, named <c>module_{id}_…</c>; the server's tables can change with
/// any version.
/// </summary>
public interface IModuleDatabase
{
    ModuleDatabaseKind Kind { get; }

    /// <summary>For an Entity Framework context of the module, with its own migration history table. Contains the password: never log it.</summary>
    string ConnectionString { get; }

    /// <summary>A new, open connection. The caller disposes it.</summary>
    Task<System.Data.Common.DbConnection> OpenConnectionAsync(CancellationToken cancellationToken);
}

public static class ModuleUser
{
    /// <summary>The id of the signed-in person. Every address of a module has one.</summary>
    public static Guid GetRuentisUserId(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Nobody is signed in."));
    }
}
