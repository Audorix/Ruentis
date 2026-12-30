using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Infrastructure.Persistence;

namespace Audorix.Ruentis.UnitTests;

public sealed class AuthHelperTests
{
    [Theory]
    [InlineData("/account", "/account")]
    [InlineData("/account?tab=sessions", "/account?tab=sessions")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/ok\r\nSet-Cookie: x", "/")]
    [InlineData("account", "/")]
    public void Return_urls_are_restricted_to_local_paths(string? input, string expected) =>
        Assert.Equal(expected, LocalReturnUrl.Normalize(input));

    [Theory]
    [InlineData("/account?tab=security", "https://chat.test/account?tab=security")]
    [InlineData("/https://evil.example/x", "https://chat.test/")]
    [InlineData("/https:evil.example", "https://chat.test/evil.example")]
    [InlineData("/javascript:alert(1)", "https://chat.test/")]
    [InlineData("/https://chat.test@evil.example/", "https://chat.test/")]
    [InlineData("/http://chat.test/account", "https://chat.test/")]
    public void After_signing_in_the_browser_stays_on_this_installation(string input, string expected) =>
        Assert.Equal(expected, LocalReturnUrl.Resolve(new Uri("https://chat.test/"), input));

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:bbbb::9", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    [InlineData(null, null)]
    public void Limits_count_an_IPv6_network_as_one(string? address, string? expected) =>
        Assert.Equal(expected, ClientAddress.Key(address));

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36 Edg/140.0", "Edge on Windows")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0", "Firefox on Linux")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "Safari on iOS")]
    [InlineData("KnockTwice (Android)", "Ruentis app on Android")]
    [InlineData("Ruentis (Android)", "Ruentis app on Android")]
    [InlineData("KnockTwice (iPhone)", "Ruentis app on iOS")]
    [InlineData(null, "Unknown browser")]
    public void Client_description_is_coarse(string? userAgent, string expected) =>
        Assert.Equal(expected, ClientDescription.FromUserAgent(userAgent));

    [Theory]
    [InlineData("AspNetUsers", "asp_net_users")]
    [InlineData("NormalizedEmail", "normalized_email")]
    [InlineData("PK_AspNetUserRoles", "pk_asp_net_user_roles")]
    [InlineData("default_language", "default_language")]
    [InlineData("UserNameIndex", "user_name_index")]
    public void Database_names_are_snake_case(string input, string expected) =>
        Assert.Equal(expected, RuentisDbContext.ToSnakeCase(input));

    [Fact]
    public void Emailed_tokens_round_trip_through_url_safe_encoding()
    {
        const string token = "CfDJ8+abc/def==";
        var encoded = AccountService.EncodeToken(token);

        Assert.DoesNotContain('+', encoded);
        Assert.DoesNotContain('/', encoded);
        Assert.Equal(token, AccountService.DecodeToken(encoded));
        Assert.Null(AccountService.DecodeToken("not base64 !!"));
    }

    [Fact]
    public void Public_url_settings_build_escaped_links_and_reject_unsafe_values()
    {
        var settings = new PublicUrlSettings { PublicBaseUrl = "https://chat.example.org/app" };

        Assert.Empty(settings.Validate());
        Assert.Equal("https://chat.example.org/app/reset-password?user=1&token=a%2Bb", settings.Link("reset-password", ("user", "1"), ("token", "a+b")).AbsoluteUri);
        Assert.NotEmpty(new PublicUrlSettings { PublicBaseUrl = "" }.Validate());
        Assert.NotEmpty(new PublicUrlSettings { PublicBaseUrl = "javascript:alert(1)" }.Validate());
        Assert.NotEmpty(new PublicUrlSettings { PublicBaseUrl = "https://chat.example.org/?x=1" }.Validate());
    }
}
