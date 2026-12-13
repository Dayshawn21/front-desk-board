using System.Security.Claims;
using FrontDesk.Api.Auth;
using FrontDesk.Api.Data;
using FrontDesk.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Endpoints;

// DateOrder has no default: guessing it would swap days and months silently.
public record PatientImportRequest(DateOrder? DateOrder, List<PatientImportRow?>? Rows);

public record PatientImportResult(int Added, int Linked, int AlreadyImported, int Skipped);

// Importing patients from an old system's export (docs/specs/patient-import.md).
// The browser reads the file; PatientImportRules judges the rows, once for the
// review and again, inside the transaction, for the import.
public static class PatientImportEndpoints
{
    // On the group that has already checked the caller can use this practice.
    public static void MapPatientImport(this RouteGroupBuilder practice)
    {
        practice.MapPost("/patient-import/preview", Preview)
            .WithTags("Patient import")
            .WithSummary("Judge the rows of an old system's export; saves nothing")
            .Produces<PatientImportReview>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        practice.MapPost("/patient-import", Import)
            .WithTags("Patient import")
            .WithSummary("Import the rows: all of them, or none")
            .WithDescription("409 with a fresh review if a row needs fixing or a decision. " +
                "Rows imported before are recognised by their old ID and left alone.")
            .Produces<PatientImportResult>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> Preview(
        string practiceId, PatientImportRequest input, ClaimsPrincipal principal,
        FrontDeskDb db, IConfiguration config, TimeProvider demoClock)
    {
        if (Refusal(input, principal) is { } refusal) return refusal;
        return Results.Ok(await Review(practiceId, input, db, config, demoClock));
    }

    private static async Task<IResult> Import(
        string practiceId, PatientImportRequest input, ClaimsPrincipal principal,
        FrontDeskDb db, IConfiguration config, TimeProvider demoClock, ILoggerFactory loggers)
    {
        if (Refusal(input, principal) is { } refusal) return refusal;
        // Counts only: a name, phone, birthday or old ID never goes in a log.
        var log = loggers.CreateLogger("FrontDesk.Api.PatientImport");
        var rowCount = input.Rows!.Count;

        return await ScheduleEndpoints.Serializable(db, "", async () =>
        {
            var review = await Review(practiceId, input, db, config, demoClock);
            if (review.Undecided)
            {
                log.LogInformation("Patient import refused: {Rows} rows, {NeedFixing} to fix, {Duplicates} possible duplicates",
                    rowCount, review.Count(ImportGroup.NeedsFixing), review.Count(ImportGroup.MightBeDuplicate));
                return Undecided(review, "Some rows still need a decision, so nothing was imported.");
            }

            Save(practiceId, review, db);
            await db.SaveChangesAsync();

            var result = new PatientImportResult(
                Added: review.Count(ImportGroup.Ready, ImportGroup.ReadyNoDateOfBirth),
                Linked: review.Count(ImportGroup.Linked),
                AlreadyImported: review.Count(ImportGroup.AlreadyImported),
                Skipped: review.Count(ImportGroup.Skipped));
            log.LogInformation("Patient import: {Rows} rows, {Added} added, {Linked} linked", rowCount, result.Added, result.Linked);
            return Results.Ok(result);
        },
        onConflict: async () =>
        {
            log.LogWarning("Patient import refused: {Rows} rows, the database refused the save", rowCount);
            return Undecided(await Review(practiceId, input, db, config, demoClock),
                "Someone else changed this practice's patients at the same moment, so nothing was imported. Check the rows, then try again.");
        });
    }

    private static void Save(string practiceId, PatientImportReview review, FrontDeskDb db)
    {
        var patientOnLine = new Dictionary<int, string>(); // for "same person as line 12"
        foreach (var row in review.Rows)
        {
            string patientId;
            if (row.Group is ImportGroup.Ready or ImportGroup.ReadyNoDateOfBirth)
            {
                patientId = $"p-new-{Guid.NewGuid():N}"[..18]; // like a sign-up's
                db.Patients.Add(new Patient
                {
                    Id = patientId,
                    PracticeId = practiceId,
                    FirstName = row.FirstName,
                    LastName = row.LastName,
                    Phone = row.Phone,
                    DateOfBirth = row.DateOfBirth,
                    InsuranceProvider = null, // the desk adds it at the first visit
                });
            }
            else if (row.Group == ImportGroup.Linked)
            {
                // An earlier line always has its patient by now: rows are in file order.
                patientId = row.SameAs!.PatientId ?? patientOnLine[row.SameAs.Line!.Value];
            }
            else
            {
                continue;
            }
            patientOnLine[row.Line] = patientId;
            db.PatientImportIds.Add(new PatientImportId { PracticeId = practiceId, ExternalId = row.ExternalId, PatientId = patientId });
        }
    }

    private static async Task<PatientImportReview> Review(
        string practiceId, PatientImportRequest input, FrontDeskDb db, IConfiguration config, TimeProvider demoClock)
    {
        var patients = await db.Patients.AsNoTracking().Where(p => p.PracticeId == practiceId).OrderBy(p => p.Id).ToListAsync();
        var importedIds = await db.PatientImportIds.AsNoTracking()
            .Where(i => i.PracticeId == practiceId).Select(i => i.ExternalId).ToListAsync();
        return PatientImportRules.Review(
            input.Rows!.OfType<PatientImportRow>().ToList(),
            input.DateOrder!.Value,
            DateOnly.FromDateTime(demoClock.GetLocalNow().DateTime), // the schedule's today
            demo: (config["Auth:Mode"] ?? "Demo").Equals("Demo", StringComparison.OrdinalIgnoreCase),
            patients,
            importedIds.ToHashSet(StringComparer.Ordinal));
    }

    private static IResult? Refusal(PatientImportRequest input, ClaimsPrincipal principal)
    {
        if (!CurrentUser.From(principal).Can(Permission.ImportPatients))
        {
            return Problem(StatusCodes.Status403Forbidden, "Your role can't import patients.");
        }
        if (input.DateOrder is not { } order || !Enum.IsDefined(order))
        {
            return Problem(StatusCodes.Status400BadRequest, "Say how the file writes dates: month-first or day-first.");
        }
        if (input.Rows is not { Count: > 0 } rows || rows.Contains(null))
        {
            return Problem(StatusCodes.Status400BadRequest, "Send at least one row.");
        }
        if (rows.Count > PatientImportRules.MaxRows)
        {
            return Problem(StatusCodes.Status400BadRequest, $"Import up to {PatientImportRules.MaxRows} patients at a time.");
        }
        if (rows.DistinctBy(r => r!.Line).Count() < rows.Count)
        {
            return Problem(StatusCodes.Status400BadRequest, "Each row needs its own line number.");
        }
        return null;
    }

    // Nothing was saved; the review shows what each row needs now.
    private static IResult Undecided(PatientImportReview review, string detail) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        detail: detail,
        extensions: new Dictionary<string, object?> { ["review"] = review });

    private static IResult Problem(int status, string detail) => Results.Problem(statusCode: status, detail: detail);
}
