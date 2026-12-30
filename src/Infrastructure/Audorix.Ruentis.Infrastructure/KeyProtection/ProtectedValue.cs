using System.Buffers.Text;

namespace Audorix.Ruentis.Infrastructure.KeyProtection;

/// <summary>What can be told about a protected value without reading it, and so without making a new key.</summary>
internal static class ProtectedValue
{
    /// <summary>Data Protection's format: four fixed bytes, then the key's identifier.</summary>
    public static Guid? KeyOf(string value)
    {
        try
        {
            var bytes = Base64Url.DecodeFromChars(value);
            return bytes.Length > 20 && bytes.AsSpan(0, 4).SequenceEqual<byte>([0x09, 0xF0, 0xC9, 0xF0]) ? new Guid(bytes.AsSpan(4, 16)) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>The key's identifier from the name of its row, or an empty one.</summary>
    public static Guid KeyOfName(string? name) =>
        name?.StartsWith("key-", StringComparison.Ordinal) == true && Guid.TryParse(name.AsSpan(4), out var id) ? id : Guid.Empty;
}
