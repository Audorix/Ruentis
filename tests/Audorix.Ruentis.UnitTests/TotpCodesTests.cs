using System.Text;
using Audorix.Ruentis.Application.Identity;

namespace Audorix.Ruentis.UnitTests;

public sealed class TotpCodesTests
{
    private static readonly byte[] Key = Encoding.ASCII.GetBytes("12345678901234567890");

    /// <summary>The last six digits of the test values in RFC 6238, appendix B (SHA-1).</summary>
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void Codes_match_the_standard(long seconds, string expected) =>
        Assert.Equal(expected, TotpCodes.Compute(Key, DateTimeOffset.FromUnixTimeSeconds(seconds)));

    [Theory]
    [InlineData(-60, false)]
    [InlineData(-30, true)]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(60, false)]
    public void A_clock_may_differ_by_one_step(int offset, bool accepted)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.Equal(accepted ? (1_800_000_000 + offset) / 30 : null, TotpCodes.FindStep(Key, TotpCodes.Compute(Key, now.AddSeconds(offset)), now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("28708")]
    [InlineData("\u0662\u0668\u0667\u0660\u0668\u0662")]
    public void Anything_else_is_refused(string code) => Assert.Null(TotpCodes.FindStep(Key, code, DateTimeOffset.FromUnixTimeSeconds(59)));

    [Theory]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foobar", "MZXW6YTBOI")]
    [InlineData("12345678901234567890", "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ")]
    public void The_key_is_written_in_base32(string text, string expected) => Assert.Equal(expected, TotpCodes.ToBase32(Encoding.ASCII.GetBytes(text)));
}
