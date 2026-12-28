using Audorix.Ruentis.Application;
using Audorix.Ruentis.Infrastructure;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Persistence.PostgreSql;
using Audorix.Ruentis.Persistence.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Audorix.Ruentis.IntegrationTests.Support;

/// <summary>
/// Builds the same Application + Infrastructure + provider registrations as the API host,
/// without HTTP. Each call is an independent "process" over the same database, which is
/// how the tests prove data survives reopening.
/// </summary>
internal static class RuentisServices
{
    public static ServiceProvider Build(string provider, string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = provider,
                ["Database:ConnectionString"] = connectionString,
                ["Localization:DefaultLanguage"] = "en",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddOptions<Application.Localization.LocalizationSettings>().BindConfiguration("Localization");
        services.AddRuentisApplication();
        services.AddRuentisInfrastructure();
        services.AddSingleton<IDatabaseProvider>(new SqliteDatabaseProvider(AppContext.BaseDirectory));
        services.AddSingleton<IDatabaseProvider, PostgreSqlDatabaseProvider>();
        // Account services (Identity, localization) are not registered in this persistence-only
        // container, so validation is limited to scopes; the API tests cover the full graph.
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }
}
