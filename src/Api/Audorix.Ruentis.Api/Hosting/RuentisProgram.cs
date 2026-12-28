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
        while (true)
        {
            var builder = WebApplication.CreateBuilder(args);
            builder.AddRuentisSettingsFile();
            builder.AddDatabaseConnectionSecretFile();
            builder.AddRuentisLogging();

            if (RuentisSettingsFile.IsSetupRequired(builder.Configuration) && !RuentisHost.IsCommand(args))
            {
                builder.AddRuentisSetupMode();
                var setupApp = builder.Build();
                setupApp.UseRuentisSetupMode();
                var (restart, exitCode) = await SetupMode.RunAsync(setupApp).ConfigureAwait(false);
                if (restart)
                {
                    continue;
                }

                return exitCode;
            }

            builder.AddRuentisApi();
            var app = builder.Build();
            app.UseRuentisApi();
            return await RuentisHost.RunAsync(app, args).ConfigureAwait(false);
        }
    }
}
