namespace FrontDesk.Api.Domain;

public record OpenTime(string ChairId, DateTime Start, DateTime End);

// Port of src/lib/slots.ts (findOpenSlots) and patientTimes in
// src/lib/patientBooking.ts: the times a patient can book today. Slots
// start on the 15-minute grid counted from opening time, at or after "now"
// (rounded up), must end by closing, and each start time is listed once, in
// the first free chair in the practice's chair order. Cancelled visits
// don't hold a chair. Nothing for another day.
public static class OpenTimes
{
    private const int StepMinutes = 15;

    // What a patient can book for themselves, and how long each takes.
    // Fillings and crowns are planned with the dentist and booked by the desk.
    public static readonly IReadOnlyDictionary<AppointmentType, int> PatientVisits = new Dictionary<AppointmentType, int>
    {
        [AppointmentType.Cleaning] = 60,
        [AppointmentType.Exam] = 30,
        [AppointmentType.Consult] = 30,
        [AppointmentType.Emergency] = 30,
    };

    public static List<OpenTime> For(
        Practice practice, DateOnly date, IReadOnlyList<Chair> chairs, IEnumerable<Appointment> appointments,
        int durationMinutes, DateTime now)
    {
        if (DateOnly.FromDateTime(now) != date || durationMinutes <= 0) return [];

        var open = Minutes(practice.OpenTime);
        var close = Minutes(practice.CloseTime);
        var from = Math.Max(open, now.Hour * 60 + now.Minute); // like now.slice(11, 16)
        var firstStart = open + (int)Math.Ceiling((from - open) / (double)StepMinutes) * StepMinutes;

        var active = appointments.Where(a => a.Status != AppointmentStatus.Cancelled).ToList();
        var day = date.ToDateTime(TimeOnly.MinValue);

        var times = new List<OpenTime>();
        for (var start = firstStart; start + durationMinutes <= close; start += StepMinutes)
        {
            var slotStart = day.AddMinutes(start);
            var slotEnd = day.AddMinutes(start + durationMinutes);
            var chair = chairs.FirstOrDefault(c =>
                !active.Any(a => a.ChairId == c.Id && Overlap.RangesOverlap(a.Start, a.End, slotStart, slotEnd)));
            if (chair is not null) times.Add(new(chair.Id, slotStart, slotEnd));
        }
        return times;
    }

    private static int Minutes(TimeOnly time) => time.Hour * 60 + time.Minute;
}
