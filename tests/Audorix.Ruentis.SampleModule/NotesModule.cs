using System.Data.Common;
using System.Security.Claims;
using Audorix.Ruentis.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Audorix.Ruentis.SampleModule;

/// <summary>
/// The example of docs/modules.md: short notes for each organization, with one table, two permissions, a page in the
/// administration, a worker that deletes old notes, a recurring task that each organization can set up, an assistant (NotesAssistant.cs)
/// and one for the website chat (NotesWebsiteAssistant.cs).
/// </summary>
public sealed class NotesModule : RuentisModule
{
    public override string Id => "notes";

    public override IReadOnlyList<ModulePermission> Permissions { get; } =
    [
        new("overview", ModulePermissionScope.Installation, new("See how many notes there are.", "Ver cuántas notas hay.")),
        new("write", ModulePermissionScope.Organization, new("Read and write notes.", "Leer y escribir notas.")),
    ];

    public override IReadOnlyList<ModulePage> Pages { get; } =
        [new("overview", new("Notes", "Notas"), Permission: "overview", Script: "notes.js", Style: "notes.css")];

    public override IReadOnlyList<Type> Workers { get; } = [typeof(OldNotesWorker)];

    public override IReadOnlyList<ModuleTask> Tasks { get; } = [new("empty", typeof(EmptyNotes))];

    public override IReadOnlyList<ModuleAiUse> AiUses { get; } =
    [
        new(ModuleAiFunction.Assistants, new("Answers questions about notes. The question and matching notes are sent.", "Responde preguntas sobre las notas. Se envían la pregunta y las notas que coinciden.")),
        new(ModuleAiFunction.Embeddings, new("Finds notes by their meaning. All notes are sent.", "Busca notas por su significado. Se envían todas las notas.")),
    ];

    public override ModuleWebsiteAssistant WebsiteAssistant { get; } = new(
        new("Answers from your notes, without AI. Write only notes that every visitor may read.", "Responde con tus notas, sin IA. Escribe solo notas que pueda leer cualquier visitante."),
        typeof(NotesWebsiteAssistant));

    public override void AddServices(IServiceCollection services, IConfiguration settings)
    {
        services.Configure<NotesSettings>(settings);
        services.AddScoped<NoteStore>();
        services.AddScoped<NotesAssistant>();
    }

    public override void MapRoutes(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/count", async (NoteStore notes, CancellationToken ct) => TypedResults.Ok(new { count = await notes.CountAsync(ct) }))
            .RequireAuthorization(PermissionKey("overview"));

        routes.MapGet("/organizations/{organizationId:guid}", async (Guid organizationId, ClaimsPrincipal user, IModuleHost<NotesModule> host, NoteStore notes, CancellationToken ct) =>
            await host.HasOrganizationPermissionAsync(user.GetRuentisUserId(), organizationId, "write", ct)
                ? Results.Ok(await notes.ListAsync(organizationId, ct))
                : Results.NotFound());

        routes.MapPost("/organizations/{organizationId:guid}", async (Guid organizationId, NewNote note, ClaimsPrincipal user, IModuleHost<NotesModule> host, NoteStore notes, CancellationToken ct) =>
        {
            var userId = user.GetRuentisUserId();
            if (!await host.HasOrganizationPermissionAsync(userId, organizationId, "write", ct))
            {
                return Results.NotFound();
            }

            if (note.Text?.Trim() is not { Length: > 0 and <= 500 } text)
            {
                return Results.BadRequest();
            }

            var id = Guid.CreateVersion7();
            await notes.AddAsync(id, organizationId, text, ct);
            await host.RecordAuditAsync("note.created", userId, "note", id.ToString(), new Dictionary<string, object?> { ["organizationId"] = organizationId }, cancellationToken: ct);
            return Results.Created((string?)null, new { id });
        });

        // Nothing is caught here: "ai_off" and the like are answered as by the server's own addresses.
        routes.MapPost("/organizations/{organizationId:guid}/questions", async (Guid organizationId, NewNote question, ClaimsPrincipal user, IModuleHost<NotesModule> host, NotesAssistant assistant, CancellationToken ct) =>
            !await host.HasOrganizationPermissionAsync(user.GetRuentisUserId(), organizationId, "write", ct) ? Results.NotFound()
                : question.Text?.Trim() is not { Length: > 0 and <= 500 } text ? Results.BadRequest()
                : Results.Ok(await assistant.AnswerAsync(organizationId, text, ct)));

        // For example every Monday at 9:00: starts the week with an empty list.
        routes.MapPost("/organizations/{organizationId:guid}/emptying", async (Guid organizationId, Emptying when, ClaimsPrincipal user, IModuleHost<NotesModule> host, IModuleSchedule<NotesModule> schedule, CancellationToken ct) =>
        {
            if (!await host.HasOrganizationPermissionAsync(user.GetRuentisUserId(), organizationId, "write", ct))
            {
                return Results.NotFound();
            }

            try
            {
                var id = await schedule.AddAsync("empty", organizationId, new ModuleTimes(ModuleRepeat.Weekly, when.Time, when.TimeZone, [when.Weekday]), string.Empty, ct);
                return Results.Created((string?)null, new { id });
            }
            catch (ArgumentException)
            {
                return Results.BadRequest();
            }
        });
    }

    public override async Task<bool> NeedsDatabaseUpdateAsync(IServiceProvider services, IModuleDatabase database, CancellationToken cancellationToken) =>
        !await services.GetRequiredService<NoteStore>().TableExistsAsync(cancellationToken);

    public override Task UpdateDatabaseAsync(IServiceProvider services, IModuleDatabase database, CancellationToken cancellationToken) =>
        services.GetRequiredService<NoteStore>().CreateTableAsync(cancellationToken);
}

/// <summary>From <c>Modules:Settings:notes</c>, for example <c>Modules__Settings__notes__KeepDays=30</c>.</summary>
public sealed class NotesSettings
{
    public int KeepDays { get; set; } = 365;
}

public sealed record NewNote(string? Text);

public sealed record Emptying(DayOfWeek Weekday, TimeOnly Time, string TimeZone);

/// <summary>Deletes the notes of the organization that set it up. Running twice does no harm.</summary>
public sealed class EmptyNotes(NoteStore notes) : IModuleTaskHandler
{
    public Task RunAsync(ModuleTaskRun run, CancellationToken cancellationToken) => notes.DeleteAllAsync(run.OrganizationId!.Value, run.DueAtUtc, cancellationToken);
}

/// <summary>The same statements work with SQLite and PostgreSQL. Larger modules use an Entity Framework context of their own.</summary>
public sealed class NoteStore(IModuleDatabase database, TimeProvider time)
{
    public async Task<bool> TableExistsAsync(CancellationToken ct) => await CountAsync(database.Kind == ModuleDatabaseKind.Sqlite
        ? "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'module_notes_notes'"
        : "SELECT count(*) FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'module_notes_notes'", ct) > 0;

    public Task CreateTableAsync(CancellationToken ct) => RunAsync(
        "CREATE TABLE IF NOT EXISTS module_notes_notes (id varchar(36) PRIMARY KEY, organization_id varchar(36) NOT NULL, body varchar(500) NOT NULL, created_at bigint NOT NULL)", ct);

    public Task<long> CountAsync(CancellationToken ct) => CountAsync("SELECT count(*) FROM module_notes_notes", ct);

    public Task AddAsync(Guid id, Guid organizationId, string text, CancellationToken ct) => RunAsync(
        "INSERT INTO module_notes_notes (id, organization_id, body, created_at) VALUES (@id, @organization, @body, @now)", ct,
        ("@id", id.ToString()), ("@organization", organizationId.ToString()), ("@body", text), ("@now", time.GetUtcNow().ToUnixTimeSeconds()));

    public Task DeleteOlderThanAsync(DateTimeOffset cutoff, CancellationToken ct) =>
        RunAsync("DELETE FROM module_notes_notes WHERE created_at < @cutoff", ct, ("@cutoff", cutoff.ToUnixTimeSeconds()));

    public Task DeleteAllAsync(Guid organizationId, DateTimeOffset until, CancellationToken ct) => RunAsync(
        "DELETE FROM module_notes_notes WHERE organization_id = @organization AND created_at <= @until", ct,
        ("@organization", organizationId.ToString()), ("@until", until.ToUnixTimeSeconds()));

    public async Task<IReadOnlyList<string>> ListAsync(Guid organizationId, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var command = Command(connection, "SELECT body FROM module_notes_notes WHERE organization_id = @organization ORDER BY created_at, id", ("@organization", organizationId.ToString()));
        await using var reader = await command.ExecuteReaderAsync(ct);
        var notes = new List<string>();
        while (await reader.ReadAsync(ct))
        {
            notes.Add(reader.GetString(0));
        }

        return notes;
    }

    private async Task<long> CountAsync(string sql, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var command = Command(connection, sql);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task RunAsync(string sql, CancellationToken ct, params (string Name, object Value)[] values)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var command = Command(connection, sql, values);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static DbCommand Command(DbConnection connection, string sql, params (string Name, object Value)[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
        {
            var parameter = command.CreateParameter();
            (parameter.ParameterName, parameter.Value) = (name, value);
            command.Parameters.Add(parameter);
        }

        return command;
    }
}

/// <summary>Deletes notes older than <see cref="NotesSettings.KeepDays"/>, at the start and then once an hour.</summary>
public sealed class OldNotesWorker(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<NotesSettings> settings, TimeProvider time) : IModuleWorker
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<NoteStore>()
                    .DeleteOlderThanAsync(time.GetUtcNow().AddDays(-settings.Value.KeepDays), cancellationToken);
            }

            await Task.Delay(TimeSpan.FromHours(1), time, cancellationToken);
        }
    }
}
