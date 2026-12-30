using System.Security.Cryptography;
using System.Xml.Linq;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 159: the key file, and the stored keys it protects.</summary>
public sealed class ServerKeyTests
{
    // As ASP.NET Core stores a key without protection.
    private const string Plain = """
        <key id="2f6e0c1c-55f0-4a3a-9d34-7b1f6d3f9e11" version="1"><creationDate>2026-01-01T00:00:00Z</creationDate><descriptor deserializerType="x"><descriptor>
        <masterKey p4:requiresEncryption="true" xmlns:p4="http://schemas.asp.net/2015/03/dataProtection"><!-- Warning --><value>c2VjcmV0LW1hc3Rlci1rZXk=</value></masterKey></descriptor></descriptor></key>
        """;

    [Fact]
    public void A_key_file_holds_32_bytes_in_base64()
    {
        var text = ServerKey.CreateText();
        Assert.Equal(ServerKey.Parse(text)!.Id, ServerKey.Parse($"  {text}\r\n")!.Id);
        Assert.NotEqual(ServerKey.Parse(text)!.Id, ServerKey.Parse(ServerKey.CreateText())!.Id);
        foreach (var wrong in new[] { "", "a password", Convert.ToBase64String(new byte[31]), Convert.ToBase64String(new byte[33]), text + text })
        {
            Assert.Null(ServerKey.Parse(wrong));
        }
    }

    [Fact]
    public void What_was_encrypted_is_read_only_unchanged_and_with_the_same_key()
    {
        var text = ServerKey.CreateText();
        var key = ServerKey.Parse(text)!;
        var stored = key.Encrypt("Größe");
        Assert.NotEqual(stored, key.Encrypt("Größe"));
        Assert.Equal("Größe", ServerKey.Parse(text)!.Decrypt(stored));

        var changed = Convert.FromBase64String(stored);
        changed[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => key.Decrypt(Convert.ToBase64String(changed)));
        Assert.ThrowsAny<CryptographicException>(() => key.Decrypt("short"));
        Assert.ThrowsAny<CryptographicException>(() => ServerKey.Parse(ServerKey.CreateText())!.Decrypt(stored));
    }

    /// <summary>The key texts must give the same result in every later version, or all stored keys are lost.</summary>
    [Fact]
    public void Stored_keys_of_this_version_stay_readable()
    {
        var key = ServerKey.Parse(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray()))!;
        Assert.Equal("40faaeb9bd6ef61c", key.Id);
        Assert.Equal("kept", key.Decrypt("AAECAwQFBgcICQoLMMvXw3Ju1clc0L48UfnB6vI3w8g="));
        Assert.Equal("Audorix.Ruentis.Infrastructure.KeyProtection.ServerKeyXmlDecryptor", typeof(ServerKeyXmlDecryptor).FullName);
        Assert.Equal("Audorix.Ruentis.Infrastructure", typeof(ServerKeyXmlDecryptor).Assembly.GetName().Name);
    }

    [Fact]
    public void A_stored_key_is_protected_moved_and_opened_again()
    {
        using var files = new KeyFiles();
        var (first, second) = (files.Create(), files.Create());
        var both = Keys(first, second);

        var plain = StoredKey.Read(Plain, both);
        Assert.Equal((StoredKeyState.Plain, null), (plain.State, plain.ServerKeyId));
        var closed = plain.Rewrite(both.Previous);
        Assert.DoesNotContain("c2VjcmV0", closed, StringComparison.Ordinal);
        Assert.Contains("2f6e0c1c-55f0-4a3a-9d34-7b1f6d3f9e11", closed, StringComparison.Ordinal);

        Assert.Equal((StoredKeyState.Protected, both.Previous!.Id), (StoredKey.Read(closed, both).State, StoredKey.Read(closed, both).ServerKeyId));
        Assert.Equal((StoredKeyState.Unreadable, both.Previous.Id), (StoredKey.Read(closed, Keys(first, null)).State, StoredKey.Read(closed, Keys(first, null)).ServerKeyId));
        Assert.Equal(StoredKeyState.Unreadable, StoredKey.Read(closed, Keys(null, null)).State);

        var moved = StoredKey.Read(closed, both).Rewrite(both.Current);
        Assert.Equal(both.Current!.Id, StoredKey.Read(moved, Keys(first, null)).ServerKeyId);

        // Opened again it is as it was, and can be protected again.
        var opened = StoredKey.Read(moved, both).Rewrite(null);
        Assert.Equal(StoredKeyState.Plain, StoredKey.Read(opened, both).State);
        Assert.Equal("c2VjcmV0LW1hc3Rlci1rZXk=", XElement.Parse(opened).Descendants("value").Single().Value);
    }

    [Fact]
    public void Other_rows_are_left_alone()
    {
        var keys = Keys(null, null);
        Assert.Equal(StoredKeyState.Other, StoredKey.Read("<revocation version=\"1\" />", keys).State);
        Assert.Equal(StoredKeyState.Other, StoredKey.Read("not xml", keys).State);
        Assert.Equal(StoredKeyState.Other, StoredKey.Read(null, keys).State);
        // Protected in ASP.NET Core's own way, for example with a certificate.
        Assert.Equal(StoredKeyState.Other, StoredKey.Read(
            """<key><p:encryptedSecret decryptorType="Other.Decryptor, Other" xmlns:p="http://schemas.asp.net/2015/03/dataProtection"><x /></p:encryptedSecret></key>""", keys).State);
    }

    [Fact]
    public void A_wrong_key_file_is_a_configuration_error_that_does_not_show_its_content()
    {
        using var files = new KeyFiles();
        var wrong = Path.Combine(files.Folder, "wrong.key");
        File.WriteAllText(wrong, "my-secret-text");
        var result = new KeyProtectionOptionsValidator().Validate(null, new KeyProtectionOptions { KeyFile = wrong, PreviousKeyFile = Path.Combine(files.Folder, "missing.key") });
        Assert.True(result.Failed);
        Assert.Contains("KeyProtection:KeyFile", result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("missing.key' does not exist", result.FailureMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("my-secret-text", result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("is a folder", new KeyProtectionOptionsValidator().Validate(null, new KeyProtectionOptions { KeyFile = files.Folder }).FailureMessage, StringComparison.Ordinal);
        Assert.True(new KeyProtectionOptionsValidator().Validate(null, new KeyProtectionOptions { KeyFile = " " }).Succeeded);
        Assert.True(new KeyProtectionOptionsValidator().Validate(null, new KeyProtectionOptions { KeyFile = files.Create() }).Succeeded);
    }

    private static ServerKeys Keys(string? current, string? previous) =>
        new(Options.Create(new KeyProtectionOptions { KeyFile = current, PreviousKeyFile = previous }));

    private sealed class KeyFiles : IDisposable
    {
        public string Folder { get; } = Directory.CreateTempSubdirectory("ruentis-tests-").FullName;

        public string Create()
        {
            var path = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".key");
            File.WriteAllText(path, ServerKey.CreateText());
            return path;
        }

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }
}
