using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Microsoft.Extensions.Logging;

namespace Audorix.Ruentis.Infrastructure.Storage;

/// <param name="ServerKeyId">What the files are encrypted with now. Null: nothing.</param>
/// <param name="Converted">Files rewritten now.</param>
/// <param name="Unchanged">Files that were already right.</param>
/// <param name="MissingServerKeys">Server keys that files need and that are not configured, with the number of files.</param>
/// <param name="Failed">Files that could not be converted. They are as before.</param>
public sealed record FileProtection(string? ServerKeyId, long Converted, long Unchanged, IReadOnlyDictionary<string, long> MissingServerKeys, long Failed)
{
    public bool Complete => Failed == 0 && MissingServerKeys.Count == 0;
}

/// <summary>
/// Brings the files on the server's own disk in line with the configured server key (Phase 161), one at a time. Files
/// stay usable meanwhile: reading looks at each file to see how it is stored.
/// </summary>
public sealed class FileProtector
{
    /// <summary>No upload takes this long to be written.</summary>
    private static readonly TimeSpan LeftoverAge = TimeSpan.FromDays(1);

    private readonly IAttachmentStorageProviderRegistry _storages;
    private readonly ServerKeys _keys;
    private readonly TimeProvider _time;
    private readonly ILogger<FileProtector> _logger;

    internal FileProtector(IAttachmentStorageProviderRegistry storages, ServerKeys keys, TimeProvider time, ILogger<FileProtector> logger) =>
        (_storages, _keys, _time, _logger) = (storages, keys, time, logger);

    /// <summary>False without any server key: files are stored as they always were.</summary>
    public bool HasServerKey => _keys.Current is not null || _keys.Previous is not null;

    /// <summary>The server key in use. Null: none.</summary>
    public string? ServerKeyId => _keys.Current?.Id;

    /// <exception cref="IOException">The folder cannot be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be listed.</exception>
    public async Task<FileProtection> ApplyAsync(IProgress<long> converted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(converted);
        var storage = (LocalAttachmentStorage)_storages.Resolve(StorageOptions.LocalProvider);
        long changed = 0, unchanged = 0, failed = 0;
        var missing = new SortedDictionary<string, long>(StringComparer.Ordinal);
        storage.DeleteLeftovers((_time.GetUtcNow() - LeftoverAge).UtcDateTime);
        foreach (var key in storage.ListKeys())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await storage.ConvertAsync(key, cancellationToken).ConfigureAwait(false) == FileConversion.Converted)
                {
                    converted.Report(++changed);
                }
                else
                {
                    unchanged++;
                }
            }
            catch (StorageUnavailableException ex) when (ex.InnerException is ServerKeyMissingException needed)
            {
                var id = needed.ServerKeyIds[0];
                missing[id] = missing.GetValueOrDefault(id) + 1;
            }
            catch (Exception ex) when (ex is StorageUnavailableException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                failed++;
                _logger.LogWarning("The file {StorageKey} could not be converted and stays as it is ({ExceptionType}).", key, (ex.InnerException ?? ex).GetType().Name);
            }
        }

        return new FileProtection(_keys.Current?.Id, changed, unchanged, missing, failed);
    }
}
