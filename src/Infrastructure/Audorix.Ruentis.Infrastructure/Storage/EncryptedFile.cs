using System.Buffers.Binary;
using System.Security.Cryptography;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Infrastructure.KeyProtection;

namespace Audorix.Ruentis.Infrastructure.Storage;

/// <summary>
/// How a file is stored on the server's own disk when there is a server key (Phase 161). Never change this format: files
/// stay for years.
/// <code>
/// header   mark (8) | version (1) | id of the server key (8) | random value (32)
/// parts    up to 64 KB encrypted with AES-256-GCM, each followed by its tag (16)
/// </code>
/// Every file has its own key, derived from the server key, the random value and the storage key, so a file cannot pass
/// for another one. A part's nonce holds its number and whether it is the last, so parts cannot be moved or cut off.
/// Parts are read on their own: seeking in a video does not read what comes before.
/// </summary>
internal static class EncryptedFile
{
    public const int PartBytes = 64 * 1024;
    public const int TagBytes = 16;
    public const int HeaderBytes = 8 + 1 + IdBytes + SaltBytes;
    private const int StoredPartBytes = PartBytes + TagBytes;
    private const int IdBytes = 8;
    private const int SaltBytes = 32;
    private const byte Version = 1;

    /// <summary>Starts with a zero byte, which no accepted file type has together with the rest.</summary>
    private static ReadOnlySpan<byte> Mark => "\0Ruentis"u8;

    /// <summary>The server key a file needs. Null: it is not encrypted.</summary>
    /// <exception cref="InvalidDataException">Made by a newer version, or damaged.</exception>
    public static string? KeyIdOf(ReadOnlyMemory<byte> memory)
    {
        var start = memory.Span;
        if (!start.StartsWith(Mark))
        {
            return null;
        }

        return start.Length >= HeaderBytes && start[Mark.Length] == Version
            ? Convert.ToHexStringLower(start.Slice(Mark.Length + 1, IdBytes))
            : throw new InvalidDataException("The encrypted file is damaged, or was written by a newer version.");
    }

    public static async Task WriteAsync(Stream content, Stream target, ServerKey key, string storageKey, CancellationToken cancellationToken)
    {
        var header = new byte[HeaderBytes];
        Mark.CopyTo(header);
        header[Mark.Length] = Version;
        Convert.FromHexString(key.Id).CopyTo(header, Mark.Length + 1);
        RandomNumberGenerator.Fill(header.AsSpan(^SaltBytes));
        await target.WriteAsync(header, cancellationToken).ConfigureAwait(false);

        using var aes = Cipher(key, header, storageKey);
        var (part, next, stored) = (new byte[PartBytes], new byte[PartBytes], new byte[StoredPartBytes]);
        var count = await content.ReadAtLeastAsync(part, PartBytes, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        for (long number = 0; ; number++)
        {
            var following = count < PartBytes ? 0 : await content.ReadAtLeastAsync(next, PartBytes, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            Seal(aes, number, following == 0, part.AsSpan(0, count), stored);
            await target.WriteAsync(stored.AsMemory(0, count + TagBytes), cancellationToken).ConfigureAwait(false);
            if (following == 0)
            {
                return;
            }

            (part, next, count) = (next, part, following);
        }
    }

    private static void Seal(AesGcm aes, long number, bool last, ReadOnlySpan<byte> plain, Span<byte> stored)
    {
        Span<byte> nonce = stackalloc byte[12];
        Nonce(nonce, number, last);
        aes.Encrypt(nonce, plain, stored[..plain.Length], stored.Slice(plain.Length, TagBytes));
    }

    private static void Nonce(Span<byte> nonce, long number, bool last)
    {
        nonce.Clear();
        nonce[0] = last ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(nonce[4..], number);
    }

    private static AesGcm Cipher(ServerKey key, ReadOnlySpan<byte> header, string storageKey)
    {
        var fileKey = key.DeriveFileKey(header[^SaltBytes..], storageKey);
        var aes = new AesGcm(fileKey, TagBytes);
        CryptographicOperations.ZeroMemory(fileKey);
        return aes;
    }

    /// <summary>The original content of an encrypted file. It owns the file.</summary>
    /// <remarks>Only what was checked against its tag is given out. Damage throws <see cref="StorageUnavailableException"/>.</remarks>
    public sealed class Reader : Stream
    {
        private readonly FileStream _file;
        private readonly AesGcm _aes;
        private readonly long _parts;
        private readonly byte[] _stored = new byte[StoredPartBytes];
        private readonly byte[] _part = new byte[PartBytes];
        private long _loaded = -1;
        private long _position;

        /// <exception cref="InvalidDataException">The length cannot be that of a complete file.</exception>
        public Reader(FileStream file, byte[] header, ServerKey key, string storageKey)
        {
            var body = file.Length - HeaderBytes;
            _parts = (body + StoredPartBytes - 1) / StoredPartBytes;
            Length = body - (_parts * TagBytes);
            // Only an empty file has an empty part.
            if (_parts < 1 || Length < (_parts - 1) * PartBytes || (_parts > 1 && Length == (_parts - 1) * PartBytes))
            {
                throw new InvalidDataException("The encrypted file is not complete.");
            }

            _file = file;
            _aes = Cipher(key, header, storageKey);
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length { get; }

        public override long Position
        {
            get => _position;
            set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Wanted(buffer.Length) is not { } part)
            {
                return 0;
            }

            if (part != _loaded)
            {
                var (offset, size) = Place(part);
                var stored = _stored.AsMemory(0, size);
                for (int read = 0, count; read < size; read += count)
                {
                    count = await RandomAccess.ReadAsync(_file.SafeFileHandle, stored[read..], offset + read, cancellationToken).ConfigureAwait(false);
                    ThrowIfEnd(count);
                }

                Open(part, size);
            }

            return Take(part, buffer.Span);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (Wanted(buffer.Length) is not { } part)
            {
                return 0;
            }

            if (part != _loaded)
            {
                var (offset, size) = Place(part);
                for (int read = 0, count; read < size; read += count)
                {
                    count = RandomAccess.Read(_file.SafeFileHandle, _stored.AsSpan(read, size - read), offset + read);
                    ThrowIfEnd(count);
                }

                Open(part, size);
            }

            return Take(part, buffer);
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => Length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _aes.Dispose();
                _file.Dispose();
                CryptographicOperations.ZeroMemory(_part);
            }

            base.Dispose(disposing);
        }

        private long? Wanted(int count) => count > 0 && _position < Length ? _position / PartBytes : null;

        private (long Offset, int Size) Place(long part) =>
            (HeaderBytes + (part * StoredPartBytes), part < _parts - 1 ? StoredPartBytes : (int)(Length - (part * PartBytes)) + TagBytes);

        private void Open(long part, int size)
        {
            Span<byte> nonce = stackalloc byte[12];
            Nonce(nonce, part, part == _parts - 1);
            _loaded = -1;
            try
            {
                _aes.Decrypt(nonce, _stored.AsSpan(0, size - TagBytes), _stored.AsSpan(size - TagBytes, TagBytes), _part.AsSpan(0, size - TagBytes));
            }
            catch (CryptographicException ex)
            {
                throw Damaged(ex);
            }

            _loaded = part;
        }

        private int Take(long part, Span<byte> buffer)
        {
            var start = (int)(_position - (part * PartBytes));
            var count = (int)Math.Min(Math.Min(PartBytes - start, Length - _position), buffer.Length);
            _part.AsSpan(start, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        private static void ThrowIfEnd(int count)
        {
            if (count == 0)
            {
                throw Damaged(null);
            }
        }
    }

    public static StorageUnavailableException Damaged(Exception? inner) =>
        new("The stored file is damaged.", inner as InvalidDataException ?? new InvalidDataException("The encrypted file is damaged.", inner));
}
