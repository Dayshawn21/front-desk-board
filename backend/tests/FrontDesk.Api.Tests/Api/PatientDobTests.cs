using System.Net;
using System.Text.Json;
using FrontDesk.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FrontDesk.Api.Tests.Api;

// Each patient has a date of birth (docs/specs/patient-dob.md). It travels
// as "YYYY-MM-DD", or null when it isn't on file.
public sealed class PatientDobTests : IDisposable
{
    private readonly ApiFactory _factory = Patients.Factory();

    public void Dispose() => _factory.Dispose();

    // The same table as src/mocks/seed.test.ts, so the mock and the API agree.
    public static TheoryData<string, string, string> SeedDobs => new()
    {
        { "maple", "p-ana", "1988-03-14" },
        { "maple", "p-marcus", "1975-08-02" },
        { "maple", "p-grace", "1992-11-17" },
        { "maple", "p-owen", "1969-01-30" },
        { "maple", "p-priya", "1990-06-21" },
        { "maple", "p-jon", "1984-12-05" },
        { "maple", "p-lena", "2015-04-09" },
        { "maple", "p-sam", "1958-09-12" },
        { "maple", "p-tomas", "1979-02-28" },
        { "maple", "p-nia", "2001-07-19" },
        { "maple", "p-ravi", "1966-10-03" },
        { "maple", "p-jade", "1996-05-25" },
        { "maple", "p-elena", "1983-11-18" },
        { "maple", "p-dev", "1972-03-08" },
        { "maple", "p-marta", "1950-12-31" },
        { "riverbend", "p-hana", "1987-09-29" },
        { "riverbend", "p-luis", "1961-06-14" },
        { "riverbend", "p-beth", "2008-02-29" },
        { "riverbend", "p-kofi", "1993-01-11" },
        { "riverbend", "p-iris", "1999-08-08" },
    };

    private async Task<JsonElement[]> SchedulePatients(string practiceId)
    {
        var response = await _factory.As("u-theo").GetAsync($"/api/practices/{practiceId}/schedule?date=2026-11-17");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Json()).GetProperty("patients").EnumerateArray().ToArray();
    }

    // ── Seed and schedule (1, 7) ──

    [Theory]
    [MemberData(nameof(SeedDobs))]
    public async Task The_schedule_returns_each_seed_patients_date_of_birth(string practiceId, string patientId, string dob)
    {
        var patient = (await SchedulePatients(practiceId)).Single(p => p.GetProperty("id").GetString() == patientId);
        Assert.Equal(dob, patient.GetProperty("dateOfBirth").GetString());
    }

    [Fact]
    public async Task Every_seed_patient_has_one()
    {
        var all = (await SchedulePatients("maple")).Concat(await SchedulePatients("riverbend")).ToArray();
        Assert.Equal(SeedDobs.Count(), all.Length);
        Assert.All(all, p => Assert.Equal(JsonValueKind.String, p.GetProperty("dateOfBirth").ValueKind));
    }

    [Fact]
    public async Task A_patient_from_before_dates_of_birth_reads_as_null()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();
            // Raw SQL, like a row the migration left empty.
            db.Database.ExecuteSqlRaw("UPDATE \"Patients\" SET \"DateOfBirth\" = NULL WHERE \"Id\" = 'p-jon'");
        }

        var jon = (await SchedulePatients("maple")).Single(p => p.GetProperty("id").GetString() == "p-jon");
        Assert.Equal(JsonValueKind.Null, jon.GetProperty("dateOfBirth").ValueKind);
    }

    // ── Upgrading a demo database (review on PR #40) ──
    // A database from before dates of birth: migrated and seeded, then the
    // date-of-birth migration taken back off (which drops the column), then
    // migrated again, as an upgraded laptop or RDS database would be. Runs on
    // whichever provider the tests use, so CI covers SQLite and PostgreSQL.

    private string UpgradeFromBeforeDatesOfBirth()
    {
        // A patient who signed themselves up before dates of birth were asked.
        var token = _factory.SignUp("before.dob@example.com").GetAwaiter().GetResult();
        Assert.NotEmpty(token);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();
        var signedUp = db.Patients.AsNoTracking().Single(p => p.LastName == "Quinn").Id;

        var migrations = db.Database.GetMigrations().ToList();
        var dob = migrations.FindIndex(m => m.EndsWith("_PatientDateOfBirth", StringComparison.Ordinal));
        Assert.True(dob > 0, "No PatientDateOfBirth migration for this provider.");
        var migrator = db.GetService<IMigrator>();
        migrator.Migrate(migrations[dob - 1]); // before dates of birth: no column
        migrator.Migrate(); // the upgrade
        return signedUp;
    }

    [Theory]
    [MemberData(nameof(SeedDobs))]
    public async Task An_upgraded_database_gets_the_seed_patients_dates_of_birth(string practiceId, string patientId, string dob)
    {
        UpgradeFromBeforeDatesOfBirth();

        var patient = (await SchedulePatients(practiceId)).Single(p => p.GetProperty("id").GetString() == patientId);
        Assert.Equal(dob, patient.GetProperty("dateOfBirth").GetString());
    }

    [Fact]
    public async Task An_upgraded_database_leaves_a_signed_up_patient_blank()
    {
        var signedUp = UpgradeFromBeforeDatesOfBirth();

        var patient = (await SchedulePatients("maple")).Single(p => p.GetProperty("id").GetString() == signedUp);
        Assert.Equal(JsonValueKind.Null, patient.GetProperty("dateOfBirth").ValueKind);
    }

    // ── Sign up (5) ──

    [Fact]
    public async Task Sign_up_saves_the_date_of_birth()
    {
        var token = await _factory.SignUp("avery.quinn@example.com");

        var me = await (await _factory.Client(token).GetAsync("/api/patient/me?date=2026-11-17")).Json();
        Assert.Equal("1991-04-23", me.GetProperty("patient").GetProperty("dateOfBirth").GetString());
        var avery = (await SchedulePatients("maple")).Single(p => p.GetProperty("lastName").GetString() == "Quinn");
        Assert.Equal("1991-04-23", avery.GetProperty("dateOfBirth").GetString());
    }

    [Theory]
    [InlineData(null)] // missing
    [InlineData("")]
    [InlineData("2026-02-30")] // no such day
    [InlineData("1988-3-14")] // not YYYY-MM-DD
    [InlineData("03/14/1988")]
    [InlineData("2026-11-18")] // after the demo's today
    [InlineData("1906-11-16")] // over 120
    public async Task A_bad_date_of_birth_is_400_with_the_mocks_message(string? dateOfBirth)
    {
        var response = await _factory.SignUpResponse(new
        {
            practiceId = "maple",
            firstName = "Avery",
            lastName = "Quinn",
            email = "dob@example.com",
            phone = "555-0199",
            dateOfBirth,
            password = "new-password-1",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Enter your date of birth.", await response.Detail());
        Assert.DoesNotContain(_factory.Column("PatientAccounts", "Email"), e => e == "dob@example.com");
    }

    [Theory]
    [InlineData("2026-11-17")] // born today
    [InlineData("1906-11-17")] // 120 today
    public async Task The_edges_of_the_range_are_allowed(string dateOfBirth)
    {
        var response = await _factory.SignUpResponse(new
        {
            practiceId = "maple",
            firstName = "Avery",
            lastName = "Quinn",
            email = $"edge-{dateOfBirth}@example.com",
            phone = "555-0199",
            dateOfBirth,
            password = "new-password-1",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ── My details (6) ──

    [Fact]
    public async Task A_signed_in_patient_sees_their_own_date_of_birth()
    {
        var owen = _factory.Client(await _factory.SignIn(Patients.Owen));

        var me = await (await owen.GetAsync("/api/patient/me?date=2026-11-17")).Json();
        Assert.Equal("1969-01-30", me.GetProperty("patient").GetProperty("dateOfBirth").GetString());
    }
}
