using FrontDesk.Api.Data;
using FrontDesk.Api.Domain;

namespace FrontDesk.Api.Tests.Domain;

// Mirrors src/lib/overlap.test.ts, case for case.
public class OverlapTests
{
    private static (DateTime Start, DateTime End) Range(string from, string to) => (Seed.At(from), Seed.At(to));

    private static bool Overlaps((DateTime Start, DateTime End) a, (DateTime Start, DateTime End) b) =>
        Overlap.RangesOverlap(a.Start, a.End, b.Start, b.End);

    // A valid appointment with defaults; each test overrides what it cares about.
    private static Appointment Appt(
        string id, string chairId, string from, string to, AppointmentStatus status = AppointmentStatus.Scheduled) => new()
    {
        Id = id,
        PracticeId = "maple",
        PatientId = $"p-{id}",
        ChairId = chairId,
        Start = Seed.At(from),
        End = Seed.At(to),
        Type = AppointmentType.Exam,
        Status = status,
    };

    [Theory]
    [InlineData("09:00", "10:00", "09:30", "10:30", true)] // partial overlap
    [InlineData("09:00", "10:00", "10:00", "10:30", false)] // back to back
    [InlineData("10:00", "10:30", "09:00", "10:00", false)] // back to back, other order
    [InlineData("09:00", "09:30", "09:00", "10:00", true)] // same start time
    [InlineData("09:00", "10:00", "09:00", "10:00", true)] // identical
    [InlineData("09:00", "11:00", "09:30", "10:00", true)] // contained
    [InlineData("09:30", "10:00", "09:00", "11:00", true)] // contained, other order
    [InlineData("08:00", "08:30", "13:00", "14:00", false)] // far apart
    [InlineData("09:00", "10:00", "09:59", "10:30", true)] // a single minute
    public void RangesOverlap(string aFrom, string aTo, string bFrom, string bTo, bool expected)
    {
        Assert.Equal(expected, Overlaps(Range(aFrom, aTo), Range(bFrom, bTo)));
    }

    [Theory]
    [InlineData("10:00", "09:00")] // ends before it starts
    [InlineData("09:00", "09:00")] // zero length
    public void RangesOverlap_throws_on_an_invalid_range(string from, string to)
    {
        var ex = Assert.Throws<ArgumentException>(() => Overlaps(Range(from, to), Range("09:00", "10:00")));
        Assert.StartsWith("Invalid range", ex.Message);
    }

    [Fact]
    public void FindConflicts_is_empty_with_no_appointments()
    {
        Assert.Empty(Overlap.FindConflicts([]));
    }

    [Fact]
    public void FindConflicts_links_overlapping_visits_in_the_same_chair()
    {
        var result = Overlap.FindConflicts([Appt("a", "c1", "09:00", "10:00"), Appt("b", "c1", "09:30", "10:30")]);
        Assert.Equal(["b"], result["a"]);
        Assert.Equal(["a"], result["b"]);
    }

    [Fact]
    public void FindConflicts_ignores_overlaps_in_different_chairs()
    {
        Assert.Empty(Overlap.FindConflicts([Appt("a", "c1", "09:00", "10:00"), Appt("b", "c2", "09:00", "10:00")]));
    }

    [Fact]
    public void FindConflicts_ignores_cancelled_visits()
    {
        Assert.Empty(Overlap.FindConflicts(
            [Appt("a", "c1", "09:00", "10:00"), Appt("b", "c1", "09:30", "10:30", AppointmentStatus.Cancelled)]));
    }

    [Fact]
    public void FindConflicts_does_not_flag_back_to_back_visits()
    {
        Assert.Empty(Overlap.FindConflicts([Appt("a", "c1", "09:00", "10:00"), Appt("b", "c1", "10:00", "10:30")]));
    }

    [Fact]
    public void FindConflicts_lists_every_conflict_when_one_visit_overlaps_two()
    {
        var result = Overlap.FindConflicts(
        [
            Appt("long", "c1", "09:00", "11:00"),
            Appt("x", "c1", "09:15", "09:45"),
            Appt("y", "c1", "10:00", "10:30"),
        ]);
        Assert.Equal(["x", "y"], result["long"]);
        Assert.Equal(["long"], result["x"]);
        Assert.Equal(["long"], result["y"]);
    }
}
