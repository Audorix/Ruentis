using System.Globalization;
using Audorix.Ruentis.Api.Hosting;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.KeyProtection;

/// <summary>Files on the server's own disk, encrypted with the server key (Phase 161).</summary>
internal static class FileCommands
{
    public const string Name = "protect-files";
    public const string Guide = "docs/encrypted-files.md";
    private const int ProgressEvery = 1000;

    /// <summary><c>protect-files</c>: does at once what the server does in the background.</summary>
    public static async Task<int> RunAsync(WebApplication app, ILogger logger, string[] args)
    {
        if (args.Skip(1).Any(a => !a.StartsWith("--", StringComparison.Ordinal)))
        {
            logger.LogError("Usage: {Command}", Name);
            return RuentisHost.UsageErrorExitCode;
        }

        _ = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        _ = app.Services.GetRequiredService<IOptions<StorageOptions>>().Value;
        if (!await KeyCommands.ProtectAsync(app.Services, logger, CancellationToken.None).ConfigureAwait(false))
        {
            return RuentisHost.ConfigurationErrorExitCode;
        }

        var protector = app.Services.GetRequiredService<FileProtector>();
        if (!protector.HasServerKey)
        {
            logger.LogError("KeyProtection:KeyFile is not set, so there is no key to encrypt files with. Nothing was changed. See {Guide}.", KeyCommands.Guide);
            return RuentisHost.ConfigurationErrorExitCode;
        }

        return await ApplyAsync(protector, logger, CancellationToken.None).ConfigureAwait(false) ? 0 : RuentisHost.CommandFailedExitCode;
    }

    /// <summary>False when something is left to do.</summary>
    public static async Task<bool> ApplyAsync(FileProtector protector, ILogger logger, CancellationToken cancellationToken)
    {
        FileProtection result;
        try
        {
            result = await protector.ApplyAsync(new Progress(logger), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError("The folder with the stored files could not be read ({ExceptionType}).", ex.GetType().Name);
            return false;
        }

        foreach (var (id, count) in result.MissingServerKeys)
        {
            logger.LogError(
                "{Count} stored file(s) need the server key {ServerKeyId}, which is not configured, so nobody can open them. Set KeyProtection:PreviousKeyFile to that key file; see {Guide}.",
                count, id, Guide);
        }

        if (result.Failed > 0)
        {
            logger.LogError("{Count} stored file(s) could not be converted and are as before. The warnings above name them.", result.Failed);
        }

        if (!result.Complete)
        {
            return false;
        }

        if (result.ServerKeyId is null)
        {
            logger.LogWarning("No stored file is encrypted any more ({Converted} converted), because KeyProtection:KeyFile is not set.", result.Converted);
        }
        else
        {
            logger.LogInformation(
                "All {Count} stored file(s) are encrypted with the server key {ServerKeyId} ({Converted} converted now).",
                (result.Converted + result.Unchanged).ToString(CultureInfo.InvariantCulture), result.ServerKeyId, result.Converted);
        }

        return true;
    }

    private sealed class Progress(ILogger logger) : IProgress<long>
    {
        public void Report(long value)
        {
            if (value % ProgressEvery == 0)
            {
                logger.LogInformation("{Converted} stored file(s) converted so far.", value);
            }
        }
    }
}

/// <summary>What this server found out about its files since the start, for the administration (Phase 162).</summary>
internal sealed class FileProtectionState
{
    private volatile Tuple<bool>? _local;
    private volatile Tuple<string, StorageEncryption>? _service;

    /// <summary>Null: still at work. False: some files are not as they should be; the log names them.</summary>
    public bool? LocalComplete
    {
        get => _local?.Item1;
        set => _local = value is { } complete ? Tuple.Create(complete) : null;
    }

    /// <summary>What the storage service answered. Null: not asked yet.</summary>
    public (string Provider, StorageEncryption Encryption)? Service
    {
        get => _service is { } s ? (s.Item1, s.Item2) : null;
        set => _service = value is { } v ? Tuple.Create(v.Provider, v.Encryption) : null;
    }
}

/// <summary>
/// Encrypts files from before in the background, and again once a day for files that a restore or another server
/// brought. For S3 and Azure it asks once whether the service encrypts.
/// </summary>
internal sealed class FileProtectionWorker(
    DataKeyState state, FileProtectionState found, FileProtector protector, IAttachmentStorageProviderRegistry storages, ILogger<FileProtectionWorker> logger) : QuietBackgroundService
{
    private static readonly TimeSpan Again = TimeSpan.FromDays(1);
    private static readonly TimeSpan AfterProblems = TimeSpan.FromHours(1);

    protected override Task RunAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(ConvertAsync(stoppingToken), AskServiceAsync(stoppingToken));

    private async Task ConvertAsync(CancellationToken stoppingToken)
    {
        if (!protector.HasServerKey)
        {
            return;
        }

        while (true)
        {
            // First the keys in the database: they show whether this is the right server key.
            while (!state.Checked)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }

            var complete = await FileCommands.ApplyAsync(protector, logger, stoppingToken).ConfigureAwait(false);
            found.LocalComplete = complete;
            await Task.Delay(complete ? Again : AfterProblems, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task AskServiceAsync(CancellationToken stoppingToken)
    {
        var storage = storages.Resolve(null);
        if (storage.Name == StorageOptions.LocalProvider)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
        try
        {
            var encryption = await storage.CheckEncryptionAsync(stoppingToken).ConfigureAwait(false);
            found.Service = (storage.Name, encryption);
            if (encryption == StorageEncryption.On)
            {
                logger.LogInformation("The storage service {Provider} confirms that it encrypts files.", storage.Name);
            }
            else
            {
                logger.LogWarning("The storage service {Provider} does not say whether it encrypts files. Check its settings; see {Guide}.", storage.Name, FileCommands.Guide);
            }
        }
        catch (StorageUnavailableException ex)
        {
            logger.LogWarning("The storage service could not be asked whether it encrypts files: {Message}", ex.Message);
        }
    }
}
