using System.Text.RegularExpressions;

namespace Audorix.KnockTwice.ArchitectureTests;

/// <summary>The license quotes the notice every page must show, so the apps and documents must show exactly that text.</summary>
public sealed partial class CopyrightNoticeTests
{
    private const string Notice = "Copyright 2026 Ruentis by audorix.com";

    [Theory]
    [InlineData("LICENSE")]
    [InlineData("README.md")]
    [InlineData("docs/branding-removal.md")]
    [InlineData("Directory.Build.props")]
    [InlineData("web/apps/chat-web/src/shared/CopyrightNotice.tsx")]
    [InlineData("web/apps/chat-web/src/i18n/locales/admin/en.json")]
    [InlineData("web/apps/chat-web/src/i18n/locales/admin/es.json")]
    [InlineData("mobile/src/components.tsx")]
    public void The_notice_is_the_same_everywhere(string file)
    {
        // Line breaks, and in the apps the link around the address, may split the sentence.
        var text = Spaces().Replace(Markup().Replace(File.ReadAllText(Path.Combine(Root(), file)), " "), " ");

        Assert.Contains(Notice, text, StringComparison.Ordinal);
        Assert.DoesNotContain("KnockTwice by", text, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\{' '\}|<(a|Text)\s[^\n]*>(?=\s*audorix\.com)")]
    private static partial Regex Markup();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LICENSE")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (LICENSE) not found.");
    }
}
