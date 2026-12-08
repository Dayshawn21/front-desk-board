using Microsoft.EntityFrameworkCore.Migrations;

namespace FrontDesk.Api.Data.Migrations;

// The seed patients' dates of birth, as the PatientDateOfBirth migrations
// fill them in on a database that already has the seed (an upgraded laptop or
// RDS demo), so it doesn't show "DOB not on file" until someone resets it.
// Frozen here rather than read from Seed.cs, so a later change to the seed
// can't change what this migration did. Same dates as Seed.cs and
// src/mocks/seed.ts; PatientDobTests checks they agree.
//
// Only these ids, and only where the date is still empty: a patient who signed
// themselves up has no known date of birth and stays blank (null).
// One SQL for both providers: SQLite keeps DateOnly as TEXT "YYYY-MM-DD", and
// PostgreSQL reads the same literal into a `date` column.
internal static class SeedDatesOfBirth
{
    private static readonly (string Id, string Dob)[] Dates =
    [
        ("p-ana", "1988-03-14"),
        ("p-marcus", "1975-08-02"),
        ("p-grace", "1992-11-17"),
        ("p-owen", "1969-01-30"),
        ("p-priya", "1990-06-21"),
        ("p-jon", "1984-12-05"),
        ("p-lena", "2015-04-09"),
        ("p-sam", "1958-09-12"),
        ("p-tomas", "1979-02-28"),
        ("p-nia", "2001-07-19"),
        ("p-ravi", "1966-10-03"),
        ("p-jade", "1996-05-25"),
        ("p-elena", "1983-11-18"),
        ("p-dev", "1972-03-08"),
        ("p-marta", "1950-12-31"),
        ("p-hana", "1987-09-29"),
        ("p-luis", "1961-06-14"),
        ("p-beth", "2008-02-29"),
        ("p-kofi", "1993-01-11"),
        ("p-iris", "1999-08-08"),
    ];

    public static void Backfill(MigrationBuilder migrationBuilder)
    {
        foreach (var (id, dob) in Dates)
        {
            migrationBuilder.Sql(
                $"UPDATE \"Patients\" SET \"DateOfBirth\" = '{dob}' WHERE \"Id\" = '{id}' AND \"DateOfBirth\" IS NULL;");
        }
    }
}
