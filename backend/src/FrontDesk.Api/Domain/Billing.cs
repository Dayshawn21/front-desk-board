namespace FrontDesk.Api.Domain;

public record Estimate(int TotalCents, int CoveredCents, int InsuranceCents, int PatientCents, bool MaximumReached);

// Port of the server-side half of src/lib/billing.ts: what a visit bills,
// the insurance estimate, and the balance. The server works the balance out
// from its own fee list and plan, never from what the browser says is owed.
public static class Billing
{
    // What each visit type bills, by made-up procedure key.
    private static readonly Dictionary<AppointmentType, string[]> VisitProcedures = new()
    {
        [AppointmentType.Cleaning] = ["routine-cleaning", "periodic-exam", "bitewing-xrays"],
        [AppointmentType.Exam] = ["comprehensive-exam", "full-mouth-xrays"],
        [AppointmentType.Filling] = ["tooth-colored-filling"],
        [AppointmentType.Crown] = ["porcelain-crown", "core-buildup"],
        [AppointmentType.Consult] = ["treatment-consult"],
        [AppointmentType.Emergency] = ["limited-exam", "single-xray", "pain-relief-visit"],
    };

    public static List<Fee> LineItemsFor(AppointmentType type, IEnumerable<Fee> fees)
    {
        var list = fees.ToList();
        return VisitProcedures[type].SelectMany(procedure => list.Where(f => f.Procedure == procedure)).ToList();
    }

    // Each line's insurance share is rounded DOWN to a whole cent and the
    // patient pays the rest, so the shares always add up to the total. Then
    // the plan pays no more than its remaining benefit.
    public static Estimate EstimateVisit(IEnumerable<Fee> items, InsuranceCoverage? insurance)
    {
        var list = items.ToList();
        var total = list.Sum(i => i.Cents);
        var covered = insurance is null ? 0 : list.Sum(i => i.Cents * insurance.Percent.For(i.Category) / 100);
        var remaining = Math.Max(0, insurance?.RemainingCents ?? 0);
        var insuranceCents = Math.Min(covered, remaining);
        return new(total, covered, insuranceCents, total - insuranceCents, insuranceCents < covered);
    }

    // Voided payments (undone) don't count. Never below zero.
    public static int BalanceDue(int patientCents, IEnumerable<Payment> payments) =>
        Math.Max(0, patientCents - payments.Where(p => !p.Voided).Sum(p => p.Cents));
}
