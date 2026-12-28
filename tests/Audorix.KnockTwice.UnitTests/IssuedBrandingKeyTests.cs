using System.Security.Cryptography;
using Audorix.KnockTwice.Api.Administration;
using Audorix.KnockTwice.Application.Branding;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>
/// Phase 150: customers keep the branding removal keys they were given, whatever the product, its settings or its code
/// are called. The key below was issued before the renaming was finished and must never be regenerated: when this test
/// fails, the change breaks keys that customers have.
/// </summary>
public sealed class IssuedBrandingKeyTests
{
    // Signed with a throwaway key made for this test, not with the Audorix signing key.
    private const string PublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAERu7pPuUdfeAUqscLYmL7TVEv27BJLDUl4j6iEOt60wKtL5LvW5/97Unbxz8fNoxj2zzponE4tHXjEQTrYPZHJw==";

    private const string IssuedKey =
        "KT1.eyJ2ZXJzaW9uIjoxLCJpZCI6IjNmOWMwYTFiMmQ0ZSIsImxpY2Vuc2VlIjoiRXhhbXBsZSBMdGQiLCJkb21haW5zIjpbImNoYXQuZXhhbXBsZS5jb20iLCIqLmV4YW1wbGUuY29tIl0sImlzc3VlZE9uIjoiMjAyNi0xMi0yOCIsImV4cGlyZXNPbiI6bnVsbH0.LpX-835KaRxDwsA5h3o-IFiLuZN9Gnze7HPfHZftwKnxeg7xvSbCoZa3EMSZLCmxrL3Upj68p2yZ9BXR26aPSw";

    [Fact]
    public void A_key_issued_before_the_renaming_is_still_accepted()
    {
        Assert.True(BrandingKeyFormat.TryRead(IssuedKey, new BrandingSigningKeys([PublicKey]).Keys, out var payload, out var error), error);
        Assert.Equal("3f9c0a1b2d4e", payload!.Id);
        Assert.Equal("Example Ltd", payload.Licensee);
        Assert.Equal(new DateOnly(2026, 12, 28), payload.IssuedOn);
        Assert.Null(payload.ExpiresOn);
        Assert.True(BrandingKeyFormat.Covers(payload, "chat.example.com"));
        Assert.True(BrandingKeyFormat.Covers(payload, "support.example.com"));
        Assert.False(BrandingKeyFormat.Covers(payload, "example.org"));
    }

    /// <summary>The build trusts only Audorix, and goes on trusting the signing key used since 2026-12-07.</summary>
    [Fact]
    public void The_first_Audorix_signing_key_stays_trusted()
    {
        const string first = "7599F1FF68BD64B0EDB568BFE87D63A6A4ACE82B8F91FFCAA0EA1508A8AE49FB";
        var fingerprints = BrandingSigningKeys.AudorixPublicKeys.Select(k => Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(k))));

        Assert.Contains(first, fingerprints);
        Assert.False(BrandingKeyFormat.TryRead(IssuedKey, new BrandingSigningKeys().Keys, out _, out var error));
        Assert.Equal(BrandingKeyFormat.SignatureInvalid, error);
    }

    /// <summary>The setting where installations saved their key.</summary>
    [Fact]
    public void The_setting_keeps_its_name() => Assert.Equal("Branding:RemovalKey", BrandingLicense.SettingKey);
}
