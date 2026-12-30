using System.Data.Common;
using System.Text;
using Audorix.Ruentis.Api.Hosting;
using Audorix.Ruentis.Api.Setup;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.KeyProtection;

/// <summary>The server key at startup, and the operator commands about it (Phase 159).</summary>
internal static class KeyCommands
{
    public const string Create = "create-server-key";
    public const string Guide = "docs/server-key.md";

    /// <summary>
    /// <c>create-server-key [file]</c>. Without a file only the key goes to the standard output, so that it can be sent
    /// into a file from a container.
    /// </summary>
    public static async Task<int> CreateAsync(string[] args)
    {
        if (args.Length > 2 || args.Skip(1).Any(a => a.StartsWith('-')))
        {
            await Console.Error.WriteLineAsync($"Usage: {Create} [file]").ConfigureAwait(false);
            return RuentisHost.UsageErrorExitCode;
        }

        var text = ServerKey.CreateText();
        if (args.Length == 1)
        {
            await Console.Out.WriteLineAsync(text).ConfigureAwait(false);
            return 0;
        }

        try
        {
            var path = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // CreateNew: replacing a key that is in use would lose everything it protects.
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using var writer = new StreamWriter(path, new UTF8Encoding(false), options);
            await writer.WriteLineAsync(text).ConfigureAwait(false);
            await Console.Out.WriteLineAsync($"New server key {ServerKey.Parse(text)!.Id} in {path}. Keep a copy in a safe place, apart from the backups of the database.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await Console.Error.WriteLineAsync($"The key file was not written: {ex.Message}").ConfigureAwait(false);
            return RuentisHost.CommandFailedExitCode;
        }
    }

    /// <summary>
    /// False when keys in the database need a server key that is not configured. A database that cannot be reached is
    /// left to the readiness check, and <see cref="DataKeyWorker"/> tries again.
    /// </summary>
    public static async Task<bool> ProtectAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken)
    {
        _ = services.GetRequiredService<IOptions<KeyProtectionOptions>>().Value; // Reports a wrong file as a configuration error.
        var state = services.GetRequiredService<DataKeyState>();
        await using var scope = services.CreateAsyncScope();
        try
        {
            var result = await scope.ServiceProvider.GetRequiredService<DataKeyGuard>().ApplyAsync(cancellationToken).ConfigureAwait(false);
            state.Checked = true;
            if (result.Changed > 0 && result.ServerKeyId is not null)
            {
                logger.LogInformation(
                    "{Count} stored key(s) are now protected with the server key {ServerKeyId}. Backups made before still open without it; see {Guide}.",
                    result.Changed, result.ServerKeyId, Guide);
            }
            else if (result.Changed > 0)
            {
                logger.LogWarning("The protection with a server key was taken off {Count} stored key(s), because KeyProtection:KeyFile is not set.", result.Changed);
            }

            return true;
        }
        catch (ServerKeyMissingException ex)
        {
            logger.LogCritical(
                "The server key is missing: {Count} stored key(s) were protected with the server key {ServerKeyIds}, and KeyProtection:KeyFile names no file or another key. Nothing was changed. Put that key file back; see {Guide}.",
                ex.Count, string.Join(", ", ex.ServerKeyIds), Guide);
            return false;
        }
        catch (Exception ex) when (ex is DbException || ex.InnerException is DbException)
        {
            logger.LogWarning("The stored keys could not be checked yet ({ExceptionType}).", (ex.InnerException ?? ex).GetType().Name);
            return true;
        }
    }

    public static async Task<int> DeleteUnreadableAsync(WebApplication app, ILogger logger, string[] args)
    {
        var values = args.Skip(1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        if (values.Count > 1 || (values.Count == 1 && !values[0].Equals("yes", StringComparison.OrdinalIgnoreCase)))
        {
            logger.LogError("Usage: delete-unreadable-keys [yes]");
            return RuentisHost.UsageErrorExitCode;
        }

        _ = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        await using var scope = app.Services.CreateAsyncScope();
        var guard = scope.ServiceProvider.GetRequiredService<DataKeyGuard>();
        try
        {
            var count = await guard.CountUnreadableAsync(CancellationToken.None).ConfigureAwait(false);
            if (count == 0)
            {
                logger.LogInformation("Every stored key can be read. Nothing was deleted.");
                return 0;
            }

            if (values.Count == 0)
            {
                logger.LogWarning(
                    "{Count} stored key(s) cannot be read without their server key. Deleting them signs everyone out, and saved secrets have to be entered again. Files that were encrypted with that server key cannot be opened any more either; see {Guide}. If the server key is lost for good, run: delete-unreadable-keys yes",
                    count, Guide);
                return RuentisHost.CommandFailedExitCode;
            }

            var deleted = await guard.DeleteUnreadableAsync(CancellationToken.None).ConfigureAwait(false);
            logger.LogInformation("Deleted {Count} stored key(s). Everyone signs in again, and saved secrets have to be entered again.", deleted.Keys);
            if (deleted.PushReset)
            {
                logger.LogInformation("Notifications in browsers have to be turned on again.");
            }

            return 0;
        }
        catch (Exception ex) when (ex is DbException || ex.InnerException is DbException)
        {
            logger.LogError("delete-unreadable-keys failed ({ExceptionType}).", (ex.InnerException ?? ex).GetType().Name);
            return RuentisHost.CommandFailedExitCode;
        }
    }

    /// <summary>No server key, or one that a backup or a copy of the data folder takes along.</summary>
    public static void WarnAboutLocation(WebApplication app, ILogger logger)
    {
        var location = ServerKeyLocation.Find(app.Services, app.Configuration, app.Environment.ContentRootPath);
        if (location.File is not { } file)
        {
            if (!app.Environment.IsDevelopment())
            {
                logger.LogWarning(
                    "KeyProtection:KeyFile is not set: whoever gets a copy of the database can read the saved secrets in it, and files on this server's disk are not encrypted. See {Guide}.", Guide);
            }

            return;
        }

        if (location.InDataFolder)
        {
            logger.LogWarning("The server key {KeyFile} is in the data folder, so one backup or copy contains both the key and what it protects. Move it elsewhere; see {Guide}.", file, Guide);
        }
    }
}

/// <param name="Id">The server key in use. Null: none.</param>
/// <param name="InDataFolder">A backup or a copy of the data folder takes the key along.</param>
internal sealed record ServerKeyLocation(string? Id, string? File, bool InDataFolder)
{
    public static ServerKeyLocation Find(IServiceProvider services, IConfiguration configuration, string contentRoot)
    {
        if (services.GetRequiredService<IOptions<KeyProtectionOptions>>().Value.KeyFile is not { } file)
        {
            return new ServerKeyLocation(null, null, false);
        }

        var settings = RuentisSettingsFile.ResolvePath(configuration, contentRoot);
        var folders = new[] { Path.GetDirectoryName(settings), services.GetRequiredService<IOptions<StorageOptions>>().Value.Local.Path };
        return new ServerKeyLocation(
            services.GetRequiredService<FileProtector>().ServerKeyId, file, folders.Any(f => !string.IsNullOrWhiteSpace(f) && IsInside(file, f)));
    }

    private static bool IsInside(string file, string folder)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(folder), file);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}

internal sealed class DataKeyState
{
    /// <summary>The stored keys were in order once since the start.</summary>
    public volatile bool Checked;
}

/// <summary>Checks the stored keys later, when the database could not be reached at the start.</summary>
internal sealed class DataKeyWorker(DataKeyState state, IServiceProvider services, ILogger<DataKeyWorker> logger) : QuietBackgroundService
{
    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        while (!state.Checked)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
            await KeyCommands.ProtectAsync(services, logger, stoppingToken).ConfigureAwait(false);
        }
    }
}
