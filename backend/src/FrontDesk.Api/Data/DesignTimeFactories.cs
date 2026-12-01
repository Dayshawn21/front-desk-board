using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FrontDesk.Api.Data;

// How the EF Core tools (`dotnet ef …`) build each context. The tools use
// these instead of starting the app, so they read the same settings the app
// does: appsettings.json, appsettings.{ASPNETCORE_ENVIRONMENT}.json, and
// environment variables (ConnectionStrings__FrontDesk). A `--connection`
// argument to the tools overrides them.
//
// Adding a migration only reads the model and never connects. Anything that
// does connect gets the app's configured database, never a guess: with no
// PostgreSQL connection configured, it fails with what to set.

public sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SqliteFrontDeskDb>
{
    public SqliteFrontDeskDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteFrontDeskDb>()
            .UseSqlite(DesignTimeSettings.Connection("Sqlite") ?? "Data Source=frontdesk.db")
            .Options);
}

public sealed class PostgresDesignTimeFactory : IDesignTimeDbContextFactory<PostgresFrontDeskDb>
{
    // Not a real host: connecting with it fails, naming what to set.
    private const string NotConfigured = "Host=set-ConnectionStrings__FrontDesk-or-pass---connection";

    public PostgresFrontDeskDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresFrontDeskDb>()
            .UseNpgsql(DesignTimeSettings.Connection("Postgres") ?? NotConfigured)
            .Options);
}

internal static class DesignTimeSettings
{
    // The app's ConnectionStrings:FrontDesk, if the app's settings are for
    // this provider (Database:Provider). appsettings.json's SQLite file is
    // no use to the PostgreSQL context, and the other way round.
    public static string? Connection(string provider)
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";
        var config = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory()) // the tools run in the project folder, like `dotnet run`
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var configured = config["Database:Provider"] ?? "Sqlite";
        return configured.Equals(provider, StringComparison.OrdinalIgnoreCase)
            ? config.GetConnectionString("FrontDesk")
            : null;
    }
}
