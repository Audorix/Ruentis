using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace Audorix.Ruentis.Infrastructure.KeyProtection;

internal enum StoredKeyState
{
    /// <summary>No secret inside, or protected in another way: left alone.</summary>
    Other,
    Plain,
    Protected,

    /// <summary>Its server key is not here, or it is damaged.</summary>
    Unreadable,
}

/// <summary>One row of <c>data_protection_keys</c> in ASP.NET Core's XML format.</summary>
internal sealed class StoredKey
{
    private static readonly XNamespace Format = "http://schemas.asp.net/2015/03/dataProtection";
    private static readonly XName RequiresEncryption = Format + "requiresEncryption";
    private static readonly XName EncryptedSecret = Format + "encryptedSecret";
    private const string DecryptorType = "decryptorType";

    private readonly XElement _root;
    private readonly ServerKeys _keys;

    private StoredKey(XElement root, ServerKeys keys)
    {
        _root = root;
        _keys = keys;
        var wrapped = Wrapped().ToList();
        ServerKeyId = wrapped.Select(IdOf).FirstOrDefault(i => i is not null);
        State = wrapped.Count > 0 ? (wrapped.TrueForAll(CanRead) ? StoredKeyState.Protected : StoredKeyState.Unreadable)
            : Plain().Any() ? StoredKeyState.Plain
            : StoredKeyState.Other;
    }

    public StoredKeyState State { get; }

    /// <summary>The server key it is protected with.</summary>
    public string? ServerKeyId { get; }

    public static StoredKey Read(string? xml, ServerKeys keys)
    {
        try
        {
            return new StoredKey(XElement.Parse(xml ?? string.Empty), keys);
        }
        catch (XmlException)
        {
            return new StoredKey(new XElement("damaged"), keys); // Data Protection skips it too.
        }
    }

    /// <summary>The same key protected with <paramref name="target"/>, or not protected when it is null.</summary>
    public string Rewrite(ServerKey? target)
    {
        foreach (var element in Wrapped().ToList())
        {
            var secret = ServerKeyXmlDecryptor.Decrypt(element.Elements().Single(), _keys);
            secret.SetAttributeValue(RequiresEncryption, true); // What marks it as secret for the next time.
            element.ReplaceWith(secret);
        }

        if (target is not null)
        {
            var encryptor = new ServerKeyXmlEncryptor(target);
            foreach (var element in Plain().ToList())
            {
                var encrypted = encryptor.Encrypt(new XElement(element));
                element.ReplaceWith(new XElement(EncryptedSecret, new XAttribute(DecryptorType, encrypted.DecryptorType.AssemblyQualifiedName!), encrypted.EncryptedElement));
            }
        }

        return _root.ToString(SaveOptions.DisableFormatting);
    }

    private IEnumerable<XElement> Plain() => _root.DescendantsAndSelf().Where(e => (bool?)e.Attribute(RequiresEncryption) == true);

    private IEnumerable<XElement> Wrapped() => _root.Descendants(EncryptedSecret)
        .Where(e => e.Attribute(DecryptorType)?.Value.StartsWith(typeof(ServerKeyXmlDecryptor).FullName + ",", StringComparison.Ordinal) == true);

    private static string? IdOf(XElement wrapped) => wrapped.Elements().FirstOrDefault()?.Attribute(ServerKeyXmlEncryptor.KeyAttribute)?.Value;

    private bool CanRead(XElement wrapped)
    {
        try
        {
            _ = ServerKeyXmlDecryptor.Decrypt(wrapped.Elements().Single(), _keys);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or XmlException or InvalidOperationException)
        {
            return false;
        }
    }
}
