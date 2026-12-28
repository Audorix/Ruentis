using Audorix.Ruentis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Audorix.Ruentis.Persistence.Sqlite;

/// <summary>
/// Used only by <c>dotnet ef</c> when this project is the startup project. It never opens
/// the database for <c>migrations add</c>, and does not need PostgreSQL to be available.
/// </summary>
internal sealed class SqliteDesignTimeDbContextFactory : IDesignTimeDbContextFactory<RuentisDbContext>
{
    public RuentisDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("RUENTIS_DESIGN_SQLITE")
            ?? "Data Source=chatx-design-time.db";
        var builder = new DbContextOptionsBuilder<RuentisDbContext>();
        new SqliteDatabaseProvider(Directory.GetCurrentDirectory()).Configure(builder, connectionString);
        return new RuentisDbContext(builder.Options);
    }
}
