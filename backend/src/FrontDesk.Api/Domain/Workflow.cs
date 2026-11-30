namespace FrontDesk.Api.Domain;

using static AppointmentStatus;

public record StatusAction(string Label, AppointmentStatus Status, Permission Permission);

// Port of src/lib/workflow.ts, plus StatusChange: the server's check that a
// requested status change is one the board can actually make.
public static class Workflow
{
    public static StatusAction? NextAction(AppointmentStatus status) => status switch
    {
        Scheduled => new("Mark confirmed", Confirmed, Permission.Confirm),
        Confirmed => new("Check in", Arrived, Permission.CheckIn),
        Arrived => new("Seat in chair", InChair, Permission.Seat),
        InChair => new("Check out", Completed, Permission.CheckOut),
        _ => null,
    };

    // One step back, to fix a mistake. Undoing needs the same permission as
    // the step, except reopening a checked-out visit (billing may have started).
    public static StatusAction? PreviousAction(AppointmentStatus status) => status switch
    {
        Confirmed => new("Undo confirm", Scheduled, Permission.Confirm),
        Arrived => new("Undo check-in", Confirmed, Permission.CheckIn),
        InChair => new("Undo seating", Arrived, Permission.Seat),
        Completed => new("Reopen visit", InChair, Permission.ReopenCheckout),
        NoShow => new("Undo no-show", Confirmed, Permission.NoShow),
        _ => null,
    };

    private static bool IsExpected(AppointmentStatus status) => status is Scheduled or Confirmed;

    // Cancelling is only for visits that haven't started. It's a status, not
    // a delete: the record stays for history.
    public static StatusAction? CancelAction(AppointmentStatus status) =>
        IsExpected(status) ? new("Cancel visit", Cancelled, Permission.Cancel) : null;

    // A no-show is for an expected visit once its start time has passed.
    public static StatusAction? NoShowAction(AppointmentStatus status, DateTime start, DateTime now) =>
        IsExpected(status) && start < now ? new("Mark no-show", NoShow, Permission.NoShow) : null;

    // Minutes late for an expected visit whose start has passed; null otherwise.
    public static int? MinutesLate(AppointmentStatus status, DateTime start, DateTime now)
    {
        var late = (int)Math.Floor((now - start).TotalMinutes);
        return IsExpected(status) && late > 0 ? late : null;
    }

    // The permission a status change needs, or null if the board can't make
    // it at all. Covers every change the React app sends (src/lib/statusChange.ts):
    // a step forward, a step back, cancel and its undo (restore), no-show and
    // its undo (back to exactly the status it had, scheduled or confirmed).
    public static Permission? StatusChange(AppointmentStatus from, AppointmentStatus to, DateTime start, DateTime now)
    {
        if (NextAction(from) is { } next && next.Status == to) return next.Permission;
        if (PreviousAction(from) is { } back && back.Status == to) return back.Permission;
        if (to == Cancelled) return CancelAction(from)?.Permission;
        if (to == NoShow) return NoShowAction(from, start, now)?.Permission;
        if (from == Cancelled && IsExpected(to)) return Permission.Cancel;
        if (from == NoShow && IsExpected(to)) return Permission.NoShow;
        return null;
    }
}
