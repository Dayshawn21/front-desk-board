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
    public static DateOnly? Read(string value, DateOrder order, DateOnly today) =>
        throw new NotImplementedException("Criteria 5 to 7 in docs/specs/patient-import.md.");
}
