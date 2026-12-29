using System.Diagnostics;
using Audorix.Ruentis.IntegrationTests.Support;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>
/// Runs the real API executable as an operator would, verifying exit codes and console output.
/// </summary>
public sealed class CommandLineTests
{
    private const string Secret = "Cli-Secret-Pa55";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("MySql", "Database:Provider 'MySql' is not supported. Supported values: Sqlite, PostgreSql.")]
    [InlineData("", "Database:Provider is required. Supported values: Sqlite, PostgreSql.")]
    public async Task Invalid_provider_exits_with_configuration_error_and_no_secret_in_output(string provider, string expected)
    {
        foreach (var args in new[] { Array.Empty<string>(), ["migrate"] })
        {
            var (exitCode, output) = await RunApiAsync(args, new()
            {
                ["Database__Provider"] = provider,
                ["Database__ConnectionString"] = "Host=db;Database=chatx;Password=" + Secret,
            });

            Assert.Equal(2, exitCode);
            Assert.Contains(expected, output, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, output, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Sqlite")]
    [InlineData("PostgreSql")]
    public async Task Migrate_command_is_repeatable(string provider)
    {
        await using var database = await TestDatabase.CreateAsync(provider);
        var environment = new Dictionary<string, string?>
        {
            ["Database__Provider"] = provider,
            ["Database__ConnectionString"] = database.ConnectionString,
        };

        var first = await RunApiAsync(["migrate"], environment);
        var second = await RunApiAsync(["migrate"], environment);

        Assert.True(first.ExitCode == 0, first.Output);
        Assert.Contains("installation initialized", first.Output, StringComparison.Ordinal);
        Assert.True(second.ExitCode == 0, second.Output);
        Assert.Contains("0 migration(s) applied; installation unchanged", second.Output, StringComparison.Ordinal);
    }

    /// <summary>Services and backup scripts from before 2.0 start Audorix.ChatX.Api.dll. That works until 3.0 (Phase 153).</summary>
    [Fact]
    public async Task The_former_file_name_starts_the_same_server()
    {
        await using var database = await TestDatabase.CreateAsync("Sqlite");
        var former = FormerAssembly();
        var environment = new Dictionary<string, string?> { ["Database__Provider"] = "Sqlite", ["Database__ConnectionString"] = database.ConnectionString };

        var migrated = await RunApiAsync(["migrate"], environment, apiAssembly: former);
        var again = await RunApiAsync(["migrate"], environment);
        var wrong = await RunApiAsync(["migrate"], new() { ["Database__Provider"] = "MySql", ["Database__ConnectionString"] = "x" }, apiAssembly: former);

        Assert.True(migrated.ExitCode == 0, migrated.Output);
        Assert.Contains("installation initialized", migrated.Output, StringComparison.Ordinal);
        Assert.Contains("0 migration(s) applied; installation unchanged", again.Output, StringComparison.Ordinal);
        Assert.Equal(2, wrong.ExitCode);
    }

    private static string FormerAssembly()
    {
        // The test folder has a copy of the server only, so this runs from the server's own output folder.
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!;
        return Path.Combine(root.FullName, "src", "Api", "Audorix.Ruentis.Api", "bin", output.Parent.Name, output.Name, "Audorix.ChatX.Api.dll");
    }

    [Fact]
    public async Task Migrate_waits_for_the_wizard_and_finds_the_database_of_a_former_quick_start()
    {
        var directory = Directory.CreateTempSubdirectory("chatx-tests-").FullName;
        try
        {
            var file = Path.Combine(directory, "chatx.db");
            var chosen = Path.Combine(directory, "chosen.db");
            var settings = Path.Combine(directory, "settings.json");
            Task<(int ExitCode, string Output)> Migrate(bool completed) => RunApiAsync(["migrate"], new()
            {
                ["Setup__Completed"] = completed ? "true" : "false",
                ["Setup__SettingsPath"] = settings,
                ["Setup__DefaultSqlitePath"] = file,
            });

            var before = await Migrate(completed: false);
            Assert.True(before.ExitCode == 0, before.Output);
            Assert.Contains("chosen in the setup wizard", before.Output, StringComparison.Ordinal);
            Assert.False(File.Exists(file));

            // A database chosen in the wizard counts, not the default file.
            await File.WriteAllTextAsync(settings, System.Text.Json.JsonSerializer.Serialize(new
            {
                Database = new { Provider = "Sqlite", ConnectionString = "Data Source=" + chosen },
            }), Ct);
            var other = await Migrate(completed: true);
            Assert.True(other.ExitCode == 0, other.Output);
            Assert.True(File.Exists(chosen));
            Assert.False(File.Exists(file));

            // Until 1.2.1 the database came from environment variables, so the settings file does not name it.
            await File.WriteAllTextAsync(settings, "{}", Ct);
            var former = await Migrate(completed: true);
            Assert.True(former.ExitCode == 0, former.Output);
            Assert.True(File.Exists(file));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Without_completed_setup_the_host_starts_in_setup_mode_and_logs_a_setup_code()
    {
        var directory = Path.Combine(Path.GetTempPath(), "chatx-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var (_, output) = await RunApiAsync(["--urls", "http://127.0.0.1:0"], new()
            {
                ["Setup__Completed"] = "false",
                ["Setup__SettingsPath"] = Path.Combine(directory, "settings.json"),
                ["Database__Provider"] = "",
                ["Database__ConnectionString"] = "",
            }, stopWhenOutputContains: ["The code is also saved to", "enter the setup code"]);

            // The log line, a banner on standard output, and a file next to the settings file.
            Assert.Matches(@"setup code:\s+([A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4})", output);
            var value = System.Text.RegularExpressions.Regex.Match(output, @"setup code:\s+([A-Z2-9-]{14})").Groups[1].Value;
            Assert.Contains($"setup code {value}", output, StringComparison.Ordinal);
            Assert.Equal(value, (await File.ReadAllTextAsync(Path.Combine(directory, "setup-code.txt"), Ct)).Trim());
            Assert.DoesNotContain("configuration is invalid", output, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    internal static async Task<(int ExitCode, string Output)> RunApiAsync(
        string[] args, Dictionary<string, string?> environment, string[]? stopWhenOutputContains = null, string? apiAssembly = null)
    {
        apiAssembly ??= typeof(Program).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(apiAssembly)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(apiAssembly);
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["Logging__Console__FormatterName"] = "simple";
        start.Environment["Setup__Completed"] = "true";
        foreach (var (key, value) in environment)
        {
            start.Environment[key] = value;
        }

        using var process = Process.Start(start)!;
        if (stopWhenOutputContains is not null)
        {
            // Long-running host: read until every expected text appeared, then stop the process.
            // The console logger writes from a background queue, so its lines can come after
            // text written directly to standard output.
            var collected = new System.Text.StringBuilder();
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            wait.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                while (await process.StandardOutput.ReadLineAsync(wait.Token) is { } line)
                {
                    collected.AppendLine(line);
                    var text = collected.ToString();
                    if (stopWhenOutputContains.All(expected => text.Contains(expected, StringComparison.Ordinal)))
                    {
                        break;
                    }
                }
            }
            finally
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }

            return (-1, collected.ToString());
        }

        var stdout = process.StandardOutput.ReadToEndAsync(Ct);
        var stderr = process.StandardError.ReadToEndAsync(Ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await stdout + await stderr);
    }
}
