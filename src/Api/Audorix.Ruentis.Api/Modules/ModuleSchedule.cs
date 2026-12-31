using Audorix.Ruentis.Application.Recurring;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Recurring;
using Audorix.Ruentis.Modules;

namespace Audorix.Ruentis.Api.Modules;

/// <summary>Recurring tasks of a module (Phase 174). The kind of a task names its module, so no other module finds it.</summary>
internal sealed class ModuleSchedule<TModule>(ModuleCatalog catalog, IRecurringTaskStore store, TimeProvider time) : IModuleSchedule<TModule>
    where TModule : RuentisModule
{
    private const int MaxTasks = 100;
    private const int MaxData = 4000;

    private readonly InstalledModule _module = catalog.Find(typeof(TModule));

    public async Task<Guid> AddAsync(string task, Guid? organizationId, ModuleTimes times, string data, CancellationToken cancellationToken)
    {
        var definition = _module.Tasks.FirstOrDefault(t => t.Name == task) ?? throw new ArgumentException($"'{task}' is not a task of the module.", nameof(task));
        var rule = Rule(times, data);
        if ((await store.ListForModuleAsync(_module.Key(string.Empty), organizationId, cancellationToken).ConfigureAwait(false)).Count >= MaxTasks)
        {
            throw new InvalidOperationException($"The module has {MaxTasks} tasks here already.");
        }

        var added = RecurringTask.ForModule(Guid.CreateVersion7(time.GetUtcNow()), _module.Key(task), organizationId, data, definition.RunWhenMissed, rule, time.GetUtcNow());
        store.Add(added);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return added.Id;
    }

    public async Task<IReadOnlyList<ModuleTaskInfo>> ListAsync(Guid? organizationId, CancellationToken cancellationToken) =>
        (await store.ListForModuleAsync(_module.Key(string.Empty), organizationId, cancellationToken).ConfigureAwait(false)).Select(t => new ModuleTaskInfo(
            t.Id, t.Kind[_module.Key(string.Empty).Length..], t.Data,
            new ModuleTimes(t.Rule.Frequency switch { RecurrenceFrequency.Weekly => ModuleRepeat.Weekly, RecurrenceFrequency.Monthly => ModuleRepeat.Monthly, _ => ModuleRepeat.Daily },
                t.Rule.Time, t.Rule.TimeZone, t.Rule.Days, Math.Max(1, t.Rule.DayOfMonth)),
            t.IsPaused, t.PauseCode, t.NextRunAtUtc)).ToList();

    public Task<bool> ChangeAsync(Guid id, Guid? organizationId, ModuleTimes times, string data, CancellationToken cancellationToken)
    {
        var rule = Rule(times, data);
        return WithAsync(id, organizationId, task => task.Change(data, [], rule, time.GetUtcNow()), cancellationToken);
    }

    public Task<bool> SetPausedAsync(Guid id, Guid? organizationId, bool paused, CancellationToken cancellationToken) =>
        WithAsync(id, organizationId, task =>
        {
            if (paused)
            {
                task.Pause();
            }
            else if (task.IsPaused)
            {
                task.Resume(time.GetUtcNow());
            }
        }, cancellationToken);

    public Task<bool> DeleteAsync(Guid id, Guid? organizationId, CancellationToken cancellationToken) =>
        WithAsync(id, organizationId, store.Remove, cancellationToken);

    public async Task<IReadOnlyList<ModuleTaskResult>> ListRunsAsync(Guid id, Guid? organizationId, CancellationToken cancellationToken) =>
        await FindAsync(id, organizationId, cancellationToken).ConfigureAwait(false) is null
            ? []
            : (await store.ListRunsAsync(id, cancellationToken).ConfigureAwait(false)).Select(r => new ModuleTaskResult(
                new DateTimeOffset(r.DueTicks, TimeSpan.Zero), new DateTimeOffset(r.FinishedTicks, TimeSpan.Zero), r.Outcome.ToString().ToLowerInvariant())).ToList();

    private async Task<bool> WithAsync(Guid id, Guid? organizationId, Action<RecurringTask> change, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, organizationId, cancellationToken).ConfigureAwait(false) is not { } task)
        {
            return false;
        }

        change(task);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<RecurringTask?> FindAsync(Guid id, Guid? organizationId, CancellationToken cancellationToken) =>
        await store.FindAsync(id, cancellationToken).ConfigureAwait(false) is { } task && task.OrganizationId == organizationId
            && task.Kind.StartsWith(_module.Key(string.Empty), StringComparison.Ordinal) ? task : null;

    private static RecurrenceRule Rule(ModuleTimes times, string data)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxData)
        {
            throw new ArgumentException($"The data of a task has at most {MaxData} characters.", nameof(data));
        }

        try
        {
            return RecurrenceRule.Create(
                times.Repeat switch { ModuleRepeat.Weekly => RecurrenceFrequency.Weekly, ModuleRepeat.Monthly => RecurrenceFrequency.Monthly, _ => RecurrenceFrequency.Daily },
                times.Weekdays, times.DayOfMonth, times.Time, times.TimeZone);
        }
        catch (DomainRuleException ex)
        {
            throw new ArgumentException(ex.Message, nameof(times), ex);
        }
    }
}

/// <summary>Runs the tasks of modules that work. Those of a module that is switched off or removed wait.</summary>
internal sealed class ModuleTaskRunner(ModuleCatalog catalog, IServiceProvider services) : IRecurringTaskRunner
{
    public IReadOnlyCollection<string> Kinds { get; } =
        catalog.Working.Where(m => m.State == ModuleState.Running).SelectMany(m => m.Tasks.Select(t => m.Key(t.Name))).ToHashSet(StringComparer.Ordinal);

    public async Task<RecurringResult> RunAsync(RecurringTask task, DateTimeOffset due, CancellationToken cancellationToken)
    {
        var handler = catalog.Working.SelectMany(m => m.Tasks.Where(t => m.Key(t.Name) == task.Kind)).First().Handler;
        var instance = (IModuleTaskHandler)ActivatorUtilities.CreateInstance(services, handler);
        try
        {
            await instance.RunAsync(new ModuleTaskRun(task.Id, task.OrganizationId, task.Data, due), cancellationToken).ConfigureAwait(false);
            return new RecurringResult();
        }
        finally
        {
            switch (instance)
            {
                case IAsyncDisposable disposable: await disposable.DisposeAsync().ConfigureAwait(false); break;
                case IDisposable disposable: disposable.Dispose(); break;
            }
        }
    }
}
