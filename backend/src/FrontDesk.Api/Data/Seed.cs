using System.Globalization;
using System.Text;
using FrontDesk.Api.Auth;
using FrontDesk.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Data;

// FAKE DATA ONLY: a port of src/mocks/seed.ts and src/mocks/users.ts.
// Names are invented; phone numbers use 555-01xx, reserved for fiction.
public static class Seed
{
    public static readonly DateOnly DemoDate = new(2026, 11, 17);

    // The demo's fixed clock (src/config.ts), so the board looks the same
    // whenever it's opened. Set Demo:Now in config; see Program.cs.
    public static readonly DateTime DemoNow = new(2026, 11, 17, 9, 40, 0);

    public static readonly StaffUser[] Users =
    [
        new("u-rosa", "Rosa Jimenez", "Front Desk Coordinator", Role.FrontDesk, "maple"),
        new("u-okafor", "Dr. Amara Okafor", "General Dentist", Role.Provider, "maple"),
        new("u-theo", "Theo Grant", "Office Manager", Role.OfficeManager, "maple"),
    ];

    // Puts the seed back: every row goes, then the seed is loaded again.
    // For the board's "Reset demo data" (only when Demo:AllowReset is on).
    public static void Reset(FrontDeskDb db, bool demoLogins)
    {
        using var tx = db.Database.BeginTransaction();
        db.DemoEmails.ExecuteDelete();
        db.LimitTries.ExecuteDelete();
        db.PasswordResets.ExecuteDelete();
        db.PatientSessions.ExecuteDelete();
        db.PatientAccounts.ExecuteDelete();
        db.PatientImportIds.ExecuteDelete();
        db.Payments.ExecuteDelete();
        db.Appointments.ExecuteDelete();
        db.Fees.ExecuteDelete();
        db.Patients.ExecuteDelete();
        db.Chairs.ExecuteDelete();
        db.Practices.ExecuteDelete();
        db.ChangeTracker.Clear();
        Apply(db, demoLogins);
        tx.Commit();
    }

    // The fake practices, patients and visits into an empty database, and,
    // with demoLogins (Demo mode only), a patient login for each seed patient.
    public static void Apply(FrontDeskDb db, bool demoLogins = false)
    {
        ApplySchedule(db);
        if (demoLogins) ApplyDemoLogins(db);
    }

    // The demo patient password, published in the README like the mock's
    // (src/mocks/patientLogins.ts). Never seeded outside Demo mode.
    public const string DemoPatientPassword = "demo1234";

    // owen.hart@example.com, from the name, like patientEmail in
    // src/mocks/patientLogins.ts: accents dropped, only a-z and 0-9.
    public static string PatientEmail(string firstName, string lastName) =>
        $"{EmailPart(firstName)}.{EmailPart(lastName)}@example.com";

    private static string EmailPart(string name)
    {
        var plain = new string(name.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return new string(plain.ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9').ToArray());
    }

    // Logins for the seed patients, if there are no patient accounts yet (a
    // fresh database, or one from before patient sign-in moved here). One
    // hash for all: they share the published password anyway.
    private static void ApplyDemoLogins(FrontDeskDb db)
    {
        if (db.PatientAccounts.Any()) return;
        var hash = PatientPasswords.Hash(DemoPatientPassword);
        var seedIds = new HashSet<string>(SeedPatientIds);
        foreach (var patient in db.Patients.AsNoTracking().Where(p => seedIds.Contains(p.Id)).ToList())
        {
            db.PatientAccounts.Add(new PatientAccount
            {
                PatientId = patient.Id,
                Email = PatientEmail(patient.FirstName, patient.LastName),
                PasswordHash = hash,
            });
        }
        db.SaveChanges();
    }

    private static readonly string[] SeedPatientIds =
    [
        "p-ana", "p-marcus", "p-grace", "p-owen", "p-priya", "p-jon", "p-lena", "p-sam", "p-tomas", "p-nia",
        "p-ravi", "p-jade", "p-elena", "p-dev", "p-marta", "p-hana", "p-luis", "p-beth", "p-kofi", "p-iris",
    ];

    private static void ApplySchedule(FrontDeskDb db)
    {
        if (db.Practices.Any()) return;

        db.Practices.AddRange(
            new Practice { Id = "maple", Name = "Maple Street Dental", OpenTime = new(8, 0), CloseTime = new(17, 0) },
            new Practice { Id = "riverbend", Name = "Riverbend Family Dental", OpenTime = new(7, 30), CloseTime = new(16, 0) });

        db.Chairs.AddRange(
            Chair("maple-c1", "maple", "Chair 1", "Dr. Okafor"),
            Chair("maple-c2", "maple", "Chair 2", "Hygienist Patel"),
            Chair("maple-c3", "maple", "Chair 3", "Dr. Lindqvist"),
            Chair("river-c1", "riverbend", "Chair 1", "Dr. Haddad"),
            Chair("river-c2", "riverbend", "Chair 2", "Hygienist Moreau"));

        // Each practice's fee list: made-up names and prices, no real codes.
        (string Procedure, string Name, FeeCategory Category, int Maple, int Riverbend)[] feeList =
        [
            ("routine-cleaning", "Routine cleaning", FeeCategory.Preventive, 11_000, 9_500),
            ("periodic-exam", "Periodic exam", FeeCategory.Preventive, 6_500, 6_000),
            ("bitewing-xrays", "Bitewing X-rays", FeeCategory.Preventive, 7_500, 7_000),
            ("comprehensive-exam", "New patient exam", FeeCategory.Preventive, 12_000, 11_000),
            ("full-mouth-xrays", "Full set of X-rays", FeeCategory.Preventive, 15_000, 14_000),
            ("treatment-consult", "Treatment consult", FeeCategory.Preventive, 8_000, 7_500),
            ("limited-exam", "Problem-focused exam", FeeCategory.Preventive, 7_500, 7_000),
            ("single-xray", "Single X-ray", FeeCategory.Preventive, 3_500, 3_000),
            ("tooth-colored-filling", "Tooth-colored filling", FeeCategory.Basic, 19_500, 18_000),
            ("pain-relief-visit", "Pain relief treatment", FeeCategory.Basic, 15_000, 14_000),
            ("porcelain-crown", "Porcelain crown", FeeCategory.Major, 120_000, 110_000),
            ("core-buildup", "Core build-up", FeeCategory.Major, 30_000, 28_000),
        ];
        foreach (var f in feeList)
        {
            db.Fees.Add(new Fee { Id = $"maple-{f.Procedure}", PracticeId = "maple", Procedure = f.Procedure, Name = f.Name, Category = f.Category, Cents = f.Maple });
            db.Fees.Add(new Fee { Id = $"riverbend-{f.Procedure}", PracticeId = "riverbend", Procedure = f.Procedure, Name = f.Name, Category = f.Category, Cents = f.Riverbend });
        }

        // Two fake plans. Each patient on a plan has their own remaining benefit.
        InsuranceCoverage? Plan(string? provider, int? remainingCents) => provider switch
        {
            "Acme Dental PPO" => new()
            {
                Percent = new() { Preventive = 100, Basic = 80, Major = 50 },
                AnnualMaxCents = 150_000,
                RemainingCents = remainingCents ?? 150_000,
            },
            "Bluebird Dental" => new()
            {
                Percent = new() { Preventive = 100, Basic = 70, Major = 50 },
                AnnualMaxCents = 100_000,
                RemainingCents = remainingCents ?? 100_000,
            },
            _ => null,
        };

        var phone = 0;
        // Dates of birth are made up, and the same as src/mocks/seed.ts.
        Patient P(string id, string practiceId, string first, string last, string dob, string? insurance, int? remainingCents = null, int priorBalanceCents = 0) => new()
        {
            Id = id,
            PracticeId = practiceId,
            FirstName = first,
            LastName = last,
            Phone = $"555-01{++phone:D2}",
            DateOfBirth = DateOnly.ParseExact(dob, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            InsuranceProvider = insurance,
            Insurance = Plan(insurance, remainingCents),
            PriorBalanceCents = priorBalanceCents,
        };

        db.Patients.AddRange(
            // Ana has only $60 of this year's benefit left, so she owes most
            // of today's cleaning (the annual maximum at work).
            P("p-ana", "maple", "Ana", "Diaz", "1988-03-14", "Bluebird Dental", 6_000),
            P("p-marcus", "maple", "Marcus", "Bell", "1975-08-02", "Acme Dental PPO", 30_000),
            P("p-grace", "maple", "Grace", "Liu", "1992-11-17", "Acme Dental PPO"),
            // Owen, Sam, Jade and Iris still owe from earlier visits (the same
            // amounts as src/mocks/seed.ts): the huddle's "Balance due".
            P("p-owen", "maple", "Owen", "Hart", "1969-01-30", null, priorBalanceCents: 8_500),
            P("p-priya", "maple", "Priya", "Shah", "1990-06-21", "Bluebird Dental"),
            P("p-jon", "maple", "Jon", "Kim", "1984-12-05", "Acme Dental PPO"),
            P("p-lena", "maple", "Lena", "Ortiz", "2015-04-09", null),
            P("p-sam", "maple", "Sam", "Whitfield", "1958-09-12", "Bluebird Dental", priorBalanceCents: 4_250),
            P("p-tomas", "maple", "Tomás", "Reyes", "1979-02-28", "Acme Dental PPO"),
            P("p-nia", "maple", "Nia", "Brooks", "2001-07-19", null),
            P("p-ravi", "maple", "Ravi", "Menon", "1966-10-03", "Bluebird Dental"),
            P("p-jade", "maple", "Jade", "Ellis", "1996-05-25", "Acme Dental PPO", priorBalanceCents: 12_000),
            P("p-elena", "maple", "Elena", "Park", "1983-11-18", "Bluebird Dental"),
            P("p-dev", "maple", "Dev", "Coleman", "1972-03-08", "Acme Dental PPO", 0), // maximum reached
            P("p-marta", "maple", "Marta", "Silva", "1950-12-31", null),
            P("p-hana", "riverbend", "Hana", "Sato", "1987-09-29", "Bluebird Dental"),
            P("p-luis", "riverbend", "Luis", "Moreno", "1961-06-14", "Acme Dental PPO"),
            P("p-beth", "riverbend", "Beth", "Carver", "2008-02-29", null),
            P("p-kofi", "riverbend", "Kofi", "Mensah", "1993-01-11", "Bluebird Dental"),
            P("p-iris", "riverbend", "Iris", "Novak", "1999-08-08", "Acme Dental PPO", priorBalanceCents: 6_000));

        var allDone = new CheckInChecklist
        {
            InsuranceVerified = true,
            FormsComplete = true,
            MedicalHistoryReviewed = true,
            CopayCollected = true,
        };

        db.Appointments.AddRange(
            // ── Maple Street: 15 visits. "Now" in the demo is 9:40. ──
            Appt("a-01", "maple", "p-ana", "maple-c1", "8:00", "8:45", AppointmentType.Cleaning, AppointmentStatus.Completed,
                new() { InsuranceVerified = true, FormsComplete = true, MedicalHistoryReviewed = true }),
            Appt("a-02", "maple", "p-marcus", "maple-c1", "9:00", "10:30", AppointmentType.Crown, AppointmentStatus.InChair, Copy(allDone)),
            Appt("a-03", "maple", "p-grace", "maple-c1", "10:30", "11:00", AppointmentType.Exam, AppointmentStatus.Confirmed,
                new() { FormsComplete = true }),
            Appt("a-04", "maple", "p-owen", "maple-c1", "11:15", "12:00", AppointmentType.Filling, AppointmentStatus.Scheduled,
                notes: "No insurance on file. Confirm self-pay."),
            // Confirmed but never arrived: at 9:40 she's the no-show to mark.
            Appt("a-05", "maple", "p-priya", "maple-c2", "8:00", "9:00", AppointmentType.Cleaning, AppointmentStatus.Confirmed,
                new() { FormsComplete = true }),
            // Deliberate overlap: a-06 and a-07 share Chair 2 from 9:45 to 10:00.
            Appt("a-06", "maple", "p-jon", "maple-c2", "9:15", "10:00", AppointmentType.Filling, AppointmentStatus.Arrived,
                new() { InsuranceVerified = true, FormsComplete = true },
                "Asked to confirm copay amount before visit."),
            Appt("a-07", "maple", "p-lena", "maple-c2", "9:45", "10:30", AppointmentType.Exam, AppointmentStatus.Confirmed,
                new() { FormsComplete = true, MedicalHistoryReviewed = true }),
            Appt("a-08", "maple", "p-sam", "maple-c2", "10:30", "11:30", AppointmentType.Cleaning, AppointmentStatus.Scheduled),
            Appt("a-09", "maple", "p-tomas", "maple-c3", "8:30", "9:15", AppointmentType.Consult, AppointmentStatus.Completed, Copy(allDone)),
            Appt("a-10", "maple", "p-nia", "maple-c3", "9:30", "10:00", AppointmentType.Emergency, AppointmentStatus.InChair,
                new() { FormsComplete = true, MedicalHistoryReviewed = true, CopayCollected = true }),
            Appt("a-11", "maple", "p-ravi", "maple-c3", "10:15", "11:00", AppointmentType.Cleaning, AppointmentStatus.Scheduled,
                new() { InsuranceVerified = true }),
            Appt("a-12", "maple", "p-jade", "maple-c3", "11:00", "11:45", AppointmentType.Exam, AppointmentStatus.Confirmed),
            Appt("a-13", "maple", "p-elena", "maple-c1", "13:00", "13:45", AppointmentType.Cleaning, AppointmentStatus.Scheduled),
            Appt("a-14", "maple", "p-dev", "maple-c3", "13:30", "15:00", AppointmentType.Crown, AppointmentStatus.Confirmed,
                new() { InsuranceVerified = true, FormsComplete = true }),
            Appt("a-15", "maple", "p-marta", "maple-c2", "14:00", "15:00", AppointmentType.Cleaning, AppointmentStatus.Scheduled),

            // ── Riverbend: 5 visits, no conflicts ──
            Appt("a-16", "riverbend", "p-hana", "river-c1", "7:30", "8:15", AppointmentType.Cleaning, AppointmentStatus.Completed, Copy(allDone)),
            Appt("a-17", "riverbend", "p-luis", "river-c1", "8:30", "9:30", AppointmentType.Filling, AppointmentStatus.InChair, Copy(allDone)),
            Appt("a-18", "riverbend", "p-beth", "river-c2", "9:00", "9:45", AppointmentType.Exam, AppointmentStatus.Arrived,
                new() { FormsComplete = true }),
            Appt("a-19", "riverbend", "p-kofi", "river-c2", "10:00", "10:45", AppointmentType.Cleaning, AppointmentStatus.Confirmed),
            Appt("a-20", "riverbend", "p-iris", "river-c1", "11:00", "12:00", AppointmentType.Consult, AppointmentStatus.Scheduled));

        db.SaveChanges();
    }

    public static DateTime At(string time) => DemoDate.ToDateTime(TimeOnly.Parse(time));

    private static Chair Chair(string id, string practiceId, string name, string provider) =>
        new() { Id = id, PracticeId = practiceId, Name = name, Provider = provider };

    private static CheckInChecklist Copy(CheckInChecklist c) => new()
    {
        InsuranceVerified = c.InsuranceVerified,
        FormsComplete = c.FormsComplete,
        MedicalHistoryReviewed = c.MedicalHistoryReviewed,
        CopayCollected = c.CopayCollected,
    };

    private static Appointment Appt(
        string id, string practiceId, string patientId, string chairId, string from, string to,
        AppointmentType type, AppointmentStatus status, CheckInChecklist? checklist = null, string notes = "") => new()
    {
        Id = id,
        PracticeId = practiceId,
        PatientId = patientId,
        ChairId = chairId,
        Start = At(from),
        End = At(to),
        Type = type,
        Status = status,
        Checklist = checklist ?? new(),
        Notes = notes,
    };
}
