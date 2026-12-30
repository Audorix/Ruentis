using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Infrastructure.KeyProtection;

/// <summary><c>KeyProtection:*</c> settings. The host resolves relative paths against its content root.</summary>
public sealed class KeyProtectionOptions
{
    public const string SectionName = "KeyProtection";

    /// <summary>The server key. Empty: the keys in the database are not protected, as before Phase 159.</summary>
    public string? KeyFile { get; set; }

    /// <summary>
    /// The key used until now, while changing to another one. Without <see cref="KeyFile"/> the protection is taken
    /// off again, which going back to a version before Phase 159 needs.
    /// </summary>
    public string? PreviousKeyFile { get; set; }
}

internal sealed class KeyProtectionOptionsValidator : IValidateOptions<KeyProtectionOptions>
{
    public ValidateOptionsResult Validate(string? name, KeyProtectionOptions options)
    {
        var failures = new List<string>();
        foreach (var (setting, path) in new[] { (nameof(options.KeyFile), options.KeyFile), (nameof(options.PreviousKeyFile), options.PreviousKeyFile) })
        {
            if (!string.IsNullOrWhiteSpace(path) && ServerKey.Load(path.Trim(), out var error) is null)
            {
                failures.Add($"{KeyProtectionOptions.SectionName}:{setting}: {error}");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>The server keys this process has, read once.</summary>
internal sealed class ServerKeys
{
    private readonly Dictionary<string, ServerKey> _all = new(StringComparer.Ordinal);

    public ServerKeys(IOptions<KeyProtectionOptions> options)
    {
        Current = Read(options.Value.KeyFile);
        Previous = Read(options.Value.PreviousKeyFile);
    }

    public ServerKey? Current { get; }

    public ServerKey? Previous { get; }

    public ServerKey? Find(string? id) => id is null ? null : _all.GetValueOrDefault(id);

    private ServerKey? Read(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var key = ServerKey.Load(path.Trim(), out var error)
            ?? throw new OptionsValidationException(KeyProtectionOptions.SectionName, typeof(KeyProtectionOptions), [error!]);
        _all[key.Id] = key;
        return key;
    }
}

/// <summary>Data Protection calls this for each new key it stores.</summary>
internal sealed class ServerKeyXmlEncryptor(ServerKey key) : IXmlEncryptor
{
    internal static readonly XName ElementName = "ruentisServerKey";
    internal const string KeyAttribute = "key";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);
        var element = new XElement(ElementName, new XAttribute(KeyAttribute, key.Id), key.Encrypt(plaintextElement.ToString(SaveOptions.DisableFormatting)));
        return new EncryptedXmlInfo(element, typeof(ServerKeyXmlDecryptor));
    }
}

/// <summary>
/// Never rename, move to another namespace or assembly, or delete: the full name of this type is stored with every
/// key, and Data Protection creates it by that name.
/// </summary>
[SuppressMessage("Performance", "CA1812", Justification = "Created by Data Protection.")]
internal sealed class ServerKeyXmlDecryptor : IXmlDecryptor
{
    private readonly ServerKeys _keys;

    public ServerKeyXmlDecryptor(IServiceProvider services) => _keys = services.GetRequiredService<ServerKeys>();

    public XElement Decrypt(XElement encryptedElement) => Decrypt(encryptedElement, _keys);

    internal static XElement Decrypt(XElement element, ServerKeys keys)
    {
        ArgumentNullException.ThrowIfNull(element);
        var id = element.Attribute(ServerKeyXmlEncryptor.KeyAttribute)?.Value;
        var key = keys.Find(id) ?? throw new CryptographicException($"The server key {id} is needed to read this key.");
        return XElement.Parse(key.Decrypt(element.Value));
    }
}
