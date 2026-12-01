using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace FrontDesk.Api.Tests.Api;

// Stale edits, cancel reasons, and two desks changing the same chair at the
// same moment. Each test starts from a freshly seeded database.
public sealed class ReviewFindingsTests : IDisposable
{
    private const string Maple = "/api/practices/maple";

    private readonly ApiFactory _factory = new();
    private readonly HttpClient _desk;

    public ReviewFindingsTests() => _desk = _factory.As("u-rosa");

    public void Dispose() => _factory.Dispose();

    private async Task<JsonElement> Visit(string id)
    {
        var day = await (await _desk.GetAsync($"{Maple}/schedule?date=2026-11-17")).Json();
        return day.GetProperty("appointments").EnumerateArray().Single(a => a.GetProperty("id").GetString() == id);
    }

    private Task<HttpResponseMessage> Move(string id, string chairId, string time, int version) =>
        _desk.PostAsJsonAsync($"{Maple}/appointments/{id}/move",
            new { chairId, start = $"2026-11-17T{time}:00", version });

    // ── Stale edits: an overwrite must say which version it was based on ──

    [Fact]
    public async Task A_status_change_without_a_version_is_refused()
    {
        var response = await _desk.Patch($"{Maple}/appointments/a-03", new { status = "arrived" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("confirmed", (await Visit("a-03")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_notes_edit_without_a_version_is_refused()
    {
        var response = await _desk.Patch($"{Maple}/appointments/a-03", new { notes = "overwrite" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_move_without_a_version_is_refused()
    {
        var response = await _desk.PostAsJsonAsync($"{Maple}/appointments/a-04/move",
            new { chairId = "maple-c2", start = "2026-11-17T12:00:00" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_checklist_tick_still_needs_no_version()
    {
        var response = await _desk.Patch($"{Maple}/appointments/a-03", new { checklist = new { insuranceVerified = true } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ── Cancel reasons ──

    [Fact]
    public async Task Repeating_a_cancel_without_a_reason_keeps_the_reason()
    {
        await _desk.Patch($"{Maple}/appointments/a-04", new { status = "cancelled", cancelReason = "late-cancel", version = 1 });

        var again = await _desk.Patch($"{Maple}/appointments/a-04", new { status = "cancelled", version = 2 });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("late-cancel", (await Visit("a-04")).GetProperty("cancelReason").GetString());
    }

    [Fact]
    public async Task The_reason_on_a_cancelled_visit_can_be_corrected()
    {
        await _desk.Patch($"{Maple}/appointments/a-04", new { status = "cancelled", cancelReason = "late-cancel", version = 1 });

        var fixedReason = await _desk.Patch($"{Maple}/appointments/a-04", new { cancelReason = "office-rescheduled", version = 2 });
        Assert.Equal(HttpStatusCode.OK, fixedReason.StatusCode);
        Assert.Equal("office-rescheduled", (await Visit("a-04")).GetProperty("cancelReason").GetString());
    }

    [Fact]
    public async Task A_cancel_reason_on_a_visit_that_is_not_cancelled_is_refused()
    {
        var response = await _desk.Patch($"{Maple}/appointments/a-04", new { cancelReason = "other", version = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Visit("a-04")).GetProperty("cancelReason").ValueKind);
    }

    // ── Two desks, one chair, the same moment ──

    [Fact]
    public async Task Two_visits_moved_into_the_same_slot_at_once_never_both_land()
    {
        // Repeated, since a race doesn't lose every time.
        for (var run = 0; run < 10; run++)
        {
            await _desk.PostAsync("/api/demo/reset", null);

            // Owen (a-04, 45 min) and Sam (a-08, 60 min) both into Chair 3 at 15:00.
            var results = await Task.WhenAll(
                Move("a-04", "maple-c3", "15:00", version: 1),
                Move("a-08", "maple-c3", "15:00", version: 1));

            await Http.AssertNoServerErrors(results);
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        }
    }

    [Fact]
    public async Task Restoring_a_cancelled_visit_and_moving_another_into_its_slot_never_both_land()
    {
        for (var run = 0; run < 10; run++)
        {
            await _desk.PostAsync("/api/demo/reset", null);

            // Owen (a-04, Chair 1, 11:15-12:00) is cancelled, freeing his slot.
            await _desk.Patch($"{Maple}/appointments/a-04", new { status = "cancelled", cancelReason = "other", version = 1 });

            // At once: his cancel is undone, and Jade (a-12) is moved into his slot.
            var results = await Task.WhenAll(
                _desk.Patch($"{Maple}/appointments/a-04", new { status = "scheduled", version = 2 }),
                Move("a-12", "maple-c1", "11:15", version: 1));

            await Http.AssertNoServerErrors(results);
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        }
    }
}
