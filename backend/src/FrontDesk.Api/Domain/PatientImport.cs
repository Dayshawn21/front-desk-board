namespace FrontDesk.Api.Domain;

// Importing patients from an old system's export (docs/specs/patient-import.md).

// Which patient an old system's ID became. It's what makes importing a file
// twice safe. A table, not a column on Patient: one person can have had two
// records in the old system, so two IDs.
public class PatientImportId
{
    public required string PracticeId { get; init; }
    public required string ExternalId { get; init; } // compared exactly, case included
    public required string PatientId { get; init; }
}

public enum ImportDecision
{
    SamePerson, // as SamePatientId or the row on SameLine
    DifferentPerson,
    Skip,
}

// One row of the file, as text, with the person's decision if they've made one.
public record PatientImportRow(
    int Line, string? ExternalId, string? FirstName, string? LastName, string? Phone, string? DateOfBirth,
    ImportDecision? Decision = null, string? SamePatientId = null, int? SameLine = null);

public enum ImportGroup
{
    Ready,
    ReadyNoDateOfBirth,
    AlreadyImported,
    MightBeDuplicate,
    NeedsFixing,
    // Where a row goes once it's decided.
    Linked,
    Skipped,
}

// Someone a row might be: a patient at the practice, or an earlier row.
public record ImportMatch(string? PatientId, int? Line, string FirstName, string LastName, string Phone, DateOnly? DateOfBirth);

public record ReviewedRow(
    int Line, ImportGroup Group, string? Message,
    string ExternalId, string FirstName, string LastName, string Phone, DateOnly? DateOfBirth,
    List<ImportMatch> Matches, ImportMatch? SameAs);

public record PatientImportReview(List<ReviewedRow> Rows)
{
    public int Count(params ImportGroup[] groups) => Rows.Count(r => groups.Contains(r.Group));

    // Nothing is saved while any row is waiting for a person.
    public bool Undecided => Count(ImportGroup.NeedsFixing, ImportGroup.MightBeDuplicate) > 0;
}

// Judges every row, for the review and again for the import, so the two can't
// disagree. No database and no clock: it's given what it needs.
public static class PatientImportRules
{
    public const int MaxRows = 500;
    public const string DemoPhonesOnly = "This demo only takes made-up patients. Use a phone number from 555-0100 to 555-0199.";

    public static PatientImportReview Review(
        IReadOnlyList<PatientImportRow> rows, DateOrder order, DateOnly today, bool demo,
        IReadOnlyList<Patient> patients, IReadOnlySet<string> importedIds)
    {
        var reviewed = new List<ReviewedRow>(rows.Count);
        var firstWithId = new Dictionary<string, PatientImportRow>(StringComparer.Ordinal);
        // Who a later row might be: the practice's patients, then this file's.
        var people = patients
            .Select(p => new ImportMatch(p.Id, null, p.FirstName, p.LastName, p.Phone, p.DateOfBirth)).ToList();

        foreach (var sent in rows)
        {
            var row = sent with
            {
                ExternalId = (sent.ExternalId ?? "").Trim(),
                FirstName = (sent.FirstName ?? "").Trim(),
                LastName = (sent.LastName ?? "").Trim(),
                Phone = (sent.Phone ?? "").Trim(),
                DateOfBirth = (sent.DateOfBirth ?? "").Trim(),
            };
            var result = Judge(row);
            reviewed.Add(result);
            if (result.Group is ImportGroup.Ready or ImportGroup.ReadyNoDateOfBirth or ImportGroup.MightBeDuplicate or ImportGroup.Linked)
            {
                people.Add(new ImportMatch(null, row.Line, row.FirstName, row.LastName, row.Phone, result.DateOfBirth));
            }
        }
        return new PatientImportReview(reviewed);

        ReviewedRow Judge(PatientImportRow row)
        {
            ReviewedRow As(ImportGroup group, string? message = null, DateOnly? born = null, List<ImportMatch>? matches = null, ImportMatch? sameAs = null) =>
                new(row.Line, group, message, row.ExternalId!, row.FirstName!, row.LastName!, row.Phone!, born, matches ?? [], sameAs);

            if (row.Decision == ImportDecision.Skip) return As(ImportGroup.Skipped);

            var id = row.ExternalId!;
            if (!IsText(id, 64)) return As(ImportGroup.NeedsFixing, "Enter the old system's ID, up to 64 characters.");
            // Before the other checks: a row fixed by hand last time is still
            // wrong in the original file, but there's nothing left to fix.
            if (importedIds.Contains(id)) return As(ImportGroup.AlreadyImported);

            if (firstWithId.TryGetValue(id, out var first))
            {
                return SameDetails(first, row)
                    ? As(ImportGroup.Skipped, $"The same as line {first.Line}.")
                    : As(ImportGroup.NeedsFixing, $"This ID is also on line {first.Line}, with different details. Skip one of them.");
            }
            firstWithId.Add(id, row);

            if (!IsText(row.FirstName!, 50)) return As(ImportGroup.NeedsFixing, "Enter a first name, up to 50 characters.");
            if (!IsText(row.LastName!, 50)) return As(ImportGroup.NeedsFixing, "Enter a last name, up to 50 characters.");
            if (!IsText(row.Phone!, 30) || row.Phone!.Count(char.IsAsciiDigit) < 7)
            {
                return As(ImportGroup.NeedsFixing, "Enter a phone number with at least 7 digits, up to 30 characters.");
            }
            if (demo && !IsFictional(row.Phone!)) return As(ImportGroup.NeedsFixing, DemoPhonesOnly);

            DateOnly? born = null;
            if (row.DateOfBirth != "")
            {
                born = ImportDates.Read(row.DateOfBirth!, order, today);
                if (born is null)
                {
                    return As(ImportGroup.NeedsFixing, "Enter the date of birth with a four-digit year, or leave it blank.");
                }
            }

            var person = new ImportPerson(row.FirstName!, row.LastName!, born);
            var matches = people
                .Where(p => PatientMatching.MightBeSamePerson(person, new ImportPerson(p.FirstName, p.LastName, p.DateOfBirth))).ToList();
            if (matches.Count > 0 && row.Decision != ImportDecision.DifferentPerson)
            {
                // "Same person" counts only if it names one of the matches.
                var sameAs = row.Decision != ImportDecision.SamePerson ? null : matches.FirstOrDefault(m =>
                    m.PatientId is not null ? m.PatientId == row.SamePatientId : m.Line == row.SameLine);
                return sameAs is null
                    ? As(ImportGroup.MightBeDuplicate, "Is this someone you already have?", born, matches)
                    : As(ImportGroup.Linked, null, born, matches, sameAs);
            }
            return As(born is null ? ImportGroup.ReadyNoDateOfBirth : ImportGroup.Ready, null, born, matches);
        }
    }

    // Not blank, not too long, and no control characters (PostgreSQL can't
    // store a NUL, and none of them belong in a name).
    private static bool IsText(string value, int max) =>
        value.Length > 0 && value.Length <= max && !value.Any(char.IsControl);

    // 555-0100 to 555-0199, reserved for fiction, with or without an area code.
    private static bool IsFictional(string phone)
    {
        var digits = string.Concat(phone.Where(char.IsAsciiDigit));
        if (digits.Length == 11 && digits[0] == '1') digits = digits[1..];
        if (digits.Length == 10) digits = digits[3..];
        return digits.Length == 7 && digits.StartsWith("55501", StringComparison.Ordinal);
    }

    private static bool SameDetails(PatientImportRow a, PatientImportRow b) =>
        (a.FirstName, a.LastName, a.Phone, a.DateOfBirth) == (b.FirstName, b.LastName, b.Phone, b.DateOfBirth);
}
