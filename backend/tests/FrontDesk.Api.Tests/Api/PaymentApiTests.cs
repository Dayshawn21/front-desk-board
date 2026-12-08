using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace FrontDesk.Api.Tests.Api;

// Mirrors src/api/payments.test.ts. Pretend payments only. In the seed, Ana
// Diaz (a-01) is checked out and unpaid: her cleaning is $250 and her plan
// has only $60 left, so she owes $190.
public sealed class PaymentApiTests : IDisposable
{
    private const string Maple = "/api/practices/maple";
    private const int AnaShare = 19_000;

    private readonly ApiFactory _factory = new();
    private readonly HttpClient _desk;

    public PaymentApiTests() => _desk = _factory.As("u-rosa");

    public void Dispose() => _factory.Dispose();

    private Task<HttpResponseMessage> Pay(string visit, int cents, string method = "card") =>
        _desk.PostAsJsonAsync($"{Maple}/appointments/{visit}/payments", new { cents, method });

    private async Task<(JsonElement Visit, List<JsonElement> Payments)> Ana()
    {
        var day = await (await _desk.GetAsync($"{Maple}/schedule?date=2026-11-17")).Json();
        var visit = day.GetProperty("appointments").EnumerateArray().Single(a => a.GetProperty("id").GetString() == "a-01");
        var payments = day.GetProperty("payments").EnumerateArray()
            .Where(p => p.GetProperty("appointmentId").GetString() == "a-01").ToList();
        return (visit, payments);
    }

    [Fact]
    public async Task The_schedule_carries_fees_and_insurance_for_the_billing_section()
    {
        var day = await (await _desk.GetAsync($"{Maple}/schedule?date=2026-11-17")).Json();
        Assert.Equal(12, day.GetProperty("fees").GetArrayLength());
        Assert.Equal(0, day.GetProperty("payments").GetArrayLength());

        var ana = day.GetProperty("patients").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "p-ana");
        var insurance = ana.GetProperty("insurance");
        Assert.Equal(6_000, insurance.GetProperty("remainingCents").GetInt32());
        Assert.Equal(70, insurance.GetProperty("percent").GetProperty("basic").GetInt32());

        var owen = day.GetProperty("patients").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "p-owen");
        Assert.Equal(JsonValueKind.Null, owen.GetProperty("insurance").ValueKind);
    }

    [Fact]
    public async Task A_payment_is_recorded_and_ticks_copay_collected()
    {
        var response = await Pay("a-01", 5_000);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payment = await response.Json();
        Assert.Equal("card", payment.GetProperty("method").GetString());
        Assert.False(payment.GetProperty("voided").GetBoolean());

        var (visit, payments) = await Ana();
        Assert.True(visit.GetProperty("checklist").GetProperty("copayCollected").GetBoolean());
        Assert.Single(payments);
    }

    [Fact]
    public async Task Paying_more_than_the_balance_is_refused()
    {
        await Pay("a-01", 10_000, "cash");
        var tooMuch = await Pay("a-01", AnaShare - 10_000 + 1);
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        Assert.Contains("more than the $90.00 balance", (await tooMuch.Json()).GetProperty("detail").GetString());

        Assert.Equal(HttpStatusCode.Created, (await Pay("a-01", AnaShare - 10_000)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay("a-01", 100)).StatusCode); // nothing left
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-500)]
    public async Task The_amount_must_be_positive(int cents)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay("a-01", cents)).StatusCode);
    }

    [Fact]
    public async Task An_unknown_method_is_refused()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay("a-01", 1_000, "cheque")).StatusCode);
    }

    [Fact]
    public async Task A_visit_that_is_not_checked_out_cannot_be_paid()
    {
        Assert.Equal(HttpStatusCode.Conflict, (await Pay("a-02", 1_000)).StatusCode); // in the chair
    }

    [Fact]
    public async Task A_provider_cannot_take_payments()
    {
        var response = await _factory.As("u-okafor").PostAsJsonAsync(
            $"{Maple}/appointments/a-01/payments", new { cents = 1_000, method = "card" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Undo_voids_the_payment_keeps_the_record_and_unticks_the_copay()
    {
        var id = (await (await Pay("a-01", 5_000)).Json()).GetProperty("id").GetString();

        var undo = await _desk.PostAsync($"{Maple}/payments/{id}/void", null);
        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);

        var (visit, payments) = await Ana();
        Assert.False(visit.GetProperty("checklist").GetProperty("copayCollected").GetBoolean());
        Assert.True(Assert.Single(payments).GetProperty("voided").GetBoolean());

        var again = await _desk.PostAsync($"{Maple}/payments/{id}/void", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Undoing_one_of_two_payments_keeps_the_copay_collected()
    {
        var first = (await (await Pay("a-01", 5_000)).Json()).GetProperty("id").GetString();
        await Pay("a-01", 5_000);

        await _desk.PostAsync($"{Maple}/payments/{first}/void", null);
        var (visit, _) = await Ana();
        Assert.True(visit.GetProperty("checklist").GetProperty("copayCollected").GetBoolean());
    }

    [Fact]
    public async Task Payments_sent_at_the_same_moment_never_add_up_to_more_than_the_balance()
    {
        // Ten desks each try to collect Ana's whole balance at once. Only one
        // may succeed; the others get 409 (or 400 once the balance is zero).
        var attempts = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Pay("a-01", AnaShare)));

        await Http.AssertNoServerErrors(attempts);
        Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(attempts.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.BadRequest }));

        var (_, payments) = await Ana();
        Assert.Equal(AnaShare, payments.Where(p => !p.GetProperty("voided").GetBoolean()).Sum(p => p.GetProperty("cents").GetInt32()));
    }

    [Fact]
    public async Task Reset_puts_the_seed_back()
    {
        await Pay("a-01", 5_000);
        await _desk.PatchAsJsonAsync($"{Maple}/appointments/a-03", new { status = "arrived", version = 1 });

        Assert.Equal(HttpStatusCode.NoContent, (await _desk.PostAsync("/api/demo/reset", null)).StatusCode);

        var (_, payments) = await Ana();
        Assert.Empty(payments);
        var day = await (await _desk.GetAsync($"{Maple}/schedule?date=2026-11-17")).Json();
        var grace = day.GetProperty("appointments").EnumerateArray().Single(a => a.GetProperty("id").GetString() == "a-03");
        Assert.Equal("confirmed", grace.GetProperty("status").GetString());
    }
}
