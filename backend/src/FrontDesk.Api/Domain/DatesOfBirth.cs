using System.Globalization;

namespace FrontDesk.Api.Domain;

// A date of birth typed at sign-up (docs/specs/patient-dob.md), checked like
// src/lib/dob.ts: "YYYY-MM-DD", a real date, not after the demo's today, and
// no more than 120 years before it. A date only, so no time zone can move it.
public static class DatesOfBirth
{
    public const int MaxAge = 120;
    public const string Problem = "Enter your date of birth.";

    public static DateOnly? Parse(string? value, DateOnly today)
    {
        if (!DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dob))
        {
            return null;
        }
        return dob <= today && dob >= today.AddYears(-MaxAge) ? dob : null;
    }
}
