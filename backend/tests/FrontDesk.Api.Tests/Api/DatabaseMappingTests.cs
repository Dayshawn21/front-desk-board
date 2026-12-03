using FrontDesk.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FrontDesk.Api.Tests.Api;

// The PostgreSQL column types, checked from the EF model itself, so a
// mapping mistake shows up even on a laptop with no PostgreSQL.
public class DatabaseMappingTests
{
    private static FrontDeskDb PostgresModel() => new PostgresFrontDeskDb(new DbContextOptionsBuilder<PostgresFrontDeskDb>()
        .UseNpgsql("Host=unused;Database=unused") // never connects: only builds the model
        .Options);

    [Theory]
    [InlineData("Start")]
    [InlineData("End")]
    public void Visit_times_are_timestamp_without_time_zone_on_postgres(string property)
    {
        using var db = PostgresModel();
        var column = db.Model.FindEntityType(typeof(FrontDesk.Api.Domain.Appointment))!.FindProperty(property)!;
        Assert.Equal("timestamp without time zone", column.GetColumnType());
    }

    // A date only, never a timestamp: there's no time zone to shift a
    // birthday by a day (docs/specs/patient-dob.md).
    [Fact]
    public void A_date_of_birth_is_a_date_on_postgres()
    {
        using var db = PostgresModel();
        var column = db.Model.FindEntityType(typeof(FrontDesk.Api.Domain.Patient))!.FindProperty("DateOfBirth")!;
        Assert.Equal("date", column.GetColumnType());
        Assert.True(column.IsNullable);
    }

    [Fact]
    public void The_app_starts_and_seeds_whichever_database_the_tests_use()
    {
        using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();

        Assert.Equal(ApiFactory.UsesPostgres ? "Npgsql.EntityFrameworkCore.PostgreSQL" : "Microsoft.EntityFrameworkCore.Sqlite",
            db.Database.ProviderName);
        Assert.Equal(20, db.Appointments.Count());
        Assert.Equal(Seed.At("09:00"), db.Appointments.Single(a => a.Id == "a-02").Start);
    }
}
