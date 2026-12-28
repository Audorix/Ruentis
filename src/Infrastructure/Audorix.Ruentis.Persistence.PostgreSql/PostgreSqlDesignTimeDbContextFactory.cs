using Audorix.Ruentis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Audorix.Ruentis.Persistence.PostgreSql;

/// <summary>
/// Used only by <c>dotnet ef</c> when this project is the startup project. <c>migrations add</c>
/// does not connect, so no PostgreSQL server (and no SQLite) is required to generate migrations.
/// The placeholder connection string contains no credentials.
/// </summary>
internal sealed class PostgreSqlDesignTimeDbContextFactory : IDesignTimeDbContextFactory<RuentisDbContext>
{
    public RuentisDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("RUENTIS_DESIGN_POSTGRES")
            ?? "Host=localhost;Database=chatx_design_time";
        var builder = new DbContextOptionsBuilder<RuentisDbContext>();
        new PostgreSqlDatabaseProvider().Configure(builder, connectionString);
        return new RuentisDbContext(builder.Options);
    }
}
