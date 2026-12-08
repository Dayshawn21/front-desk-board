using Microsoft.EntityFrameworkCore.Migrations;

namespace FrontDesk.Api.Data.Migrations;

// The seed patients' balances from earlier visits (made up), for the
// PatientPriorBalance migrations. Adding the column gives every row 0, so
// a database from before it would show no "Balance due" until a demo reset.
// This fills in the seed patients by id. Patients who signed themselves up
// aren't listed, so they stay at 0.
//
// The amounts are written here rather than read from Seed.cs, so a later
// change to the seed can't change what this migration did. They match
// Seed.cs and src/mocks/seed.ts today. The SQL is the same on SQLite and
// PostgreSQL (quoted names, integer values), and only touches a row still
// at 0, so it never overwrites a real balance.
internal static class SeedPriorBalances
{
    private static readonly (string PatientId, int Cents)[] Balances =
    [
        ("p-owen", 8_500),
        ("p-sam", 4_250),
        ("p-jade", 12_000),
        ("p-iris", 6_000),
    ];

    public static void Fill(MigrationBuilder migrationBuilder)
    {
        foreach (var (patientId, cents) in Balances)
        {
            migrationBuilder.Sql(
                $"UPDATE \"Patients\" SET \"PriorBalanceCents\" = {cents} " +
                $"WHERE \"Id\" = '{patientId}' AND \"PriorBalanceCents\" = 0;");
        }
    }
}
