using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FrontDesk.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FrontDesk.Api.Tests.Api;

// Importing patients from an old system's export (docs/specs/patient-import.md,
// criteria 8 to 18). Reading dates and spotting duplicates have their own
// tests in Domain/. All names and numbers are made up.
public sealed class PatientImportTests : IDisposable
{
    private const string Maple = "/api/practices/maple";
    private const string Riverbend = "/api/practices/riverbend";

    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private record Row(
        int Line, string? ExternalId, string? FirstName, string? LastName, string? Phone, string? DateOfBirth,
        string? Decision = null, string? SamePatientId = null, int? SameLine = null);

    // Two people who are nobody on the board.
    private static readonly Row Zelda = new(2, "1001", "Zelda", "Novak", "555-0170", "03/04/1988");
    private static readonly Row Yusuf = new(3, "1002", "Yusuf", "Larkin", "(217) 555-0171", "");

    private static object Body(params Row[] rows) => new { dateOrder = "month-first", rows };

    private Task<HttpResponseMessage> Send(string path, object body, string user = "u-theo") =>
        _factory.As(user).PostAsJsonAsync(path, body);

    private async Task<JsonElement[]> Preview(params Row[] rows)
    {
        var response = await Send($"{Maple}/patient-import/preview", Body(rows));
        await Http.AssertNoServerErrors([response]);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Rows(await response.Json());
    }

    private async Task<JsonElement> Import(params Row[] rows)
    {
        var response = await Send($"{Maple}/patient-import", Body(rows));
        await Http.AssertNoServerErrors([response]);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Json();
    }

    private static JsonElement[] Rows(JsonElement review) => review.GetProperty("rows").EnumerateArray().ToArray();
    private static string? Group(JsonElement row) => row.GetProperty("group").GetString();
    private static string Message(JsonElement row) => row.GetProperty("message").GetString() ?? "";

    private static void AssertResult(JsonElement result, int added = 0, int linked = 0, int already = 0, int skipped = 0) =>
        Assert.Equal((added, linked, already, skipped), (
            result.GetProperty("added").GetInt32(), result.GetProperty("linked").GetInt32(),
            result.GetProperty("alreadyImported").GetInt32(), result.GetProperty("skipped").GetInt32()));

    private async Task<JsonElement[]> PatientsAt(string practice)
    {
        var response = await _factory.As("u-theo").GetAsync($"{practice}/schedule?date=2026-11-17");
        return (await response.Json()).GetProperty("patients").EnumerateArray().ToArray();
    }

    private async Task<JsonElement[]> Named(string lastName, string practice = Maple) =>
        (await PatientsAt(practice)).Where(p => p.GetProperty("lastName").GetString() == lastName).ToArray();

    // ── Judging the rows ──

    [Fact]
    public async Task New_people_are_ready_and_a_blank_date_of_birth_is_its_own_group()
    {
        var rows = await Preview(Zelda, Yusuf);

        Assert.Equal(["ready", "ready-no-date-of-birth"], rows.Select(Group));
        Assert.Equal("1988-03-04", rows[0].GetProperty("dateOfBirth").GetString());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("dateOfBirth").ValueKind);
    }

    [Fact]
    public async Task The_files_date_order_is_used()
    {
        var response = await Send($"{Maple}/patient-import/preview", new { dateOrder = "day-first", rows = new[] { Zelda } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("1988-04-03", Rows(await response.Json())[0].GetProperty("dateOfBirth").GetString());
    }

    public static TheoryData<string, string?, string> BadFields => new()
    {
        { "externalId", "", "ID" },
        { "externalId", null, "ID" },
        { "externalId", new string('9', 65), "ID" },
        { "firstName", " ", "first name" },
        { "firstName", new string('a', 51), "first name" },
        { "firstName", "Zel\u0000da", "first name" }, // PostgreSQL can't store it
        { "lastName", "", "last name" },
        { "lastName", new string('a', 51), "last name" },
        { "phone", "", "phone" },
        { "phone", "555-01", "phone" },
        { "phone", "555-0170 " + new string('0', 30), "phone" },
        { "dateOfBirth", "02/30/1988", "date of birth" },
        { "dateOfBirth", "32205", "date of birth" },
    };

    [Theory]
    [MemberData(nameof(BadFields))]
    public async Task A_bad_field_needs_fixing_and_the_message_names_it(string field, string? value, string named)
    {
        var bad = field switch
        {
            "externalId" => Zelda with { ExternalId = value },
            "firstName" => Zelda with { FirstName = value },
            "lastName" => Zelda with { LastName = value },
            "phone" => Zelda with { Phone = value },
            _ => Zelda with { DateOfBirth = value },
        };

        var row = Assert.Single(await Preview(bad));
        Assert.Equal("needs-fixing", Group(row));
        Assert.Contains(named, Message(row), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Someone_already_at_the_practice_might_be_a_duplicate_and_is_named()
    {
        // Ana Diaz, born 1988-03-14, is a Maple patient.
        var row = Assert.Single(await Preview(Zelda with { FirstName = "Anna", LastName = "Díaz", DateOfBirth = "3/14/1988" }));

        Assert.Equal("might-be-duplicate", Group(row));
        Assert.Equal("p-ana", Assert.Single(row.GetProperty("matches").EnumerateArray()).GetProperty("patientId").GetString());
    }

    [Fact]
    public async Task Another_practices_patient_is_never_a_match()
    {
        var elsewhere = (await PatientsAt(Riverbend))[0];
        var row = Assert.Single(await Preview(Zelda with
        {
            FirstName = elsewhere.GetProperty("firstName").GetString(),
            LastName = elsewhere.GetProperty("lastName").GetString(),
            DateOfBirth = elsewhere.GetProperty("dateOfBirth").GetString(),
        }));
        Assert.Equal("ready", Group(row));
    }

    [Fact]
    public async Task The_same_person_twice_in_the_file_is_asked_about_on_the_second_row()
    {
        var rows = await Preview(Zelda, Zelda with { Line = 3, ExternalId = "2001", Phone = "555-0172" });

        Assert.Equal(["ready", "might-be-duplicate"], rows.Select(Group));
        Assert.Equal(2, Assert.Single(rows[1].GetProperty("matches").EnumerateArray()).GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task The_same_old_id_twice_is_ignored_when_identical_and_needs_fixing_when_not()
    {
        var rows = await Preview(Zelda, Zelda with { Line = 3 }, Zelda with { Line = 4, Phone = "555-0173" });

        Assert.Equal(["ready", "skipped", "needs-fixing"], rows.Select(Group));
        Assert.Contains("line 2", Message(rows[1]));
        Assert.Contains("line 2", Message(rows[2]));
    }

    [Fact]
    public async Task Skipping_a_row_frees_its_old_id()
    {
        var rows = await Preview(Zelda with { Decision = "skip" }, Zelda with { Line = 3, Phone = "555-0173" });
        Assert.Equal(["skipped", "ready"], rows.Select(Group));
    }

    // ── Saving ──

    [Fact]
    public async Task A_preview_saves_nothing()
    {
        var before = (await PatientsAt(Maple)).Length;
        await Preview(Zelda, Yusuf);

        Assert.Equal(before, (await PatientsAt(Maple)).Length);
        Assert.Equal("ready", Group((await Preview(Zelda))[0])); // and its ID isn't remembered
    }

    [Fact]
    public async Task Imported_patients_are_on_the_schedule_and_can_be_booked()
    {
        AssertResult(await Import(Zelda, Yusuf), added: 2);

        var zelda = Assert.Single(await Named("Novak"));
        Assert.Equal("1988-03-04", zelda.GetProperty("dateOfBirth").GetString());
        Assert.Equal(0, zelda.GetProperty("priorBalanceCents").GetInt32());
        Assert.Equal(JsonValueKind.Null, Assert.Single(await Named("Larkin")).GetProperty("dateOfBirth").ValueKind);

        var booking = await Send($"{Maple}/appointments", new
        {
            patientId = zelda.GetProperty("id").GetString(),
            chairId = "maple-c1",
            start = "2026-11-17T15:00:00",
            end = "2026-11-17T15:30:00",
            type = "cleaning",
        });
        Assert.Equal(HttpStatusCode.Created, booking.StatusCode);
    }

    [Fact]
    public async Task Same_person_links_the_old_id_and_changes_nothing_about_them()
    {
        var before = Assert.Single(await Named("Diaz")).GetRawText();
        var ana = new Row(2, "77", "Anna", "Diaz", "555-0179", "3/14/1988", "same-person", "p-ana");

        AssertResult(await Import(ana), linked: 1);

        Assert.Equal(before, Assert.Single(await Named("Diaz")).GetRawText());
        // Remembered: the same file, undecided, needs no second answer.
        Assert.Equal("already-imported", Group((await Preview(ana with { Decision = null, SamePatientId = null }))[0]));
    }

    [Fact]
    public async Task Same_person_as_an_earlier_row_adds_one_patient_with_both_old_ids()
    {
        var again = Zelda with { Line = 3, ExternalId = "2001", Decision = "same-person", SameLine = 2 };

        AssertResult(await Import(Zelda, again), added: 1, linked: 1);

        Assert.Single(await Named("Novak"));
        AssertResult(await Import(Zelda, again), already: 2);
    }

    [Fact]
    public async Task Same_person_must_name_someone_who_matches()
    {
        // p-owen isn't a match for Ana, so this isn't a decision.
        var row = Assert.Single(await Preview(new Row(2, "77", "Ana", "Diaz", "555-0179", "3/14/1988", "same-person", "p-owen")));
        Assert.Equal("might-be-duplicate", Group(row));
    }

    [Fact]
    public async Task Different_person_adds_a_second_patient()
    {
        AssertResult(await Import(new Row(2, "77", "Ana", "Diaz", "555-0179", "3/14/1988", "different-person")), added: 1);
        Assert.Equal(2, (await Named("Diaz")).Length);
    }

    [Fact]
    public async Task Importing_the_same_file_again_adds_nobody()
    {
        await Import(Zelda, Yusuf);

        Assert.Equal(["already-imported", "already-imported"], (await Preview(Zelda, Yusuf)).Select(Group));
        AssertResult(await Import(Zelda, Yusuf), already: 2);
        Assert.Single(await Named("Novak"));
    }

    [Fact]
    public async Task A_row_fixed_by_hand_is_still_already_imported_from_the_original_file()
    {
        await Import(Zelda);
        Assert.Equal("already-imported", Group((await Preview(Zelda with { DateOfBirth = "02/30/1988" }))[0]));
    }

    [Fact]
    public async Task A_skipped_row_comes_up_again()
    {
        AssertResult(await Import(Zelda with { Decision = "skip" }), skipped: 1);
        Assert.Empty(await Named("Novak"));
        Assert.Equal("ready", Group((await Preview(Zelda))[0]));
    }

    [Fact]
    public async Task Old_ids_are_exact_and_belong_to_one_practice()
    {
        AssertResult(await Import(Zelda with { ExternalId = "a1" }, Yusuf with { ExternalId = "A1" }), added: 2);

        var response = await Send($"{Riverbend}/patient-import", Body(Zelda with { ExternalId = "a1" }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertResult(await response.Json(), added: 1);
        // Riverbend's seed has an Iris Novak, so look for the first name too.
        Assert.Single(await Named("Novak", Riverbend), p => p.GetProperty("firstName").GetString() == "Zelda");
    }

    [Theory]
    [InlineData("3/14/1988", "might-be-duplicate")] // Ana Diaz's date of birth
    [InlineData("02/30/1988", "needs-fixing")]
    public async Task An_undecided_row_refuses_the_whole_import_with_a_fresh_review(string dateOfBirth, string group)
    {
        var response = await Send($"{Maple}/patient-import", Body(Zelda, new Row(3, "77", "Ana", "Diaz", "555-0179", dateOfBirth)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["ready", group], Rows((await response.Json()).GetProperty("review")).Select(Group));
        Assert.Empty(await Named("Novak"));
    }

    [Fact]
    public async Task A_patient_added_since_the_review_is_a_409_not_a_second_copy()
    {
        Assert.Equal("ready", Group((await Preview(Zelda))[0]));
        await Import(Zelda with { ExternalId = "someone-else-got-there-first" });

        var response = await Send($"{Maple}/patient-import", Body(Zelda));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(await Named("Novak"));
    }

    [Fact]
    public async Task The_same_file_imported_by_several_people_at_once_adds_each_patient_once()
    {
        var manager = _factory.As("u-theo");
        var attempts = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => manager.PostAsJsonAsync($"{Maple}/patient-import", Body(Zelda, Yusuf))));

        await Http.AssertNoServerErrors(attempts);
        Assert.All(attempts, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.Contains(attempts, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(await Named("Novak"));
        Assert.Single(await Named("Larkin"));
    }

    // ── Who, how much, and what's refused ──

    [Theory]
    [InlineData("u-rosa", "/preview")]
    [InlineData("u-rosa", "")]
    [InlineData("u-okafor", "/preview")]
    [InlineData("u-okafor", "")]
    public async Task Only_the_office_manager_can_import(string user, string path)
    {
        var response = await Send($"{Maple}/patient-import{path}", Body(Zelda), user);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/preview")]
    [InlineData("")]
    public async Task Five_hundred_rows_is_the_most(string path)
    {
        static Row[] Many(int count) =>
            [.. Enumerable.Range(0, count).Select(i => Zelda with { Line = i + 2, ExternalId = $"{i}", Decision = "skip" })];

        Assert.Equal(HttpStatusCode.OK, (await Send($"{Maple}/patient-import{path}", Body(Many(500)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send($"{Maple}/patient-import{path}", Body(Many(501)))).StatusCode);
    }

    [Theory]
    [InlineData("""{"dateOrder":"month-first"}""")]
    [InlineData("""{"dateOrder":"month-first","rows":[]}""")]
    [InlineData("""{"dateOrder":"month-first","rows":[null]}""")]
    [InlineData("""{"rows":[{"line":2}]}""")] // no date order: never assumed
    [InlineData("""{"dateOrder":9,"rows":[{"line":2}]}""")]
    [InlineData("""{"dateOrder":"month-first","rows":[{"line":2},{"line":2}]}""")] // the same line twice
    public async Task A_malformed_request_is_400(string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await _factory.As("u-theo").PostAsync($"{Maple}/patient-import/preview", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Demo sign-in: everyone shares that server ──

    [Theory]
    [InlineData("217-555-0134", "ready")]
    [InlineData("+1 (217) 555-0134", "ready")]
    [InlineData("217-555-0234", "needs-fixing")]
    [InlineData("217-867-5309", "needs-fixing")]
    public async Task The_demo_only_takes_fictional_phone_numbers(string phone, string group)
    {
        var row = Assert.Single(await Preview(Zelda with { Phone = phone }));
        Assert.Equal(group, Group(row));
        if (group == "needs-fixing") Assert.Contains("This demo only takes made-up patients.", Message(row));
    }

    [Fact]
    public async Task Reset_demo_data_removes_imported_patients_and_their_old_ids()
    {
        await Import(Zelda);
        var reset = await _factory.As("u-theo").PostAsync("/api/demo/reset", null);

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Empty(await Named("Novak"));
        Assert.Equal("ready", Group((await Preview(Zelda))[0]));
    }

    // ── The database and the logs ──

    [Fact]
    public async Task An_upgraded_database_starts_with_no_old_ids()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FrontDeskDb>();
            var migrations = db.Database.GetMigrations().ToList();
            var import = migrations.FindIndex(m => m.EndsWith("_PatientImport", StringComparison.Ordinal));
            Assert.True(import > 0, "No PatientImport migration for this provider.");
            var migrator = db.GetService<IMigrator>();
            migrator.Migrate(migrations[import - 1]); // before the import: no table
            migrator.Migrate(); // the upgrade
        }

        AssertResult(await Import(Zelda), added: 1);
    }

    [Fact]
    public async Task A_failed_import_logs_counts_and_never_patient_details()
    {
        using var log = new CapturedLog();
        using var factory = new ApiFactory(services: s =>
        {
            s.AddSingleton<ILoggerProvider>(log);
            var refuses = new RefusesToSave();
            if (ApiFactory.UsesPostgres) s.ConfigureDbContext<PostgresFrontDeskDb>(o => o.AddInterceptors(refuses));
            else s.ConfigureDbContext<SqliteFrontDeskDb>(o => o.AddInterceptors(refuses));
        });
        var response = await factory.As("u-theo").PostAsJsonAsync($"{Maple}/patient-import", Body(Zelda));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(log.Lines, l => l.Contains("Patient import") && l.Contains("1 row"));
        Assert.All(log.Lines, l =>
        {
            foreach (var detail in new[] { "Zelda", "Novak", "555-0170", "03/04/1988", "1988-03-04" }) Assert.DoesNotContain(detail, l);
        });
    }

    // The database refuses the save with patient details in its message, as a
    // driver's can be. (The seed saves with SaveChanges, so it isn't affected.)
    private sealed class RefusesToSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Key (name)=(Zelda Novak) already exists.");
    }

    private sealed class CapturedLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");
        public void Dispose() { }
    }
}
