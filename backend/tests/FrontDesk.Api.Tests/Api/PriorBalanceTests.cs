using System.Net;
using System.Text.Json;
using FrontDesk.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FrontDesk.Api.Tests.Api;

// What a patient still owes from earlier visits, in cents (made up). The
// board's Morning Huddle shows it as "Balance due", so the API and the
// browser demo (src/mocks/seed.ts) must agree on the amounts (review on
// PR #41).
public sealed class PriorBalanceTests : IDisposable
{
    private readonly ApiFactory _factory = Patients.Factory();

    public void Dispose() => _factory.Dispose();

    // The same amounts as src/mocks/seed.ts. Everyone else owes nothing.
    public static TheoryData<string, string, int> SeedBalances => new()
    {
        { "maple", "p-owen", 8_500 },
        { "maple", "p-sam", 4_250 },
        { "maple", "p-jade", 12_000 },
        { "riverbend", "p-iris", 6_000 },
        { "maple", "p-ana", 0 },
        { "riverbend", "p-hana", 0 },
    };

    private async Task<JsonElement[]> SchedulePatients(string practiceId)
    {
        var response = await _factory.As("u-theo").GetAsync($"/api/practices/{practiceId}/schedule?date=2026-11-17");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Json()).GetProperty("patients").EnumerateArray().ToArray();
    }

    private static int Balance(JsonElement[] patients, string patientId) =>
        patients.Single(p => p.GetProperty("id").GetString() == patientId).GetProperty("priorBalanceCents").GetInt32();

    [Theory]
    [MemberData(nameof(SeedBalances))]
    public async Task The_schedule_returns_each_seed_patients_prior_balance(string practiceId, string patientId, int cents)
    {
        Assert.Equal(cents, Balance(await SchedulePatients(practiceId), patientId));
    }

    [Fact]
    public async Task A_signed_up_patient_owes_nothing()
    {
        await _factory.SignUp("new.balance@example.com");

        var patients = await SchedulePatients("maple");
        var signedUp = patients.Single(p => p.GetProperty("lastName").GetString() == "Quinn");
        Assert.Equal(0, signedUp.GetProperty("priorBalanceCents").GetInt32());
    }

    // ── Upgrading a demo database ──
    // A database from before prior balances: migrated and seeded, then the
    // balance migration taken back off (which drops the column), then
    // migrated again, as an upgraded laptop or RDS database would be. Runs on
    // whichever provider the tests use, so CI covers SQLite and PostgreSQL.

    private string UpgradeFromBeforePriorBalances()
    {
        _factory.SignUp("before.balance@example.com").GetAwaiter().GetResult();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();
        var signedUp = db.Patients.AsNoTracking().Single(p => p.LastName == "Quinn").Id;

        var migrations = db.Database.GetMigrations().ToList();
        var balance = migrations.FindIndex(m => m.EndsWith("_PatientPriorBalance", StringComparison.Ordinal));
        Assert.True(balance > 0, "No PatientPriorBalance migration for this provider.");
        var migrator = db.GetService<IMigrator>();
        migrator.Migrate(migrations[balance - 1]); // before prior balances: no column
        migrator.Migrate(); // the upgrade
        return signedUp;
    }

    [Theory]
    [MemberData(nameof(SeedBalances))]
    public async Task An_upgraded_database_gets_the_seed_patients_prior_balances(string practiceId, string patientId, int cents)
    {
        UpgradeFromBeforePriorBalances();

        Assert.Equal(cents, Balance(await SchedulePatients(practiceId), patientId));
    }

    [Fact]
    public async Task An_upgraded_database_leaves_a_signed_up_patient_at_zero()
    {
        var signedUp = UpgradeFromBeforePriorBalances();

        Assert.Equal(0, Balance(await SchedulePatients("maple"), signedUp));
    }
}
