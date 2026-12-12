using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Claims;
using FrontDesk.Api.Auth;
using FrontDesk.Api.Data;
using FrontDesk.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Endpoints;

// ── Request bodies (the same shapes src/api/schedule.ts sends) ──

public record NewAppointmentRequest(string PatientId, string ChairId, DateTime Start, DateTime End, AppointmentType Type);

// A checklist patch names only the boxes it changes; the server merges them,
// so two people ticking different boxes at once never undo each other.
public record ChecklistPatch(bool? InsuranceVerified, bool? FormsComplete, bool? MedicalHistoryReviewed, bool? CopayCollected);

// A patch that changes status, notes or the cancel reason overwrites them,
// so it sends the version it was based on; an old version gets a 409.
public record AppointmentPatch(
    AppointmentStatus? Status,
    string? Notes,
    CancelReason? CancelReason,
    ChecklistPatch? Checklist,
    int? Version);

// Moving a visit within the same day. Restore is Undo of a move: put it back
// even if that place overlaps another visit now.
public record MoveRequest(string ChairId, DateTime Start, bool Restore = false, int? Version = null);

public record ScheduleDay(
    Practice Practice,
    DateOnly Date,
    List<Chair> Chairs,
    List<Patient> Patients,
    List<Appointment> Appointments,
    List<Fee> Fees, // this practice's fee list
    List<Payment> Payments); // payments for this day's visits, voided ones included

// A payment at checkout (pretend only: nothing is charged).
public record NewPaymentRequest(int Cents, PaymentMethod Method);

public static class ScheduleEndpoints
{
    public static void MapScheduleEndpoints(this IEndpointRouteBuilder app)
    {
        // Every route here needs sign-in (401 without it) and a role and
        // practice (403). The descriptions and responses feed the Swagger page.
        var api = app.MapGroup("/api").RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        api.MapGet("/me", (ClaimsPrincipal principal) => CurrentUser.From(principal))
            .WithTags("Staff").WithSummary("Who is signed in: id, name, role and practice");

        api.MapGet("/practices", async (ClaimsPrincipal principal, FrontDeskDb db) =>
        {
            var user = CurrentUser.From(principal);
            var practices = await db.Practices.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
            return practices.Where(p => user.CanUse(p.Id));
        })
            .WithTags("Staff")
            .WithSummary("The practices this person can open")
            .WithDescription("Staff see their own practice; the office manager sees every practice.");

        // The board's "Reset demo data": puts the seed back for everyone.
        // Wipes every practice's data back to the seed, so it's off unless
        // Demo:AllowReset turns it on: on in Development (local runs) and the
        // tests, off in appsettings.json, so off in Production (AWS) unless
        // a demo deployment asks for it (deploy.ps1 -AllowReset).
        api.MapPost("/demo/reset", (IConfiguration config, FrontDeskDb db) =>
        {
            if (!config.GetValue("Demo:AllowReset", false))
            {
                return Problem(StatusCodes.Status404NotFound, "Resetting the demo data is turned off on this server.");
            }
            // Patient accounts, sessions, links, mail and counts go too; in Demo
            // mode the seed patients' logins come back.
            Seed.Reset(db, demoLogins: (config["Auth:Mode"] ?? "Demo").Equals("Demo", StringComparison.OrdinalIgnoreCase));
            return Results.NoContent();
        })
            .WithTags("Demo")
            .WithSummary("Reset demo data: put every practice back to the seed")
            .WithDescription("Only where Demo:AllowReset is on; otherwise 404.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        var practice = api.MapGroup("/practices/{practiceId}").AddEndpointFilter(async (ctx, next) =>
        {
            // Tenant check for every route under a practice.
            var user = CurrentUser.From(ctx.HttpContext.User);
            var practiceId = (string)ctx.HttpContext.GetRouteValue("practiceId")!;
            return user.CanUse(practiceId)
                ? await next(ctx)
                : Problem(StatusCodes.Status403Forbidden, "You can't open another practice's schedule.");
        });

        practice.MapGet("/schedule", GetSchedule)
            .WithTags("Schedule")
            .WithSummary("One day's schedule: chairs, patients, visits, fees and payments")
            .WithDescription("practiceId: maple or riverbend. date: YYYY-MM-DD (the demo's day is 2026-11-17).")
            .Produces<ScheduleDay>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        practice.MapPost("/appointments", CreateAppointment)
            .WithTags("Appointments")
            .WithSummary("Book a visit")
            .WithDescription("Times are the practice's wall-clock time, with no time zone. " +
                "409 if the chair is taken (back to back is fine); 400 outside opening hours.")
            .Produces<Appointment>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        practice.MapPatch("/appointments/{appointmentId}", UpdateAppointment)
            .WithTags("Appointments")
            .WithSummary("Change a visit's status, notes, cancel reason or checklist")
            .WithDescription("A status, notes or cancel-reason change must send the version it was based on: " +
                "400 without one, 409 with the current visit if someone changed it first. Only real workflow " +
                "steps are allowed (409 otherwise), and each needs its role's permission (403). Checklist " +
                "boxes merge one by one and need no version.")
            .Produces<Appointment>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        practice.MapPost("/appointments/{appointmentId}/move", MoveAppointment)
            .WithTags("Appointments")
            .WithSummary("Move a visit that hasn't checked in to another time or chair, the same day")
            .WithDescription("409 if the new place is taken or the visit has checked in. restore: true is Undo " +
                "of a move and puts it back even if that overlaps now.")
            .Produces<Appointment>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        practice.MapPost("/appointments/{appointmentId}/payments", RecordPayment)
            .WithTags("Billing")
            .WithSummary("Record a payment at checkout (pretend: nothing is charged)")
            .WithDescription("The balance comes from the server's fee list and the patient's plan. " +
                "409 before checkout; 400 for $0, more than the balance, or an unknown method.")
            .Produces<Payment>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        practice.MapPost("/payments/{paymentId}/void", VoidPayment)
            .WithTags("Billing")
            .WithSummary("Undo a payment")
            .Produces<Payment>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        practice.MapPatientImport();
    }

    private static async Task<IResult> GetSchedule(string practiceId, DateOnly date, FrontDeskDb db)
    {
        var practice = await db.Practices.AsNoTracking().FirstOrDefaultAsync(p => p.Id == practiceId);
        if (practice is null) return Problem(StatusCodes.Status404NotFound, $"Unknown practice: {practiceId}");

        var dayStart = date.ToDateTime(TimeOnly.MinValue);
        var dayEnd = dayStart.AddDays(1);

        var appointments = await db.Appointments.AsNoTracking()
            .Where(a => a.PracticeId == practiceId && a.Start >= dayStart && a.Start < dayEnd)
            .OrderBy(a => a.Start).ThenBy(a => a.Id)
            .ToListAsync();
        var visitIds = appointments.Select(a => a.Id).ToList();
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.PracticeId == practiceId && visitIds.Contains(p.AppointmentId))
            .ToListAsync();

        return Results.Ok(new ScheduleDay(
            practice,
            date,
            await db.Chairs.AsNoTracking().Where(c => c.PracticeId == practiceId).OrderBy(c => c.Id).ToListAsync(),
            await db.Patients.AsNoTracking().Where(p => p.PracticeId == practiceId).OrderBy(p => p.Id).ToListAsync(),
            appointments,
            await db.Fees.AsNoTracking().Where(f => f.PracticeId == practiceId).OrderBy(f => f.Id).ToListAsync(),
            payments.OrderBy(p => p.RecordedAt).ToList()));
    }

    // Records a payment for a checked-out visit and ticks "Copay collected"
    // in the same save. The balance comes from the server's own fee list and
    // the patient's plan, never from what the browser says is owed.
    private static async Task<IResult> RecordPayment(
        string practiceId, string appointmentId, NewPaymentRequest input,
        ClaimsPrincipal principal, FrontDeskDb db)
    {
        var user = CurrentUser.From(principal);
        if (!user.Can(Permission.RecordPayment)) return Forbidden("take payments");
        if (!Enum.IsDefined(input.Method)) return Problem(StatusCodes.Status400BadRequest, "Choose card, cash or other.");
        if (input.Cents <= 0) return Problem(StatusCodes.Status400BadRequest, "Enter an amount more than $0.00.");

        // Reading the balance and adding the payment happen as one step, so
        // two desks paying at once can't both collect the same balance.
        return await Serializable(db, PaymentConflict, async () =>
        {
            var appt = await db.Appointments.FirstOrDefaultAsync(a => a.Id == appointmentId && a.PracticeId == practiceId);
            if (appt is null) return Problem(StatusCodes.Status404NotFound, $"Appointment not found: {appointmentId}");
            if (appt.Status != AppointmentStatus.Completed)
            {
                return Problem(StatusCodes.Status409Conflict, "Check the patient out before taking payment.");
            }

            var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == appt.PatientId && p.PracticeId == practiceId);
            var fees = await db.Fees.AsNoTracking().Where(f => f.PracticeId == practiceId).ToListAsync();
            var share = Billing.EstimateVisit(Billing.LineItemsFor(appt.Type, fees), patient?.Insurance).PatientCents;
            var balance = Billing.BalanceDue(share, await db.Payments.Where(p => p.AppointmentId == appt.Id).ToListAsync());
            if (balance == 0) return Problem(StatusCodes.Status400BadRequest, "Nothing to collect for this visit.");
            if (input.Cents > balance)
            {
                return Problem(StatusCodes.Status400BadRequest,
                    $"That's more than the ${(balance / 100m).ToString("N2", CultureInfo.InvariantCulture)} balance.");
            }

            var payment = new Payment
            {
                Id = $"pay-{Guid.NewGuid():N}"[..16],
                PracticeId = practiceId,
                AppointmentId = appt.Id,
                Cents = input.Cents,
                Method = input.Method,
                RecordedAt = DateTimeOffset.UtcNow, // the real time, not the demo clock
                TickedCopay = !appt.Checklist.CopayCollected,
            };
            db.Payments.Add(payment);
            appt.Checklist.CopayCollected = true;
            await db.SaveChangesAsync();
            return Results.Created($"/api/practices/{practiceId}/payments/{payment.Id}", payment);
        });
    }

    private const string PaymentConflict =
        "Another payment for this visit was saved at the same moment, so this one wasn't. Check the balance, then try again.";

    // The one way every write that checks before it saves (booking, moving,
    // restoring a cancelled visit, status and notes, payments) runs: the
    // check and the write in one serializable transaction, which commits
    // only if no other transaction changed what it read. When the database
    // refuses (Postgres reports a serialization failure; SQLite takes the
    // write lock up front, so a second writer waits or fails; the Version
    // concurrency token catches a stale row), nothing is saved and the caller
    // gets onConflict's answer, or a 409 with conflictMessage. A result other
    // than 2xx rolls back.
    internal static async Task<IResult> Serializable(
        FrontDeskDb db, string conflictMessage, Func<Task<IResult>> work, Func<Task<IResult>>? onConflict = null)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var result = await work();
            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 }) await tx.CommitAsync();
            return result;
        }
        catch (Exception ex) when (IsDatabaseRefusal(ex))
        {
            db.ChangeTracker.Clear();
            return onConflict is null ? Problem(StatusCodes.Status409Conflict, conflictMessage) : await onConflict();
        }
    }

    // The database refused the write. It can arrive wrapped: Npgsql's default
    // execution strategy counts a serialization failure as "transient" and
    // rethrows it inside an InvalidOperationException, so look down the chain.
    internal static bool IsDatabaseRefusal(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is DbUpdateException or DbException) return true;
        }
        return false;
    }

    // Undo for a payment: marks it voided (the record stays) and unticks
    // "Copay collected" only if this payment ticked it and no other payment
    // for the visit still stands. A real system would refund the charge.
    private static async Task<IResult> VoidPayment(
        string practiceId, string paymentId, ClaimsPrincipal principal, FrontDeskDb db)
    {
        var user = CurrentUser.From(principal);
        if (!user.Can(Permission.RecordPayment)) return Forbidden("undo payments");

        // One step, like recording: a void racing another payment for the
        // visit can't untick "Copay collected" while that payment stands.
        return await Serializable(db, PaymentConflict, async () =>
        {
            var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId && p.PracticeId == practiceId);
            if (payment is null) return Problem(StatusCodes.Status404NotFound, $"Payment not found: {paymentId}");
            if (payment.Voided) return Problem(StatusCodes.Status409Conflict, "That payment was already undone.");

            payment.Voided = true;
            var otherPaid = await db.Payments.AnyAsync(p =>
                p.AppointmentId == payment.AppointmentId && p.Id != payment.Id && !p.Voided);
            var appt = await db.Appointments.FirstOrDefaultAsync(a => a.Id == payment.AppointmentId && a.PracticeId == practiceId);
            if (appt is not null && payment.TickedCopay && !otherPaid) appt.Checklist.CopayCollected = false;

            await db.SaveChangesAsync();
            return Results.Ok(payment);
        });
    }

    private static async Task<IResult> CreateAppointment(
        string practiceId, NewAppointmentRequest input, ClaimsPrincipal principal, FrontDeskDb db)
    {
        var user = CurrentUser.From(principal);
        if (!user.Can(Permission.Book)) return Forbidden("book visits");
        if (!IsWallClock(input.Start) || !IsWallClock(input.End)) return WallClockProblem();

        // Tenant checks: the patient and chair must belong to this practice.
        var practice = await db.Practices.FindAsync(practiceId);
        var patient = await db.Patients.FirstOrDefaultAsync(p => p.Id == input.PatientId && p.PracticeId == practiceId);
        var chair = await db.Chairs.FirstOrDefaultAsync(c => c.Id == input.ChairId && c.PracticeId == practiceId);
        if (practice is null || patient is null || chair is null)
        {
            return Problem(StatusCodes.Status404NotFound, "Patient or chair not found in this practice.");
        }

        if (!WithinHours(practice, input.Start, input.End))
        {
            return Problem(StatusCodes.Status400BadRequest, "That time is outside opening hours.");
        }

        // Booking, moving and restoring all check the chair and then write, so
        // all three run the check and the write in one serializable transaction
        // (see Serializable): two desks can't both take the same slot.
        var taken = $"That time was just booked in {chair.Name}. Pick another time.";
        return await Serializable(db, taken, async () =>
        {
            if (await SlotTaken(db, practiceId, input.ChairId, input.Start, input.End, exceptId: null))
            {
                return Problem(StatusCodes.Status409Conflict, taken);
            }

            var appointment = new Appointment
            {
                Id = $"b-{Guid.NewGuid():N}"[..14],
                PracticeId = practiceId,
                PatientId = input.PatientId,
                ChairId = input.ChairId,
                Start = input.Start,
                End = input.End,
                Type = input.Type,
            };
            db.Appointments.Add(appointment);
            await db.SaveChangesAsync();
            return Results.Created($"/api/practices/{practiceId}/appointments/{appointment.Id}", appointment);
        });
    }

    private static async Task<IResult> UpdateAppointment(
        string practiceId, string appointmentId, AppointmentPatch patch,
        ClaimsPrincipal principal, FrontDeskDb db, TimeProvider clock)
    {
        var user = CurrentUser.From(principal);

        // Status, notes and the cancel reason overwrite, so they must say which
        // version they're based on: without it, nothing stops a save from an
        // old screen wiping out someone else's change. Checklist ticks merge
        // box by box, so they need none.
        var overwrites = patch.Status is not null || patch.Notes is not null || patch.CancelReason is not null;
        if (overwrites && patch.Version is null) return VersionRequired();
        if (patch.Checklist is not null && !user.Can(Permission.EditChecklist)) return Forbidden("edit the check-in checklist");

        return await Serializable(db, ScheduleConflict, async () =>
        {
            // Tenant check: a visit in another practice is treated as not found.
            var appt = await db.Appointments.FirstOrDefaultAsync(a => a.Id == appointmentId && a.PracticeId == practiceId);
            if (appt is null) return Problem(StatusCodes.Status404NotFound, $"Appointment not found: {appointmentId}");
            if (patch.Version is { } version && version != appt.Version) return VisitChanged(appt);

            var status = patch.Status ?? appt.Status;
            if (status != appt.Status)
            {
                var now = clock.GetLocalNow().DateTime;
                var needed = Workflow.StatusChange(appt.Status, status, appt.Start, now);
                if (needed is null)
                {
                    return Problem(StatusCodes.Status409Conflict, $"A visit that's {Label(appt.Status)} can't be marked {Label(status)}.");
                }
                if (!user.Can(needed.Value)) return Forbidden($"mark a visit {Label(status)}");

                // Restoring a cancelled visit: its time may have been booked since.
                if (appt.Status == AppointmentStatus.Cancelled &&
                    await SlotTaken(db, practiceId, appt.ChairId, appt.Start, appt.End, appt.Id))
                {
                    var chair = await db.Chairs.FindAsync(appt.ChairId);
                    return Problem(StatusCodes.Status409Conflict,
                        $"That time is already booked in {chair?.Name ?? "this chair"}, so the visit can't be restored.");
                }
            }

            // The cancel reason belongs to a cancelled visit only. Cancelling
            // must say why; a visit that's already cancelled keeps its reason
            // unless a new one is sent (correcting it needs the cancel permission).
            var cancelReason = appt.CancelReason;
            if (status == AppointmentStatus.Cancelled)
            {
                if (patch.CancelReason is { } reason)
                {
                    if (appt.Status == AppointmentStatus.Cancelled && !user.Can(Permission.Cancel))
                    {
                        return Forbidden("change why a visit was cancelled");
                    }
                    cancelReason = reason;
                }
                if (cancelReason is null) return Problem(StatusCodes.Status400BadRequest, "Choose a reason to cancel this visit.");
            }
            else
            {
                if (patch.CancelReason is not null)
                {
                    return Problem(StatusCodes.Status400BadRequest, "Only a cancelled visit has a cancel reason.");
                }
                cancelReason = null;
            }

            // Apply. Fields that overwrite bump the version; checklist ticks merge.
            appt.Status = status;
            appt.CancelReason = cancelReason;
            if (patch.Notes is { } notes) appt.Notes = notes;
            if (patch.Checklist is { } c)
            {
                appt.Checklist.InsuranceVerified = c.InsuranceVerified ?? appt.Checklist.InsuranceVerified;
                appt.Checklist.FormsComplete = c.FormsComplete ?? appt.Checklist.FormsComplete;
                appt.Checklist.MedicalHistoryReviewed = c.MedicalHistoryReviewed ?? appt.Checklist.MedicalHistoryReviewed;
                appt.Checklist.CopayCollected = c.CopayCollected ?? appt.Checklist.CopayCollected;
            }
            if (overwrites) appt.Version += 1;

            await db.SaveChangesAsync();
            return Results.Ok(appt);
        }, onConflict: () => CurrentVisit(db, practiceId, appointmentId));
    }

    private static async Task<IResult> MoveAppointment(
        string practiceId, string appointmentId, MoveRequest to, ClaimsPrincipal principal, FrontDeskDb db)
    {
        var user = CurrentUser.From(principal);
        if (!user.Can(Permission.Move)) return Forbidden("move visits");
        if (!IsWallClock(to.Start)) return WallClockProblem();
        if (to.Version is null) return VersionRequired(); // a move overwrites chair and time

        return await Serializable(db, ScheduleConflict, async () =>
        {
            var appt = await db.Appointments.FirstOrDefaultAsync(a => a.Id == appointmentId && a.PracticeId == practiceId);
            if (appt is null) return Problem(StatusCodes.Status404NotFound, $"Appointment not found: {appointmentId}");
            if (to.Version != appt.Version) return VisitChanged(appt);

            var chair = await db.Chairs.FirstOrDefaultAsync(c => c.Id == to.ChairId && c.PracticeId == practiceId);
            if (chair is null) return Problem(StatusCodes.Status404NotFound, "Chair not found in this practice.");
            if (appt.Status is not (AppointmentStatus.Scheduled or AppointmentStatus.Confirmed))
            {
                return Problem(StatusCodes.Status409Conflict, "Only a visit that hasn't checked in can be moved.");
            }
            if (to.Start.Date != appt.Start.Date)
            {
                return Problem(StatusCodes.Status400BadRequest, "A visit can only move within the same day.");
            }

            var practice = (await db.Practices.FindAsync(practiceId))!;
            var end = to.Start + (appt.End - appt.Start); // the visit keeps its length
            if (!WithinHours(practice, to.Start, end))
            {
                return Problem(StatusCodes.Status400BadRequest, "That time is outside opening hours.");
            }

            if (!to.Restore && await SlotTaken(db, practiceId, to.ChairId, to.Start, end, appt.Id))
            {
                return Problem(StatusCodes.Status409Conflict, $"That time was just booked in {chair.Name}. Pick another time.");
            }

            appt.ChairId = to.ChairId;
            appt.Start = to.Start;
            appt.End = end;
            appt.Version += 1;
            await db.SaveChangesAsync();
            return Results.Ok(appt);
        });
    }

    private const string ScheduleConflict =
        "Someone else changed the schedule at the same moment, so this wasn't saved. Check the board, then try again.";

    private static IResult VersionRequired() => Problem(StatusCodes.Status400BadRequest,
        "Send the visit's version with this change, so it can't overwrite someone else's.");

    // After a refused save of a visit: answer like a stale version, with the
    // visit as it is now, so the screen can show what changed.
    private static async Task<IResult> CurrentVisit(FrontDeskDb db, string practiceId, string appointmentId)
    {
        var current = await db.Appointments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.PracticeId == practiceId);
        return current is null ? Problem(StatusCodes.Status409Conflict, ScheduleConflict) : VisitChanged(current);
    }

    // ── Helpers ──

    // Another active visit in this chair overlaps [start, end). The visit
    // being changed never blocks itself; cancelled visits don't hold a chair.
    private static Task<bool> SlotTaken(
        FrontDeskDb db, string practiceId, string chairId, DateTime start, DateTime end, string? exceptId) =>
        db.Appointments.AnyAsync(a =>
            a.PracticeId == practiceId &&
            a.ChairId == chairId &&
            a.Id != exceptId &&
            a.Status != AppointmentStatus.Cancelled &&
            a.Start < end && start < a.End); // Overlap.RangesOverlap, as SQL

    private static bool WithinHours(Practice practice, DateTime start, DateTime end) =>
        end > start &&
        start.Date == end.Date &&
        TimeOnly.FromDateTime(start) >= practice.OpenTime &&
        TimeOnly.FromDateTime(end) <= practice.CloseTime;

    // Times are practice wall-clock times with no zone, like the app sends.
    private static bool IsWallClock(DateTime value) => value.Kind == DateTimeKind.Unspecified;

    private static IResult WallClockProblem() => Problem(StatusCodes.Status400BadRequest,
        "Send times as practice local time with no time zone, like 2026-11-17T09:00:00.");

    // Like the mock's VisitChangedError: nothing was saved, and the response
    // carries the visit as it is now so the screen can show the other change.
    private static IResult VisitChanged(Appointment current) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Visit changed",
        detail: "Someone else changed this visit just now, so your change was not saved. It now shows their change: check it, then try again.",
        extensions: new Dictionary<string, object?> { ["current"] = current });

    private static IResult Forbidden(string action) =>
        Problem(StatusCodes.Status403Forbidden, $"Your role can't {action}.");

    private static IResult Problem(int status, string detail) => Results.Problem(statusCode: status, detail: detail);

    private static string Label(AppointmentStatus status) => status switch
    {
        AppointmentStatus.InChair => "in the chair",
        AppointmentStatus.NoShow => "a no-show",
        _ => status.ToString().ToLowerInvariant(),
    };
}
