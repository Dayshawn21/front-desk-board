namespace FrontDesk.Api.Domain;

// What the import compares when it looks for duplicates.
public record ImportPerson(string FirstName, string LastName, DateOnly? DateOfBirth);

// Could two records be the same person? (docs/specs/patient-import.md,
// criterion 9.) It only raises the question; a person answers it.
public static class PatientMatching
{
    public static bool MightBeSamePerson(ImportPerson a, ImportPerson b) =>
        throw new NotImplementedException("Criterion 9 in docs/specs/patient-import.md.");
}
