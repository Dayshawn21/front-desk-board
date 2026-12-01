using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace FrontDesk.Api.Tests.Api;

// The API's rules, end to end: HTTP in, SQLite underneath. Each test gets a
// fresh database seeded with the demo day (Tue Nov 17, 2026, now 9:40).
public sealed class ScheduleApiTests : IDisposable
{
    private const string Rosa = "u-rosa"; // front desk, Maple
    private const string Okafor = "u-okafor"; // provider, Maple
    private const string Theo = "u-theo"; // office manager

    private const string Maple = "/api/practices/maple";

    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private async Task<JsonElement> Visit(string id)
    {
        var day = await (await _factory.As(Theo).GetAsync($"{Maple}/schedule?date=2026-11-17")).Json();
        return day.GetProperty("appointments").EnumerateArray().Single(a => a.GetProperty("id").GetString() == id);
    }

    // ── Reading ──

    [Fact]
    public async Task Health_needs_no_sign_in()
    {
        var response = await _factory.As(null).GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_api_needs_a_signed_in_user()
    {
        var response = await _factory.As(null).GetAsync($"{Maple}/schedule?date=2026-11-17");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Schedule_returns_the_day_shaped_like_the_app_types()
    {
        var response = await _factory.As(Rosa).GetAsync($"{Maple}/schedule?date=2026-11-17");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var day = await response.Json();
        Assert.Equal("08:00", day.GetProperty("practice").GetProperty("openTime").GetString());
        Assert.Equal(3, day.GetProperty("chairs").GetArrayLength());
        Assert.Equal(15, day.GetProperty("appointments").GetArrayLength());

        var marcus = day.GetProperty("appointments").EnumerateArray().Single(a => a.GetProperty("id").GetString() == "a-02");
        Assert.Equal("in-chair", marcus.GetProperty("status").GetString());
        Assert.Equal("2026-11-17T09:00:00", marcus.GetProperty("start").GetString());
        Assert.True(marcus.GetProperty("checklist").GetProperty("copayCollected").GetBoolean());
        Assert.Equal(1, marcus.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Staff_cannot_open_another_practice()
    {
        var response = await _factory.As(Rosa).GetAsync("/api/practices/riverbend/schedule?date=2026-11-17");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task The_office_manager_can_switch_practices()
    {
        var response = await _factory.As(Theo).GetAsync("/api/practices/riverbend/schedule?date=2026-11-17");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(5, (await response.Json()).GetProperty("appointments").GetArrayLength());
    }

    // ── Status changes ──

    [Fact]
    public async Task Front_desk_checks_a_patient_in_and_the_version_goes_up()
    {
        var response = await _factory.As(Rosa).Patch($"{Maple}/appointments/a-03", new { status = "arrived", version = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var saved = await response.Json();
        Assert.Equal("arrived", saved.GetProperty("status").GetString());
        Assert.Equal(2, saved.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task A_provider_cannot_check_a_patient_in()
    {
        var response = await _factory.As(Okafor).Patch($"{Maple}/appointments/a-03", new { status = "arrived", version = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("confirmed", (await Visit("a-03")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_provider_can_seat_an_arrived_patient()
    {
        var response = await _factory.As(Okafor).Patch($"{Maple}/appointments/a-06", new { status = "in-chair", version = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Skipping_steps_is_refused()
    {
        var response = await _factory.As(Theo).Patch($"{Maple}/appointments/a-04", new { status = "completed", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task A_save_based_on_an_old_copy_gets_409_with_the_current_visit()
    {
        var desk = _factory.As(Rosa);
        Assert.Equal(HttpStatusCode.OK,
            (await desk.Patch($"{Maple}/appointments/a-03", new { notes = "Running late", version = 1 })).StatusCode);

        // Someone else, still looking at version 1, checks the patient in.
        var stale = await desk.Patch($"{Maple}/appointments/a-03", new { status = "arrived", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var body = await stale.Json();
        Assert.Equal("Running late", body.GetProperty("current").GetProperty("notes").GetString());
        Assert.Equal(2, body.GetProperty("current").GetProperty("version").GetInt32());
        Assert.Equal("confirmed", (await Visit("a-03")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Checklist_ticks_merge_and_do_not_change_the_version()
    {
        var desk = _factory.As(Rosa);
        await desk.Patch($"{Maple}/appointments/a-03", new { checklist = new { insuranceVerified = true } });
        var response = await desk.Patch($"{Maple}/appointments/a-03", new { checklist = new { copayCollected = true } });

        var checklist = (await response.Json()).GetProperty("checklist");
        Assert.True(checklist.GetProperty("insuranceVerified").GetBoolean());
        Assert.True(checklist.GetProperty("formsComplete").GetBoolean()); // from the seed
        Assert.True(checklist.GetProperty("copayCollected").GetBoolean());
        Assert.Equal(1, (await Visit("a-03")).GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Cancelling_needs_a_reason_and_restoring_clears_it()
    {
        var desk = _factory.As(Rosa);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await desk.Patch($"{Maple}/appointments/a-04", new { status = "cancelled", version = 1 })).StatusCode);

        var cancelled = await desk.Patch($"{Maple}/appointments/a-04", new { status = "cancelled", cancelReason = "patient-cancelled", version = 1 });
        Assert.Equal("patient-cancelled", (await cancelled.Json()).GetProperty("cancelReason").GetString());

        var restored = await (await desk.Patch($"{Maple}/appointments/a-04", new { status = "scheduled", version = 2 })).Json();
        Assert.Equal("scheduled", restored.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, restored.GetProperty("cancelReason").ValueKind);
    }

    [Fact]
    public async Task A_no_show_needs_the_start_time_to_have_passed()
    {
        var desk = _factory.As(Rosa);
        // a-05 started at 8:00; it's 9:40.
        Assert.Equal(HttpStatusCode.OK,
            (await desk.Patch($"{Maple}/appointments/a-05", new { status = "no-show", version = 1 })).StatusCode);
        // a-12 starts at 11:00.
        Assert.Equal(HttpStatusCode.Conflict,
            (await desk.Patch($"{Maple}/appointments/a-12", new { status = "no-show", version = 1 })).StatusCode);
    }

    [Fact]
    public async Task Another_practices_visit_is_not_found()
    {
        // Theo may open Riverbend, but a-16 is not a Maple visit.
        var response = await _factory.As(Theo).Patch($"{Maple}/appointments/a-16", new { notes = "x", version = 1 });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── Booking ──

    private static object Booking(string chair, string from, string to) => new
    {
        patientId = "p-owen",
        chairId = chair,
        start = $"2026-11-17T{from}:00",
        end = $"2026-11-17T{to}:00",
        type = "exam",
    };

    [Fact]
    public async Task Booking_a_free_slot_creates_a_scheduled_visit()
    {
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments", Booking("maple-c1", "15:00", "15:30"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var visit = await response.Json();
        Assert.Equal("scheduled", visit.GetProperty("status").GetString());
        Assert.Equal(1, visit.GetProperty("version").GetInt32());
        Assert.NotNull(response.Headers.Location);
    }

    [Fact]
    public async Task Booking_a_taken_slot_gets_409()
    {
        // Chair 1 has Marcus 9:00-10:30.
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments", Booking("maple-c1", "10:00", "10:30"));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Bookings_sent_at_the_same_moment_never_double_book_a_chair()
    {
        // Ten desks book the same free slot at once: exactly one gets it.
        var desk = _factory.As(Rosa);
        var attempts = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => desk.PostAsJsonAsync($"{Maple}/appointments", Booking("maple-c1", "15:00", "15:30"))));

        await Http.AssertNoServerErrors(attempts);
        Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(attempts.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }

    [Fact]
    public async Task Back_to_back_is_not_a_clash()
    {
        // Chair 1: Grace ends at 11:00, Owen starts at 11:15.
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments", Booking("maple-c1", "11:00", "11:15"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Booking_outside_opening_hours_gets_400()
    {
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments", Booking("maple-c1", "16:45", "17:15"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Booking_another_practices_chair_is_not_found()
    {
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments", Booking("river-c1", "15:00", "15:30"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_provider_cannot_book()
    {
        var response = await _factory.As(Okafor).PostAsJsonAsync($"{Maple}/appointments", Booking("maple-c1", "15:00", "15:30"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_time_with_a_zone_is_refused()
    {
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments", new
        {
            patientId = "p-owen",
            chairId = "maple-c1",
            start = "2026-11-17T15:00:00Z",
            end = "2026-11-17T15:30:00Z",
            type = "exam",
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── Moving ──

    [Fact]
    public async Task Moving_keeps_the_length_and_bumps_the_version()
    {
        // a-04 is 11:15-12:00 in Chair 1; Chair 2 is free from 11:30.
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments/a-04/move",
            new { chairId = "maple-c2", start = "2026-11-17T12:00:00", version = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var moved = await response.Json();
        Assert.Equal("maple-c2", moved.GetProperty("chairId").GetString());
        Assert.Equal("2026-11-17T12:45:00", moved.GetProperty("end").GetString());
        Assert.Equal(2, moved.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Moving_onto_a_taken_slot_gets_409_unless_it_is_an_undo()
    {
        var desk = _factory.As(Rosa);
        var onto = new { chairId = "maple-c1", start = "2026-11-17T09:30:00", version = 1 }; // Marcus is there
        Assert.Equal(HttpStatusCode.Conflict, (await desk.PostAsJsonAsync($"{Maple}/appointments/a-04/move", onto)).StatusCode);

        var undo = new { chairId = "maple-c1", start = "2026-11-17T09:30:00", restore = true, version = 1 };
        Assert.Equal(HttpStatusCode.OK, (await desk.PostAsJsonAsync($"{Maple}/appointments/a-04/move", undo)).StatusCode);
    }

    [Fact]
    public async Task A_visit_that_has_checked_in_cannot_move()
    {
        var response = await _factory.As(Rosa).PostAsJsonAsync($"{Maple}/appointments/a-06/move",
            new { chairId = "maple-c1", start = "2026-11-17T15:00:00", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
