using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FrontDesk.Api.Data;

// For `dotnet ef migrations add`: builds each context without starting the
// app. Adding a migration only reads the model, so these never connect.
//
//   dotnet ef migrations add <Name> --project src/FrontDesk.Api --context SqliteFrontDeskDb --output-dir Data/Migrations/Sqlite
//   dotnet ef migrations add <Name> --project src/FrontDesk.Api --context PostgresFrontDeskDb --output-dir Data/Migrations/Postgres

public sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SqliteFrontDeskDb>
{
    public SqliteFrontDeskDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteFrontDeskDb>().UseSqlite("Data Source=design-time.db").Options);
}

public sealed class PostgresDesignTimeFactory : IDesignTimeDbContextFactory<PostgresFrontDeskDb>
{
    public PostgresFrontDeskDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresFrontDeskDb>().UseNpgsql("Host=localhost;Database=frontdesk").Options);
}
