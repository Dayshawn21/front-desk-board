namespace FrontDesk.Api.Domain;

// Port of src/lib/overlap.ts. Same rules, same tests
// (tests/FrontDesk.Api.Tests/Domain/OverlapTests.cs mirrors overlap.test.ts).
public static class Overlap
{
    // Ranges are half-open, [start, end): a visit ending at 10:00 and one
    // starting at 10:00 do not overlap.
    public static bool RangesOverlap(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd)
    {
        CheckRange(aStart, aEnd);
        CheckRange(bStart, bEnd);
        return aStart < bEnd && bStart < aEnd;
    }

    public static bool RangesOverlap(Appointment a, Appointment b) =>
        RangesOverlap(a.Start, a.End, b.Start, b.End);

    // Maps each conflicting appointment id to the ids it overlaps.
    // Rules: same chair only; cancelled visits never conflict.
    public static Dictionary<string, List<string>> FindConflicts(IReadOnlyList<Appointment> appointments)
    {
        var active = appointments.Where(a => a.Status != AppointmentStatus.Cancelled).ToList();
        var conflicts = new Dictionary<string, List<string>>();

        void Link(string from, string to)
        {
            if (!conflicts.TryGetValue(from, out var list))
            {
                list = [];
                conflicts[from] = list;
            }
            list.Add(to);
        }

        for (var i = 0; i < active.Count; i++)
        {
            for (var j = i + 1; j < active.Count; j++)
            {
                var a = active[i];
                var b = active[j];
                if (a.ChairId == b.ChairId && RangesOverlap(a, b))
                {
                    Link(a.Id, b.Id);
                    Link(b.Id, a.Id);
                }
            }
        }

        return conflicts;
    }

    private static void CheckRange(DateTime start, DateTime end)
    {
        if (end <= start)
        {
            throw new ArgumentException($"Invalid range: {start:s} to {end:s}");
        }
    }
}
