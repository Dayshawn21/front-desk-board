using FrontDesk.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FrontDesk.Api.Tests.Api;

// The database is built from EF Core migrations, one set per provider.
public class MigrationTests
{
    // A change to the model (an entity, a column, an index) needs a new
    // migration for BOTH providers. This fails until it has one, with the
    // commands to run (see backend/README.md).
    [Fact]
    public void The_sqlite_migrations_match_the_model()
    {
        using var db = new SqliteFrontDeskDb(new DbContextOptionsBuilder<SqliteFrontDeskDb>()
            .UseSqlite("Data Source=unused.db").Options); // never opened
        Assert.False(db.Database.HasPendingModelChanges(), "Add a migration: see backend/README.md, \"Changing the tables\".");
    }

    [Fact]
    public void The_postgres_migrations_match_the_model()
    {
        using var db = new PostgresFrontDeskDb(new DbContextOptionsBuilder<PostgresFrontDeskDb>()
            .UseNpgsql("Host=unused;Database=unused").Options); // never connects
        Assert.False(db.Database.HasPendingModelChanges(), "Add a migration: see backend/README.md, \"Changing the tables\".");
    }

    [Fact]
    public void Each_provider_has_its_own_migrations()
    {
        using var sqlite = new SqliteFrontDeskDb(new DbContextOptionsBuilder<SqliteFrontDeskDb>()
            .UseSqlite("Data Source=unused.db").Options);
        using var postgres = new PostgresFrontDeskDb(new DbContextOptionsBuilder<PostgresFrontDeskDb>()
            .UseNpgsql("Host=unused;Database=unused").Options);

        Assert.NotEmpty(sqlite.Database.GetMigrations());
        Assert.NotEmpty(postgres.Database.GetMigrations());
        Assert.Empty(sqlite.Database.GetMigrations().Intersect(postgres.Database.GetMigrations()));
    }

    // Runs on whichever database the tests use (SQLite, or PostgreSQL in CI).
    [Fact]
    public void Startup_applies_every_migration()
    {
        using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();

        Assert.Equal(db.Database.GetMigrations(), db.Database.GetAppliedMigrations());
        Assert.False(db.Database.GetPendingMigrations().Any());
    }

    [Fact]
    public void Starting_again_on_a_migrated_database_changes_nothing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"frontdesk-migrate-{Guid.NewGuid():N}.db");
        var settings = SqliteAt(path);
        try
        {
            using (var first = new ApiFactory(settings)) _ = first.Services; // migrate and seed
            using var second = new ApiFactory(settings);
            using var scope = second.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();

            Assert.Equal(db.Database.GetMigrations(), db.Database.GetAppliedMigrations());
            Assert.Equal(20, db.Appointments.Count()); // seeded once, not twice
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_database_made_before_migrations_is_refused_with_what_to_do()
    {
        var path = Path.Combine(Path.GetTempPath(), $"frontdesk-legacy-{Guid.NewGuid():N}.db");
        try
        {
            // What the API used to do: tables straight from the model, no history.
            using (var legacy = new SqliteFrontDeskDb(new DbContextOptionsBuilder<SqliteFrontDeskDb>()
                       .UseSqlite($"Data Source={path};Pooling=False").Options))
            {
                legacy.Database.EnsureCreated();
            }

            using var factory = new ApiFactory(SqliteAt(path));
            var error = Assert.ThrowsAny<Exception>(() => factory.Services);
            var reason = error as InvalidOperationException ?? error.InnerException as InvalidOperationException;
            Assert.NotNull(reason);
            Assert.Contains("before the API used EF Core migrations", reason.Message);
            Assert.Contains("frontdesk.db", reason.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Dictionary<string, string> SqliteAt(string path) => new()
    {
        ["Database:Provider"] = "Sqlite",
        ["ConnectionStrings:FrontDesk"] = $"Data Source={path};Pooling=False",
    };
}
