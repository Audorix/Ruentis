using System.Text.RegularExpressions;

namespace Audorix.Ruentis.ArchitectureTests;

/// <summary>
/// Former names that are keys to stored data or are known outside. A later clean-up must not rename them: saved secrets
/// could no longer be read, people would be signed out, or verified domains would stop matching (Phase 153).
/// </summary>
public sealed class FormerNameTests
{
    [Theory]
    // What protects saved secrets. The text goes into the key.
    [InlineData("\"Audorix.ChatX\"")]
    [InlineData("\"Audorix.ChatX.WebPush.Vapid.v1\"")]
    [InlineData("\"Audorix.ChatX.Widgets.SigningSecret.v1\"")]
    [InlineData("\"Audorix.KnockTwice.Ai.v1\"")]
    [InlineData("\"Audorix.KnockTwice.Apple.RefreshToken.v1\"")]
    [InlineData("\"Audorix.KnockTwice.Drives.v1\"")]
    [InlineData("\"Audorix.KnockTwice.OrganizationSso.ClientSecret.v1\"")]
    [InlineData("\"Audorix.KnockTwice.Tickets.v1\"")]
    [InlineData("\"Audorix.KnockTwice.Webhooks.v1\"")]
    // Sign-ins, and website visitors.
    [InlineData("\"chatx.auth\"")]
    [InlineData("\"chatx:sid\"")]
    [InlineData("\"chatx:visitor\"")]
    [InlineData("\"{userId:N}@visitors.chatx.invalid\"")]
    // Known outside: DNS, email threads, tickets, exports, company drives.
    [InlineData("\"_knocktwice-verification.\"")]
    [InlineData("knocktwice-verification={row.VerificationToken}")]
    [InlineData("<chatx.{conversationId:N}")]
    [InlineData("knocktwice-{requestId:D}")]
    [InlineData("\"knocktwice.conversation-export\"")]
    [InlineData("KnockTwice-{Id:N}")]
    // Where an installation finds its data.
    [InlineData("\"App_Data/chatx.db\"")]
    [InlineData("\"App_Data/chatx.settings.json\"")]
    [InlineData("\"chatx-messages\"")]
    [InlineData("\"knocktwice-support\"")]
    public void Names_that_lead_to_stored_data_stay(string text) =>
        Assert.True(Source.Value.Contains(text, StringComparison.Ordinal), $"{text} is a key to stored data and must not be renamed.");

    [Fact]
    public void The_former_name_protects_nothing_new()
    {
        string[] known =
        [
            "Audorix.ChatX.WebPush.Vapid.v1", "Audorix.ChatX.Widgets.SigningSecret.v1", "Audorix.KnockTwice.Ai.v1", "Audorix.KnockTwice.AppSignIn.v1",
            "Audorix.KnockTwice.Apple.RefreshToken.v1", "Audorix.KnockTwice.Drives.SignIn.v1", "Audorix.KnockTwice.Drives.v1",
            "Audorix.KnockTwice.OrganizationSso.ClientSecret.v1", "Audorix.KnockTwice.Tickets.v1", "Audorix.KnockTwice.Webhooks.v1",
        ];
        var used = Regex.Matches(Source.Value, "\"(Audorix\\.(?:ChatX|KnockTwice)\\.[A-Za-z.]+\\.v1)\"").Select(m => m.Groups[1].Value);
        Assert.Equal(known, used.Distinct().Order(StringComparer.Ordinal));
    }

    private static readonly Lazy<string> Source = new(() =>
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "Audorix.Ruentis.slnx"))) directory = directory.Parent;
        var separator = Path.DirectorySeparatorChar;
        return string.Join('\n', Directory.EnumerateFiles(Path.Combine(directory.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}Migrations{separator}", StringComparison.Ordinal) && !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal))
            .Select(File.ReadAllText));
    });
}
