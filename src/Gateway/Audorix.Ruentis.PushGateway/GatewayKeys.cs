using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Audorix.Ruentis.PushGateway;

/// <summary>
/// The key of a server: <c>rpg_</c>, the server's number and 32 random bytes. Only its SHA-256 is kept, which is enough
/// because nobody can guess 32 random bytes.
/// </summary>
internal static class GatewayKeys
{
    private const string Prefix = "rpg_";
    private const int IdLength = 32;

    public static string Create(Guid serverId) => $"{Prefix}{serverId:N}_{Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))}";

    public static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    /// <summary>The server a key names. It still has to be compared with <see cref="Matches"/>.</summary>
    public static Guid? ServerOf(string? key) =>
        key is not null && key.Length is > 60 and < 100 && key.StartsWith(Prefix, StringComparison.Ordinal) && key[Prefix.Length + IdLength] == '_'
        && Guid.TryParseExact(key.AsSpan(Prefix.Length, IdLength), "N", out var id) ? id : null;

    public static bool Matches(string key, byte[] hash) => CryptographicOperations.FixedTimeEquals(Hash(key), hash);
}
