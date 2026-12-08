using FrontDesk.Api.Domain;

namespace FrontDesk.Api.Tests.Domain;

// The server-side cases of src/lib/billing.test.ts.
public class BillingTests
{
    private static Fee Item(FeeCategory category, int cents, string procedure = "x") => new()
    {
        Id = $"f-{procedure}-{cents}",
        PracticeId = "maple",
        Procedure = procedure,
        Name = procedure,
        Category = category,
        Cents = cents,
    };

    private static InsuranceCoverage Plan(int preventive, int basic, int major, int remaining = 150_000) => new()
    {
        Percent = new() { Preventive = preventive, Basic = basic, Major = major },
        AnnualMaxCents = 150_000,
        RemainingCents = remaining,
    };

    [Fact]
    public void Self_pay_owes_the_whole_total()
    {
        var estimate = Billing.EstimateVisit([Item(FeeCategory.Basic, 19_500)], null);
        Assert.Equal(new Estimate(19_500, 0, 0, 19_500, false), estimate);
    }

    [Fact]
    public void Each_category_is_covered_at_its_own_share()
    {
        var estimate = Billing.EstimateVisit(
            [Item(FeeCategory.Preventive, 10_000), Item(FeeCategory.Basic, 10_000), Item(FeeCategory.Major, 10_000)],
            Plan(100, 80, 50));
        Assert.Equal(23_000, estimate.InsuranceCents);
        Assert.Equal(7_000, estimate.PatientCents);
    }

    [Fact]
    public void Fractions_of_a_cent_land_on_the_patients_side()
    {
        // 70% of 333 is 233.1: the plan pays 233, the patient 100.
        var estimate = Billing.EstimateVisit([Item(FeeCategory.Basic, 333)], Plan(100, 70, 50));
        Assert.Equal(233, estimate.InsuranceCents);
        Assert.Equal(100, estimate.PatientCents);
    }

    [Fact]
    public void The_plan_pays_no_more_than_its_remaining_benefit()
    {
        var estimate = Billing.EstimateVisit([Item(FeeCategory.Preventive, 25_000)], Plan(100, 80, 50, remaining: 6_000));
        Assert.Equal(25_000, estimate.CoveredCents);
        Assert.Equal(6_000, estimate.InsuranceCents);
        Assert.Equal(19_000, estimate.PatientCents);
        Assert.True(estimate.MaximumReached);
    }

    [Fact]
    public void Balance_ignores_voided_payments_and_never_goes_below_zero()
    {
        Payment Paid(int cents, bool voided = false) => new()
        {
            Id = $"pay-{cents}",
            PracticeId = "maple",
            AppointmentId = "a-01",
            Cents = cents,
            Method = PaymentMethod.Card,
            RecordedAt = DateTimeOffset.UnixEpoch,
            Voided = voided,
        };

        Assert.Equal(15_000, Billing.BalanceDue(19_000, [Paid(4_000), Paid(5_000, voided: true)]));
        Assert.Equal(0, Billing.BalanceDue(1_000, [Paid(4_000)]));
    }

    [Fact]
    public void Line_items_come_from_the_practice_fee_list_and_skip_missing_fees()
    {
        var fees = new[]
        {
            Item(FeeCategory.Preventive, 11_000, "routine-cleaning"),
            Item(FeeCategory.Preventive, 7_500, "bitewing-xrays"),
        };
        var items = Billing.LineItemsFor(AppointmentType.Cleaning, fees);
        Assert.Equal(["routine-cleaning", "bitewing-xrays"], items.Select(i => i.Procedure));
    }
}
