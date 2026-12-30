using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Audorix.Ruentis.IntegrationTests.Support;

/// <summary>
/// A security key in software (Phase 158): answers what the server asks the browser for, with a real
/// ES256 key. The properties let a test answer the way a false page or a copied key would.
/// </summary>
internal sealed class SoftwareAuthenticator(string origin) : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private string? _userHandle;

    public byte[] Id { get; init; } = RandomNumberGenerator.GetBytes(32);

    public string Origin { get; set; } = origin;

    /// <summary>The person showed a finger or face, or typed the PIN.</summary>
    public bool Verified { get; set; } = true;

    public uint Counter { get; set; } = 1;

    public string IdText => Base64Url.EncodeToString(Id);

    /// <summary>What <c>navigator.credentials.create</c> answers.</summary>
    public object Create(JsonElement options)
    {
        _userHandle = options.GetProperty("user").GetProperty("id").GetString();
        var parameters = _key.ExportParameters(includePrivateParameters: false);
        byte[] cose =
        [
            0xA5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, // kty EC2, alg ES256, crv P-256
            0x21, 0x58, 32, .. parameters.Q.X!,
            0x22, 0x58, 32, .. parameters.Q.Y!,
        ];
        byte[] data =
        [
            .. Head(options.GetProperty("rp").GetProperty("id").GetString()!, 0x40),
            .. new byte[16], 0, (byte)Id.Length, .. Id, .. cose,
        ];
        byte[] attestation =
        [
            0xA3, .. Text("fmt"), .. Text("none"), .. Text("attStmt"), 0xA0, .. Text("authData"), 0x59, (byte)(data.Length >> 8), (byte)data.Length, .. data,
        ];
        return new
        {
            id = IdText,
            rawId = IdText,
            type = "public-key",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(ClientData("webauthn.create", options)),
                attestationObject = Base64Url.EncodeToString(attestation),
                transports = new[] { "internal" },
            },
        };
    }

    /// <summary>What <c>navigator.credentials.get</c> answers.</summary>
    public object Get(JsonElement options)
    {
        Counter++;
        var data = Head(options.GetProperty("rpId").GetString()!, 0);
        var client = ClientData("webauthn.get", options);
        var signature = _key.SignData([.. data, .. SHA256.HashData(client)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return new
        {
            id = IdText,
            rawId = IdText,
            type = "public-key",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(client),
                authenticatorData = Base64Url.EncodeToString(data),
                signature = Base64Url.EncodeToString(signature),
                userHandle = _userHandle,
            },
        };
    }

    public void Dispose() => _key.Dispose();

    private byte[] Head(string domain, byte flags)
    {
        var counter = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(counter, Counter);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(domain)), (byte)(flags | 0x01 | (Verified ? 0x04 : 0)), .. counter];
    }

    private byte[] ClientData(string type, JsonElement options) => JsonSerializer.SerializeToUtf8Bytes(
        new { type, challenge = options.GetProperty("challenge").GetString(), origin = Origin, crossOrigin = false });

    private static byte[] Text(string text) => [(byte)(0x60 + text.Length), .. Encoding.ASCII.GetBytes(text)];
}
