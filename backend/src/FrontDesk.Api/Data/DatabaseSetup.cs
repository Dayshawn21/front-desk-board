using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Data;

public static class DatabaseSetup
{
    // Applies any migrations the database doesn't have yet, creating the
    // database if it doesn't exist.
    //
    // A database the API made before it used migrations (with EnsureCreated)
    // has the tables but no migration history, so migrating it would fail on
    // "table already exists". Say what to do instead.
    public static void Migrate(FrontDeskDb db)
    {
        if (db.Database.CanConnect() && !db.Database.GetAppliedMigrations().Any() && HasTables(db))
        {
            throw new InvalidOperationException(
                "This database was created before the API used EF Core migrations, so it can't be " +
                "upgraded. It only holds demo data: delete it (locally, the frontdesk.db file) or drop " +
                "and recreate it, and the API will build it again from the migrations.");
        }
        db.Database.Migrate();
    }

    private static bool HasTables(FrontDeskDb db)
    {
        try
        {
            _ = db.Practices.Any();
            return true;
        }
        catch (DbException)
        {
            return false; // no Practices table: an empty database
        }
    }
}
