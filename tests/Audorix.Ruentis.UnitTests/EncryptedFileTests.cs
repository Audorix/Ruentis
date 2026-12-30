using System.Security.Cryptography;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Audorix.Ruentis.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 161: files on the server's own disk are encrypted with the server key.</summary>
public sealed class EncryptedFileTests : IDisposable
{
    private const string Key = "2026/12/0123456789abcdef0123456789abcdef";
    private const int Part = EncryptedFile.PartBytes;
    private readonly string _folder = Directory.CreateTempSubdirectory("ruentis-files-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Root => Path.Combine(_folder, "files");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Part - 1)]
    [InlineData(Part)]
    [InlineData(Part + 1)]
    [InlineData(3 * Part)]
    [InlineData((3 * Part) + 777)]
    public async Task Every_size_comes_back_whole_and_in_any_part(int size)
    {
        var storage = Storage(KeyFile());
        var content = RandomNumberGenerator.GetBytes(size);
        await storage.PutAsync(Key, new SlowStream(content), size, "image/png", Ct);
        var stored = await File.ReadAllBytesAsync(PathOf(Key), Ct);
        Assert.Equal(EncryptedFile.HeaderBytes + size + (Math.Max(1, (size + Part - 1) / Part) * EncryptedFile.TagBytes), stored.Length);
        Assert.True(size < 32 || stored.AsSpan().IndexOf(content.AsSpan(0, 32)) < 0);

        Assert.Equal(content, await ReadAsync(storage));
        await using (var stream = (await storage.OpenReadAsync(Key, Ct))!)
        {
            Assert.Equal(size, stream.Length);
            using var copy = new MemoryStream();
            stream.CopyTo(copy); // Some libraries read without await.
            Assert.Equal(content, copy.ToArray());
        }

        foreach (var (offset, length) in new[] { (0, 1), (size / 2, size / 3), (Part - 1, 2), (size - 1, 1), ((2 * Part) + 5, Part) })
        {
            if (offset < 0 || length < 1 || offset + length > size)
            {
                continue;
            }

            await using var range = (await storage.OpenRangeAsync(Key, offset, length, Ct))!;
            using var copy = new MemoryStream();
            await range.CopyToAsync(copy, Ct);
            Assert.Equal(content[offset..(offset + length)], copy.ToArray());
        }
    }

    [Fact]
    public async Task A_changed_shortened_or_exchanged_file_is_not_given_out()
    {
        var storage = Storage(KeyFile());
        var content = RandomNumberGenerator.GetBytes((2 * Part) + 100);
        await storage.PutAsync(Key, new MemoryStream(content), content.Length, "image/png", Ct);
        var good = await File.ReadAllBytesAsync(PathOf(Key), Ct);
        var stored = Part + EncryptedFile.TagBytes;
        var first = EncryptedFile.HeaderBytes;

        byte[] With(Action<byte[]> change)
        {
            var copy = good.ToArray();
            change(copy);
            return copy;
        }

        var damaged = new Dictionary<string, byte[]>
        {
            ["content"] = With(b => b[first + 10] ^= 1),
            ["last byte"] = With(b => b[^1] ^= 1),
            ["random value"] = With(b => b[first - 1] ^= 1),
            ["version"] = With(b => b[8] = 9),
            ["cut after a part"] = good[..(first + (2 * stored))],
            ["cut in a part"] = good[..^50],
            ["cut in a tag"] = good[..(first + (2 * stored) + 9)],
            ["only the start"] = good[..20],
            ["only the header"] = good[..first],
            ["parts exchanged"] = [.. good[..first], .. good[(first + stored)..(first + (2 * stored))], .. good[first..(first + stored)], .. good[(first + (2 * stored))..]],
        };
        foreach (var (what, bytes) in damaged)
        {
            await File.WriteAllBytesAsync(PathOf(Key), bytes, Ct);
            var error = await Record.ExceptionAsync(() => ReadAsync(storage));
            Assert.True(error is StorageUnavailableException { InnerException: InvalidDataException }, $"{what}: {error}");
        }

        // One person's file in the place of another one's.
        var other = Key[..^1] + "0";
        await File.WriteAllBytesAsync(PathOf(other), good, Ct);
        await Assert.ThrowsAsync<StorageUnavailableException>(() => ReadAsync(storage, other));
    }

    [Fact]
    public async Task Files_from_before_stay_readable_and_move_to_the_current_server_key()
    {
        var (first, second) = (KeyFile(), KeyFile());
        string[] keys = [Key, "photos/2026/12/0123456789abcdef0123456789abcdef", "exports/2027/01/ffffffffffffffffffffffffffffffff"];
        var content = RandomNumberGenerator.GetBytes(Part + 5);
        foreach (var key in keys)
        {
            await Storage(null).PutAsync(key, new MemoryStream(content), content.Length, "image/png", Ct);
        }

        Assert.Equal(content, await File.ReadAllBytesAsync(PathOf(Key), Ct)); // Without a server key as always.
        var foreign = Path.Combine(Root, "readme.txt");
        await File.WriteAllTextAsync(foreign, "not ours", Ct);
        var (oldLeftover, newLeftover) = (PathOf(Key) + ".partial-" + new string('a', 32), PathOf(Key) + ".partial-" + new string('b', 32));
        await File.WriteAllTextAsync(oldLeftover, "half", Ct);
        await File.WriteAllTextAsync(newLeftover, "half", Ct);
        File.SetLastWriteTimeUtc(oldLeftover, DateTime.UtcNow.AddDays(-2));

        async Task CheckAsync(string? current, string? previous, int converted, int unchanged)
        {
            var result = await Protector(current, previous).ApplyAsync(new Progress<long>(), Ct);
            var id = current is null ? null : ServerKey.Load(current, out _)!.Id;
            Assert.Equal((id, converted, unchanged, true), (result.ServerKeyId, result.Converted, result.Unchanged, result.Complete));
            foreach (var key in keys)
            {
                Assert.Equal(id, EncryptedFile.KeyIdOf(await File.ReadAllBytesAsync(PathOf(key), Ct)));
                Assert.Equal(content, await ReadAsync(Storage(current), key));
            }
        }

        Assert.Equal(content, await ReadAsync(Storage(first))); // Before it is converted.
        await CheckAsync(first, null, 3, 0);
        await CheckAsync(first, null, 0, 3);
        Assert.False(File.Exists(oldLeftover));
        Assert.True(File.Exists(newLeftover)); // May still be being written.
        Assert.Equal("not ours", await File.ReadAllTextAsync(foreign, Ct));

        // The former key was taken away too early: nothing is lost, and the key is named.
        var tooEarly = await Protector(second, null).ApplyAsync(new Progress<long>(), Ct);
        Assert.False(tooEarly.Complete);
        Assert.Equal((ServerKey.Load(first, out _)!.Id, 3L), (tooEarly.MissingServerKeys.Single().Key, tooEarly.MissingServerKeys.Single().Value));
        var error = await Assert.ThrowsAsync<StorageUnavailableException>(() => ReadAsync(Storage(second)));
        Assert.IsType<ServerKeyMissingException>(error.InnerException);

        await CheckAsync(second, first, 3, 0);
        await CheckAsync(null, second, 3, 0); // Taken off, for going back to an earlier version.
        Assert.False(Protector(null, null).HasServerKey);
    }

    [Fact]
    public async Task A_file_that_cannot_be_converted_stays_and_the_others_go_on()
    {
        var other = Key[..^1] + "0";
        var (first, second) = (KeyFile(), KeyFile());
        foreach (var key in new[] { Key, other })
        {
            await Storage(first).PutAsync(key, new MemoryStream([1, 2, 3]), 3, "image/png", Ct);
        }

        var damaged = await File.ReadAllBytesAsync(PathOf(Key), Ct);
        damaged[^1] ^= 1;
        await File.WriteAllBytesAsync(PathOf(Key), damaged, Ct);
        var result = await Protector(second, first).ApplyAsync(new Progress<long>(), Ct);
        Assert.Equal((1L, 1L), (result.Converted, result.Failed));
        Assert.Equal(damaged, await File.ReadAllBytesAsync(PathOf(Key), Ct));
        Assert.Equal([1, 2, 3], await ReadAsync(Storage(second), other));
        Assert.Equal(2, Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Converting reads a file for a while. What is deleted meanwhile must not come back.</summary>
    [Fact]
    public async Task A_file_deleted_while_it_is_converted_stays_deleted()
    {
        var plain = Storage(null);
        var storage = Storage(KeyFile());
        var content = RandomNumberGenerator.GetBytes(3 * 1024 * 1024);
        for (var round = 0; round < 20; round++)
        {
            await plain.PutAsync(Key, new MemoryStream(content), content.Length, "image/png", Ct);
            var converting = Task.Run(() => storage.ConvertAsync(Key, Ct), Ct);
            await Task.Delay(round, Ct);
            try
            {
                await storage.DeleteAsync(Key, Ct);
            }
            catch (StorageUnavailableException)
            {
                await converting;
                await storage.DeleteAsync(Key, Ct); // Windows: in use for a moment. The caller tries again.
            }

            await converting;
            Assert.Empty(Directory.GetFiles(Root, "*", SearchOption.AllDirectories));
        }
    }

    /// <summary>Files are kept for years: this file must be readable in every later version.</summary>
    [Fact]
    public async Task Files_of_this_version_stay_readable()
    {
        const string stored = "AFJ1ZW50aXMBQPquub1u9hzIx8bFxMPCwcC/vr28u7q5uLe2tbSzsrGwr66trKuqqSR38PMWSnrC7xPPkUTGIBhnBUDTy4d1";
        var file = Path.Combine(_folder, "fixed.key");
        await File.WriteAllTextAsync(file, Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray()), Ct);
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(Key))!);
        await File.WriteAllBytesAsync(PathOf(Key), Convert.FromBase64String(stored), Ct);
        Assert.Equal("Ruentis"u8.ToArray(), await ReadAsync(Storage(file)));
    }

    [Theory]
    [InlineData("None", "", true)]
    [InlineData("", "", true)]
    [InlineData("aes256", "", true)]
    [InlineData("aws:kms", "", true)]
    [InlineData("aws:kms", "arn:aws:kms:eu-west-1:111122223333:key/1234", true)]
    [InlineData("AES256", "alias/files", false)]
    [InlineData("aws:kms", "a\r\nx: y", false)]
    [InlineData("yes", "", false)]
    public void The_encryption_asked_of_S3_is_checked(string encryption, string kmsKey, bool valid)
    {
        var options = new StorageOptions { Provider = "S3" };
        (options.S3.Endpoint, options.S3.Bucket, options.S3.AccessKeyId, options.S3.SecretAccessKey) = ("https://s3.test", "files", "id", "secret");
        (options.S3.ServerSideEncryption, options.S3.KmsKeyId) = (encryption, kmsKey);
        Assert.Equal(valid, new StorageOptionsValidator().Validate(null, options).Succeeded);
    }

    // ---- Helpers ---

    private string KeyFile()
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".key");
        File.WriteAllText(path, ServerKey.CreateText());
        return path;
    }

    private string PathOf(string key) => Path.Combine(Root, key.Replace('/', Path.DirectorySeparatorChar));

    private static ServerKeys Keys(string? current, string? previous = null) =>
        new(Options.Create(new KeyProtectionOptions { KeyFile = current, PreviousKeyFile = previous }));

    private LocalAttachmentStorage Storage(string? current) => new(Root, Keys(current));

    private FileProtector Protector(string? current, string? previous)
    {
        var keys = Keys(current, previous);
        return new FileProtector(new OneStorage(new LocalAttachmentStorage(Root, keys)), keys, TimeProvider.System, NullLogger<FileProtector>.Instance);
    }

    private static async Task<byte[]> ReadAsync(LocalAttachmentStorage storage, string key = Key)
    {
        await using var stream = (await storage.OpenReadAsync(key, Ct))!;
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, Ct);
        return copy.ToArray();
    }

    private sealed class OneStorage(IAttachmentStorage storage) : IAttachmentStorageProviderRegistry
    {
        public string DefaultProvider => StorageOptions.LocalProvider;

        public IAttachmentStorage Resolve(string? provider) => storage;
    }

    /// <summary>Gives a few bytes at a time, as a network does.</summary>
    private sealed class SlowStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 7001)], cancellationToken);
    }
}
