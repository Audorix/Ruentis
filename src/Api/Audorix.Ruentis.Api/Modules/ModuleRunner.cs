using Audorix.Ruentis.Modules;

namespace Audorix.Ruentis.Api.Modules;

/// <summary>Checks and updates the tables of the modules. An error only concerns the module it happens in.</summary>
internal static class ModuleDatabases
{
    /// <summary>The server waits for this check when it starts.</summary>
    private static readonly TimeSpan CheckTimeLimit = TimeSpan.FromSeconds(30);

    /// <summary>With the <c>migrate</c> command, <c>Database:MigrateOnStartup</c> or the first start after the setup wizard.</summary>
    public static async Task UpdateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        foreach (var module in services.GetRequiredService<ModuleCatalog>().Working)
        {
            await RunAsync(services, module, async (scope, database) =>
            {
                if (await module.Module!.NeedsDatabaseUpdateAsync(scope, database, cancellationToken).ConfigureAwait(false))
                {
                    await module.Module.UpdateDatabaseAsync(scope, database, cancellationToken).ConfigureAwait(false);
                    Logger(services).LogInformation("The tables of the module {Module} are up to date.", module.Id);
                }

                return ModuleState.Running;
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    public static async Task CheckAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        foreach (var module in services.GetRequiredService<ModuleCatalog>().Working.Where(m => m.State != ModuleState.Running))
        {
            await RunAsync(services, module, async (scope, database) =>
                await module.Module!.NeedsDatabaseUpdateAsync(scope, database, cancellationToken).WaitAsync(CheckTimeLimit, cancellationToken).ConfigureAwait(false)
                    ? ModuleState.NeedsDatabaseUpdate : ModuleState.Running, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task RunAsync(IServiceProvider services, InstalledModule module, Func<IServiceProvider, IModuleDatabase, Task<ModuleState>> work, CancellationToken cancellationToken)
    {
        var before = module.State;
        try
        {
            var scope = services.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                module.State = await work(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<IModuleDatabase>()).ConfigureAwait(false);
            }

            if (module.State == ModuleState.NeedsDatabaseUpdate && before != module.State)
            {
                Logger(services).LogError("The module {Module} waits: its tables are not up to date. Run the 'migrate' command.", module.Id);
            }
            else if (module.State == ModuleState.Running && before is ModuleState.NeedsDatabaseUpdate or ModuleState.DatabaseError)
            {
                Logger(services).LogInformation("The module {Module} works now.", module.Id);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            module.State = ModuleState.DatabaseError;
            if (before != module.State)
            {
                Logger(services).LogError(ex, "The module {Module} waits: its tables could not be checked or changed.", module.Id);
            }
        }
    }

    private static ILogger Logger(IServiceProvider services) => services.GetRequiredService<ILoggerFactory>().CreateLogger("Audorix.Ruentis.Modules");
}

/// <summary>
/// Runs the workers of the modules and starts one again after an error, first after 5 seconds and later up to 5 minutes. Also
/// looks again at modules that wait for their tables, so nobody has to restart the server after <c>migrate</c>.
/// </summary>
internal sealed class ModuleRunner(IServiceProvider services, ModuleCatalog catalog, TimeProvider time, ILogger<ModuleRunner> logger) : Hosting.QuietBackgroundService
{
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var running = new List<Task>();
        var started = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            foreach (var module in catalog.Working.Where(m => m.State == ModuleState.Running && started.Add(m.Id)))
            {
                running.AddRange(module.Workers.Select(worker => KeepRunningAsync(module, worker, stoppingToken)));
            }

            if (catalog.Working.All(m => started.Contains(m.Id)))
            {
                await Task.WhenAll(running).ConfigureAwait(false);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(30), time, stoppingToken).ConfigureAwait(false);
            await ModuleDatabases.CheckAsync(services, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task KeepRunningAsync(InstalledModule module, Type worker, CancellationToken stoppingToken)
    {
        await Task.Yield(); // A worker that never waits must not hold up the others.
        var pause = TimeSpan.FromSeconds(5);
        while (true)
        {
            var startedAt = time.GetTimestamp();
            try
            {
                var scope = services.CreateAsyncScope();
                await using (scope.ConfigureAwait(false))
                {
                    var instance = (IModuleWorker)ActivatorUtilities.CreateInstance(scope.ServiceProvider, worker);
                    try
                    {
                        await instance.RunAsync(stoppingToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        // Not from the scope, so nobody else disposes it.
                        switch (instance)
                        {
                            case IAsyncDisposable disposable: await disposable.DisposeAsync().ConfigureAwait(false); break;
                            case IDisposable disposable: disposable.Dispose(); break;
                        }
                    }
                }

                return;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                if (time.GetElapsedTime(startedAt) > Longest)
                {
                    pause = TimeSpan.FromSeconds(5); // It worked for a while.
                }

                logger.LogError(ex, "The worker {Worker} of the module {Module} ended with an error. It starts again in {Seconds} seconds.", worker.Name, module.Id, pause.TotalSeconds);
            }

            await Task.Delay(pause, time, stoppingToken).ConfigureAwait(false);
            pause = pause * 2 < Longest ? pause * 2 : Longest;
        }
    }
}
