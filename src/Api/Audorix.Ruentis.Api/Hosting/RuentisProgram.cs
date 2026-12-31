using Audorix.Ruentis.Api.KeyProtection;
using Audorix.Ruentis.Api.Setup;

namespace Audorix.Ruentis.Api.Hosting;

/// <summary>
/// Chooses the host for this process. Until <c>Setup:Completed</c> is true (written by the setup
/// wizard into the settings file) the API runs the setup host; after a successful setup it
/// restarts in-process into the normal host, which reads the new settings file. Operator
/// commands (<c>migrate</c>, <c>grant-role</c>, <c>verify-restore</c> and others) always use the normal host and its validation.
/// </summary>
internal static class RuentisProgram
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], KeyCommands.Create, StringComparison.OrdinalIgnoreCase))
        {
            return await KeyCommands.CreateAsync(args).ConfigureAwait(false); // Needs no configuration.
        }

        var afterSetup = false;
        while (true)
        {
            var builder = WebApplication.CreateBuilder(args);
            builder.AddRuentisSettingsFile();
            builder.AddDatabaseConnectionSecretFile();
            builder.AddDefaultDatabase();
            builder.AddRuentisLogging();

            if (args.Length > 0 && string.Equals(args[0], "migrate", StringComparison.OrdinalIgnoreCase)
                && RuentisSettingsFile.IsDatabaseChosenLater(builder.Configuration))
            {
                await Console.Out.WriteLineAsync("Nothing to migrate yet: the database is chosen in the setup wizard.").ConfigureAwait(false);
                return 0;
            }

            if (RuentisSettingsFile.IsSetupRequired(builder.Configuration) && !RuentisHost.IsCommand(args))
            {
                builder.AddRuentisSetupMode();
                var setupApp = builder.Build();
                setupApp.UseRuentisSetupMode();
                var (restart, exitCode) = await SetupMode.RunAsync(setupApp).ConfigureAwait(false);
                if (restart)
                {
                    afterSetup = true;
                    continue;
                }

                return exitCode;
            }

            builder.AddRuentisApi();
            var app = builder.Build();
            app.UseRuentisApi();
            return await RuentisHost.RunAsync(app, args, afterSetup).ConfigureAwait(false);
        }
    }
}
