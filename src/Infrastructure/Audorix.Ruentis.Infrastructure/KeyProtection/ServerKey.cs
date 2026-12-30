using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Audorix.Ruentis.Infrastructure.KeyProtection;

/// <summary>
/// The server key (Phase 159): 32 random bytes in a file outside the database. It encrypts the Data Protection keys,
/// which in turn protect saved secrets and sign-ins, and the files on the server's own disk (Phase 161). Never used directly: each purpose has a key derived from it.
/// </summary>
public sealed class ServerKey
{
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int MaxFileBytes = 4096;

    // Never change these texts: they go into the derived keys.
    private const string IdPurpose = "Ruentis.ServerKey.Id.v1";
    private const string DataKeysPurpose = "Ruentis.ServerKey.DataProtectionKeys.v1";
    private const string FilesPurpose = "Ruentis.ServerKey.Files.v1";

    private readonly byte[] _dataKeys;
    private readonly byte[] _files;

    private ServerKey(byte[] secret)
    {
        Id = Convert.ToHexStringLower(Derive(secret, IdPurpose, 8));
        _dataKeys = Derive(secret, DataKeysPurpose, KeyBytes);
        _files = Derive(secret, FilesPurpose, KeyBytes);
    }

    /// <summary>Names the key in the database and in messages. It reveals nothing about the key.</summary>
    public string Id { get; }

    /// <summary>The text of a new key file.</summary>
    public static string CreateText() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyBytes));

    /// <summary>Null when the text is not 32 bytes in Base64.</summary>
    public static ServerKey? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var secret = new byte[KeyBytes];
        text = text.Trim();
        return Base64.IsValid(text, out var length) && length == KeyBytes && Convert.TryFromBase64String(text, secret, out _) ? new ServerKey(secret) : null;
    }

    /// <summary>Reads a key file. The error is for the operator and never includes the file's content.</summary>
    public static ServerKey? Load(string path, out string? error)
    {
        error = null;
        try
        {
            if (Directory.Exists(path))
            {
                // Docker makes a folder when the file to mount does not exist.
                error = $"'{path}' is a folder, not a key file.";
                return null;
            }

            var file = new FileInfo(path);
            if (!file.Exists)
            {
                error = $"the file '{path}' does not exist.";
                return null;
            }

            var key = file.Length <= MaxFileBytes ? Parse(File.ReadAllText(path)) : null;
            error = key is null ? $"'{path}' is not a key file. Make one with the create-server-key command." : null;
            return key;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = $"the file '{path}' cannot be read ({ex.GetType().Name}). The account that runs the server needs read access.";
            return null;
        }
    }

    /// <summary>AES-256-GCM: nonce, tag, then the encrypted text, in Base64.</summary>
    public string Encrypt(string text)
    {
        var plain = Encoding.UTF8.GetBytes(text);
        var result = new byte[NonceBytes + TagBytes + plain.Length];
        RandomNumberGenerator.Fill(result.AsSpan(0, NonceBytes));
        using var aes = new AesGcm(_dataKeys, TagBytes);
        aes.Encrypt(result.AsSpan(0, NonceBytes), plain, result.AsSpan(NonceBytes + TagBytes), result.AsSpan(NonceBytes, TagBytes));
        CryptographicOperations.ZeroMemory(plain);
        return Convert.ToBase64String(result);
    }

    /// <exception cref="CryptographicException">Damaged, or made with another key.</exception>
    public string Decrypt(string value)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(value);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("The stored key is damaged.", ex);
        }

        if (bytes.Length < NonceBytes + TagBytes)
        {
            throw new CryptographicException("The stored key is damaged.");
        }

        var plain = new byte[bytes.Length - NonceBytes - TagBytes];
        using var aes = new AesGcm(_dataKeys, TagBytes);
        aes.Decrypt(bytes.AsSpan(0, NonceBytes), bytes.AsSpan(NonceBytes + TagBytes), bytes.AsSpan(NonceBytes, TagBytes), plain);
        var text = Encoding.UTF8.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        return text;
    }

    /// <summary>The key of one stored file. The same salt and place give the same key.</summary>
    internal byte[] DeriveFileKey(ReadOnlySpan<byte> salt, string storageKey)
    {
        var key = new byte[KeyBytes];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, _files, key, salt, Encoding.UTF8.GetBytes(storageKey));
        return key;
    }

    private static byte[] Derive(byte[] secret, string purpose, int length) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, length, salt: null, info: Encoding.UTF8.GetBytes(purpose));
}
