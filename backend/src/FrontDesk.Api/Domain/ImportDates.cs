using System.Globalization;

namespace FrontDesk.Api.Domain;

// How an old system's export writes a date like 3/4/1988. The person
// importing says which; only they can know.
public enum DateOrder
{
    MonthFirst,
    DayFirst,
}

// Reads a date of birth from an old system's export
// (docs/specs/patient-import.md, criteria 5 to 7).
public static class ImportDates
{
    // The date, or null when it can't be read without guessing. `today` is
    // the schedule's today (Demo:Now); DatesOfBirth.MaxAge is the oldest
    // a patient can be.
    public static DateOnly? Read(string value, DateOrder order, DateOnly today)
    {
        // Year first (1988-03-04) means the same thing in either order.
        if (DatesOfBirth.Parse(value, today) is { } yearFirst) return yearFirst;

        string[] formats = order == DateOrder.MonthFirst
            ? ["M/d/yyyy", "M-d-yyyy", "MMM d, yyyy"]
            : ["d/M/yyyy", "d-M-yyyy", "MMM d, yyyy"];

        if (DateOnly.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date <= today
            && date >= today.AddYears(-DatesOfBirth.MaxAge))
        {
            return date;
        }

        // A two-digit year, like 3/4/88: try it as 1988 and as 2088.
        var text = value.Trim();
        if (text.Length > 3 && text[^3] is '/' or '-')
        {
            var start = text[..^2]; // "3/4/"
            var year = text[^2..]; // "88"
            var in1900s = Read(start + "19" + year, order, today);
            var in2000s = Read(start + "20" + year, order, today);

            if (in1900s is null) return in2000s;
            if (in2000s is null) return in1900s;
        }

        return null; // can't read it without guessing
    }
}
