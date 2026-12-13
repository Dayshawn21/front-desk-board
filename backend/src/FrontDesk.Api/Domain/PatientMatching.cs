using System.Text;

namespace FrontDesk.Api.Domain;

// What the import compares when it looks for duplicates.
public record ImportPerson(string FirstName, string LastName, DateOnly? DateOfBirth);

// Could two records be the same person? (docs/specs/patient-import.md,
// criterion 9.) It only raises the question; a person answers it.
public static class PatientMatching
{
    public static bool MightBeSamePerson(ImportPerson a, ImportPerson b)
    {
        // Different last names: never ask.
        if (Simplify(a.LastName) != Simplify(b.LastName)) return false;

        // Both birthdays known: they decide it.
        if (a.DateOfBirth is not null && b.DateOfBirth is not null)
        {
            return a.DateOfBirth == b.DateOfBirth;
        }

        // A birthday is missing: ask only if the first names match too.
        return Simplify(a.FirstName) == Simplify(b.FirstName);
    }

    // "O'Brien", "OBRIEN" and "o brien" all become "OBRIEN".
    private static string Simplify(string name)
    {
        // Splits "á" into "a" and a separate accent mark.
        var split = name.Normalize(NormalizationForm.FormD);

        // Keeps letters and digits of any alphabet; drops accent marks,
        // spaces and punctuation.
        var letters = split.Where(char.IsLetterOrDigit);

        return string.Concat(letters).ToUpperInvariant();
    }
}
