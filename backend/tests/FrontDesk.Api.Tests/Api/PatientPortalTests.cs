using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FrontDesk.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace FrontDesk.Api.Tests.Api;

// What a signed-in patient can see and do (docs/specs/patient-auth-server.md):
// only their own visits, booking at their own office, checking in. The demo
// day is Tue Nov 17, 2026; Demo:Now is 9:40. Numbers are the spec's criteria.
public sealed class PatientPortalTests : IDisposable
{
    private const string Today = "2026-11-17";

    private readonly ApiFactory _factory = Patients.Factory();

    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> As(string email) => _factory.Client(await _factory.SignIn(email));

    private async Task<JsonElement> StaffVisit(string id)
    {
        var day = await (await _factory.As("u-theo").GetAsync($"/api/practices/maple/schedule?date={Today}")).Json();
        return day.GetProperty("appointments").EnumerateArray().Single(a => a.GetProperty("id").GetString() == id);
    }

    // ── Your visits (13) ──

    [Fact]
    public async Task Me_has_only_the_patients_own_details_and_visits()
    {
        var ana = await As("ana.diaz@example.com");

        var response = await ana.GetAsync($"/api/patient/me?date={Today}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        var me = JsonDocument.Parse(raw).RootElement;

        Assert.Equal("Diaz", me.GetProperty("patient").GetProperty("lastName").GetString());
        Assert.Equal("ana.diaz@example.com", me.GetProperty("patient").GetProperty("email").GetString());
        Assert.Equal("Bluebird Dental", me.GetProperty("patient").GetProperty("insuranceProvider").GetString());
        Assert.Equal("Maple Street Dental", me.GetProperty("practice").GetProperty("name").GetString());

        var visit = Assert.Single(me.GetProperty("visits").EnumerateArray());
        Assert.Equal("a-01", visit.GetProperty("id").GetString());
        Assert.Equal("cleaning", visit.GetProperty("type").GetString());
        Assert.Equal("completed", visit.GetProperty("status").GetString());
        Assert.Equal("2026-11-17T08:00:00", visit.GetProperty("start").GetString());
        Assert.False(string.IsNullOrEmpty(visit.GetProperty("provider").GetString()));
        Assert.Equal(2, visit.GetProperty("checklist").EnumerateObject().Count()); // only the patient's own boxes

        // Ana's plan has $60 left, so the insurance share is capped there.
        var bill = visit.GetProperty("bill");
        Assert.Equal(6_000, bill.GetProperty("insuranceCents").GetInt32());
        Assert.Equal(bill.GetProperty("totalCents").GetInt32() - 6_000, bill.GetProperty("patientCents").GetInt32());
        Assert.Equal(bill.GetProperty("patientCents").GetInt32(), bill.GetProperty("balanceCents").GetInt32());
        Assert.Equal(0, bill.GetProperty("paidCents").GetInt32());
        Assert.NotEmpty(bill.GetProperty("items").EnumerateArray());

        // Nobody else's data, and nothing the desk keeps to itself.
        foreach (var other in new[] { "Marcus", "Grace", "p-marcus", "a-02", "notes", "insuranceVerified", "copayCollected", "patientId", "chairId" })
        {
            Assert.DoesNotContain(other, raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_visit_not_checked_out_has_no_bill_and_another_day_has_no_visits()
    {
        var grace = await As(Patients.Grace);

        var today = await (await grace.GetAsync($"/api/patient/me?date={Today}")).Json();
        var visit = Assert.Single(today.GetProperty("visits").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, visit.GetProperty("bill").ValueKind);

        var tomorrow = await (await grace.GetAsync("/api/patient/me?date=2026-11-18")).Json();
        Assert.Empty(tomorrow.GetProperty("visits").EnumerateArray());
    }

    // ── Someone else's visit (12) ──

    [Theory]
    [InlineData("a-03")] // Grace's, same practice
    [InlineData("a-19")] // Kofi's, Riverbend
    [InlineData("a-999")] // doesn't exist
    public async Task Another_patients_visit_is_not_found_like_one_that_doesnt_exist(string visitId)
    {
        var owen = await As(Patients.Owen);
        var before = visitId == "a-03" ? await StaffVisit("a-03") : default;

        var get = await owen.GetAsync($"/api/patient/visits/{visitId}");
        var checkIn = await owen.PostAsJsonAsync($"/api/patient/visits/{visitId}/check-in",
            new { arrived = true, checklist = new { formsComplete = true, medicalHistoryReviewed = true } });

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal("Visit not found.", await get.Detail());
        Assert.Equal(HttpStatusCode.NotFound, checkIn.StatusCode);
        Assert.Equal("Visit not found.", await checkIn.Detail());
        if (visitId == "a-03")
        {
            var after = await StaffVisit("a-03");
            Assert.Equal(before.GetProperty("status").GetString(), after.GetProperty("status").GetString());
            Assert.Equal(before.GetProperty("version").GetInt32(), after.GetProperty("version").GetInt32());
            Assert.False(after.GetProperty("checklist").GetProperty("medicalHistoryReviewed").GetBoolean());
        }
    }

    [Fact]
    public async Task A_patient_opens_their_own_visit_from_the_check_in_link()
    {
        var owen = await As(Patients.Owen);

        var visit = await (await owen.GetAsync("/api/patient/visits/a-04")).Json();

        Assert.Equal("a-04", visit.GetProperty("id").GetString());
        Assert.Equal("filling", visit.GetProperty("type").GetString());
    }

    // ── Check in (16) ──

    [Fact]
    public async Task Im_here_marks_the_visit_arrived_and_raises_its_version()
    {
        var owen = await As(Patients.Owen);

        var response = await owen.PostAsJsonAsync("/api/patient/visits/a-04/check-in", new { arrived = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("arrived", (await response.Json()).GetProperty("status").GetString());
        var desk = await StaffVisit("a-04");
        Assert.Equal("arrived", desk.GetProperty("status").GetString());
        Assert.Equal(2, desk.GetProperty("version").GetInt32());

        // A desk saving from the older copy is told someone changed it.
        var stale = await _factory.As("u-rosa").Patch("/api/practices/maple/appointments/a-04", new { notes = "x", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task Im_here_on_a_visit_that_has_already_arrived_is_409()
    {
        var owen = await As(Patients.Owen);
        await owen.PostAsJsonAsync("/api/patient/visits/a-04/check-in", new { arrived = true });

        var again = await owen.PostAsJsonAsync("/api/patient/visits/a-04/check-in", new { arrived = true });

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("This visit can't be checked in.", await again.Detail());
    }

    [Fact]
    public async Task Ticking_boxes_changes_only_the_patients_two_boxes()
    {
        var owen = await As(Patients.Owen);

        var response = await owen.PostAsJsonAsync("/api/patient/visits/a-04/check-in", new
        {
            checklist = new { formsComplete = true, insuranceVerified = true, copayCollected = true },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var desk = await StaffVisit("a-04");
        var checklist = desk.GetProperty("checklist");
        Assert.True(checklist.GetProperty("formsComplete").GetBoolean());
        Assert.False(checklist.GetProperty("medicalHistoryReviewed").GetBoolean());
        Assert.False(checklist.GetProperty("insuranceVerified").GetBoolean());
        Assert.False(checklist.GetProperty("copayCollected").GetBoolean());
        Assert.Equal("scheduled", desk.GetProperty("status").GetString());
        Assert.Equal(1, desk.GetProperty("version").GetInt32()); // ticks merge; no version change
    }

    // ── Practices and open times (15) ──

    [Fact]
    public async Task Anyone_can_list_the_offices()
    {
        var practices = await (await _factory.Client().GetAsync("/api/patient/practices")).Json();
        Assert.Equal(["maple", "riverbend"], practices.EnumerateArray().Select(p => p.GetProperty("id").GetString()).Order());
    }

    // The same times src/lib/patientBooking.ts's patientTimes gives for the
    // seed day at 9:40 (worked out from the TypeScript, so the two agree).
    public static TheoryData<string, int, string[]> SeedTimes => new()
    {
        { "maple", 30, ["11:30", "11:45", "12:00", "12:15", "12:30", "12:45", "13:00", "13:15", "13:30", "13:45", "14:00", "14:15", "14:30", "14:45", "15:00", "15:15", "15:30", "15:45", "16:00", "16:15", "16:30"] },
        { "maple", 60, ["11:30", "11:45", "12:00", "12:15", "12:30", "12:45", "13:00", "13:45", "14:00", "14:15", "14:30", "14:45", "15:00", "15:15", "15:30", "15:45", "16:00"] },
        { "riverbend", 30, ["09:45", "10:00", "10:15", "10:30", "10:45", "11:00", "11:15", "11:30", "11:45", "12:00", "12:15", "12:30", "12:45", "13:00", "13:15", "13:30", "13:45", "14:00", "14:15", "14:30", "14:45", "15:00", "15:15", "15:30"] },
        { "riverbend", 60, ["09:45", "10:00", "10:45", "11:00", "11:15", "11:30", "11:45", "12:00", "12:15", "12:30", "12:45", "13:00", "13:15", "13:30", "13:45", "14:00", "14:15", "14:30", "14:45", "15:00"] },
    };

    [Theory]
    [MemberData(nameof(SeedTimes))]
    public async Task Open_times_match_the_apps_finder_and_carry_only_times(string practiceId, int minutes, string[] starts)
    {
        var response = await _factory.Client().GetAsync($"/api/patient/practices/{practiceId}/open-times?minutes={minutes}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Json();
        Assert.Equal(practiceId, body.GetProperty("practice").GetProperty("id").GetString());
        var times = body.GetProperty("times").EnumerateArray().ToArray();
        Assert.Equal(starts, times.Select(t => t.GetProperty("start").GetString()![11..16]));
        Assert.All(times, t =>
        {
            Assert.Equal(["end", "start"], t.EnumerateObject().Select(p => p.Name).Order());
            var start = DateTime.Parse(t.GetProperty("start").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            var end = DateTime.Parse(t.GetProperty("end").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(minutes, (end - start).TotalMinutes);
        });
    }

    [Fact]
    public async Task Open_times_for_an_unknown_office_or_length_are_refused()
    {
        var unknown = await _factory.Client().GetAsync("/api/patient/practices/nowhere/open-times?minutes=30");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var odd = await _factory.Client().GetAsync("/api/patient/practices/maple/open-times?minutes=7");
        Assert.Equal(HttpStatusCode.BadRequest, odd.StatusCode);
    }

    // ── Booking (14) ──

    private static Task<HttpResponseMessage> Book(HttpClient client, string practiceId, string type, string start) =>
        client.PostAsJsonAsync("/api/patient/visits", new { practiceId, type, start });

    [Fact]
    public async Task A_patient_books_an_open_time_and_the_server_picks_the_chair()
    {
        var owen = await As(Patients.Owen);

        var response = await Book(owen, "maple", "exam", "2026-11-17T12:00:00");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var visit = await response.Json();
        Assert.Equal("2026-11-17T12:30:00", visit.GetProperty("end").GetString());
        Assert.Equal("scheduled", visit.GetProperty("status").GetString());

        var desk = await StaffVisit(visit.GetProperty("id").GetString()!);
        Assert.Equal("p-owen", desk.GetProperty("patientId").GetString());
        Assert.Equal("maple-c1", desk.GetProperty("chairId").GetString());

        var me = await (await owen.GetAsync($"/api/patient/me?date={Today}")).Json();
        Assert.Equal(2, me.GetProperty("visits").GetArrayLength());
    }

    [Fact]
    public async Task Booking_at_another_office_is_403()
    {
        var owen = await As(Patients.Owen);
        var response = await Book(owen, "riverbend", "exam", "2026-11-17T12:00:00");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("You can only book at your own dental office.", await response.Detail());
    }

    [Theory]
    [InlineData("filling")]
    [InlineData("crown")]
    public async Task Fillings_and_crowns_are_booked_by_the_desk(string type)
    {
        var owen = await As(Patients.Owen);
        var response = await Book(owen, "maple", type, "2026-11-17T12:00:00");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Please call the office to book that visit.", await response.Detail());
    }

    [Theory]
    [InlineData("2026-11-17T10:00:00")] // every chair busy
    [InlineData("2026-11-17T08:00:00")] // already past at 9:40
    [InlineData("2026-11-17T12:05:00")] // off the 15-minute grid
    [InlineData("2026-11-18T12:00:00")] // not today
    [InlineData("2026-11-17T16:45:00")] // would run past closing
    public async Task A_time_that_isnt_open_is_409(string start)
    {
        var owen = await As(Patients.Owen);
        var response = await Book(owen, "maple", "exam", start);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("That time was just taken. Pick another time.", await response.Detail());
    }

    [Fact]
    public async Task Two_patients_racing_for_the_last_chair_one_gets_it()
    {
        // At 11:30 only Chair 2 is free for 30 minutes.
        var owen = await As(Patients.Owen);
        var grace = await As(Patients.Grace);

        var responses = await Task.WhenAll(
            Book(owen, "maple", "exam", "2026-11-17T11:30:00"),
            Book(grace, "maple", "exam", "2026-11-17T11:30:00"));

        await Http.AssertNoServerErrors(responses);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
    }

    // ── Patient sessions and staff routes don't mix (11) ──

    [Theory]
    [InlineData("GET", "/api/me")]
    [InlineData("GET", "/api/practices")]
    [InlineData("GET", "/api/practices/maple/schedule?date=2026-11-17")]
    [InlineData("POST", "/api/practices/maple/appointments/a-01/payments")]
    [InlineData("POST", "/api/demo/reset")]
    public async Task A_patient_session_opens_no_staff_route(string method, string url)
    {
        var owen = await As(Patients.Owen);

        var response = await owen.SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { cents = 100, method = "cash" }) : null,
        });

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }

    // ── Demo inbox (20) ──

    [Fact]
    public async Task The_demo_inbox_lists_newest_first()
    {
        await _factory.Client().PostAsJsonAsync("/api/patient/forgot-password", new { email = Patients.Owen });
        await _factory.Client().PostAsJsonAsync("/api/patient/forgot-password", new { email = Patients.Grace });

        var inbox = await _factory.Inbox();

        Assert.Equal([Patients.Grace, Patients.Owen], inbox.Select(e => e.GetProperty("to").GetString()));
    }
}

// The patient side when staff sign in with Cognito: patients still sign in
// with the API's own accounts, but there are no seeded demo logins, no demo
// inbox, and no example.com rule (criteria 4 and 20).
public sealed class PatientCognitoTests : IDisposable
{
    private readonly ApiFactory _factory = Patients.Factory(settings: Patients.Cognito, services: services =>
        services.PostConfigure<JwtBearerOptions>(CognitoAuth.SchemeName, options =>
        {
            // No call to Cognito for its keys.
            var configuration = new OpenIdConnectConfiguration { Issuer = "https://cognito-idp.us-east-2.amazonaws.com/us-east-2_TestPool" };
            options.Configuration = configuration;
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        }));

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task The_seeded_demo_logins_dont_exist()
    {
        var response = await _factory.SignInResponse(Patients.Owen);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task There_is_no_demo_inbox()
    {
        var response = await _factory.Client().GetAsync("/api/patient/demo-inbox");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Patients_sign_up_and_in_with_their_own_password()
    {
        var signUp = await _factory.SignUpResponse(Patients.NewPatient("avery.quinn@mail.test"));
        Assert.Equal(HttpStatusCode.OK, signUp.StatusCode);

        var token = (await _factory.SignInResponse("avery.quinn@mail.test", "new-password-1"));
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        var me = await _factory.Client((await token.Json()).GetProperty("token").GetString())
            .GetAsync("/api/patient/me?date=2026-11-17");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task A_patient_session_is_not_a_staff_token()
    {
        await _factory.SignUpResponse(Patients.NewPatient("avery.quinn@mail.test"));
        var token = (await (await _factory.SignInResponse("avery.quinn@mail.test", "new-password-1")).Json()).GetProperty("token").GetString();

        var response = await _factory.Client(token).GetAsync("/api/practices");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
