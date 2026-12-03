using System.Security.Claims;
using System.Text.RegularExpressions;
using FrontDesk.Api.Auth;
using FrontDesk.Api.Data;
using FrontDesk.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Endpoints;

// ── Request bodies (the shapes src/api/patientServer.ts sends) ──

public record PatientSignUpRequest(string? PracticeId, string? FirstName, string? LastName, string? Email, string? Phone, string? DateOfBirth, string? Password);

public record PatientSignInRequest(string? Email, string? Password);

public record PatientBookingRequest(string? PracticeId, AppointmentType Type, DateTime Start);

// Only the two boxes a patient ticks themselves; anything else sent is ignored.
public record PatientChecklistPatch(bool? FormsComplete, bool? MedicalHistoryReviewed);

public record PatientCheckInRequest(PatientChecklistPatch? Checklist, bool? Arrived);

public record ForgotPasswordRequest(string? Email);

public record ResetPasswordRequest(string? Token, string? Password);

public record ChangePasswordRequest(string? Current, string? Next);

// ── Responses (the shapes of MyAccount, MyVisit and MyBill in src/api/patientPortal.ts) ──

public record PatientToken(string Token);

public record MyBillItem(string Name, int Cents);

public record MyBill(List<MyBillItem> Items, int TotalCents, int InsuranceCents, int PatientCents, int PaidCents, int BalanceCents);

public record MyChecklist(bool FormsComplete, bool MedicalHistoryReviewed);

public record MyVisit(
    string Id, AppointmentType Type, DateTime Start, DateTime End, AppointmentStatus Status,
    string? Provider, MyChecklist Checklist, MyBill? Bill);

public record MyDetails(string FirstName, string LastName, string Email, string Phone, DateOnly? DateOfBirth, string? InsuranceProvider);

public record MyAccount(MyDetails Patient, Practice Practice, List<MyVisit> Visits);

public record OpenTimeSlot(DateTime Start, DateTime End);

public record PatientOpenTimes(Practice Practice, List<OpenTimeSlot> Times);

public record DemoEmailView(string Id, string To, string Subject, string Body, string Link, DateTimeOffset SentAt);

// The patient portal on the server (docs/specs/patient-auth-server.md). A
// patient signs in with an email and password and gets a session token; every
// other call takes that token, and the server, not the page, decides whose
// data comes back: only the signed-in patient's own details and visits.
// Someone else's visit is "not found", the same as one that doesn't exist.
public static partial class PatientEndpoints
{
    private const string NotFoundVisit = "Visit not found.";
    private const string ResetRefused = "This reset link has expired or was already used. Ask for a new one.";
    private const string ResetMinutes = "30";
    private static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(30);

    public static void MapPatientEndpoints(this IEndpointRouteBuilder app)
    {
        var open = app.MapGroup("/api/patient").WithTags("Patients");
        var signedIn = app.MapGroup("/api/patient").WithTags("Patients")
            .RequireAuthorization(PatientSessionHandler.Policy)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        open.MapPost("/sign-up", SignUp)
            .WithSummary("Create a patient account at an office, and sign in")
            .Produces<PatientToken>().ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests);
        open.MapPost("/sign-in", SignIn)
            .WithSummary("Sign in with email and password; returns a session token (fdp_…)")
            .Produces<PatientToken>().ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        open.MapPost("/sign-out", SignOut)
            .WithSummary("End this session (204 even if it had already ended)").Produces(StatusCodes.Status204NoContent);
        open.MapGet("/practices", Practices)
            .WithSummary("The offices, for the sign-up and booking pages").Produces<List<Practice>>();
        open.MapGet("/practices/{practiceId}/open-times", GetOpenTimes)
            .WithSummary("Times a patient can book today: start and end only")
            .Produces<PatientOpenTimes>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound);
        open.MapPost("/forgot-password", ForgotPassword)
            .WithSummary("Email a reset link (always 204, so it doesn't say who has an account)")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status429TooManyRequests);
        open.MapPost("/reset-password", ResetPassword)
            .WithSummary("Set a new password from a reset link; ends every session")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest);
        open.MapGet("/demo-inbox", DemoInbox)
            .WithSummary("The demo's sent emails, newest first (Demo mode only; 404 otherwise)")
            .Produces<List<DemoEmailView>>().ProducesProblem(StatusCodes.Status404NotFound);

        signedIn.MapGet("/me", Me).WithSummary("The signed-in patient's details and visits that day").Produces<MyAccount>();
        signedIn.MapGet("/visits/{visitId}", GetVisit)
            .WithSummary("One of the patient's own visits (the check-in link)")
            .Produces<MyVisit>().ProducesProblem(StatusCodes.Status404NotFound);
        signedIn.MapPost("/visits", Book)
            .WithSummary("Book an open time at the patient's own office; the server picks the chair")
            .Produces<MyVisit>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status409Conflict);
        signedIn.MapPost("/visits/{visitId}/check-in", CheckIn)
            .WithSummary("Tick the patient's own checklist boxes and/or say \"I'm here\"")
            .Produces<MyVisit>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        signedIn.MapPost("/change-password", ChangePassword)
            .WithSummary("Change the password (needs the current one); ends every other session")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    // ── Accounts and sessions ──

    private static async Task<IResult> SignUp(
        PatientSignUpRequest input, HttpContext http, FrontDeskDb db, PatientIpGate gate, IConfiguration config,
        [FromKeyedServices(SecurityClock.Key)] TimeProvider clock, TimeProvider demoClock)
    {
        if (gate.Attempt(http.Connection.RemoteIpAddress) is > 0 and var wait) return PatientIpGate.TooMany(wait);

        var firstName = (input.FirstName ?? "").Trim();
        var lastName = (input.LastName ?? "").Trim();
        var email = NormalEmail(input.Email);
        var phone = (input.Phone ?? "").Trim();
        var password = input.Password ?? "";

        if (input.PracticeId is null || !await db.Practices.AnyAsync(p => p.Id == input.PracticeId))
        {
            return Problem(StatusCodes.Status400BadRequest, "Choose your dental office.");
        }
        if (firstName.Length is 0 or > 50 || lastName.Length is 0 or > 50)
        {
            return Problem(StatusCodes.Status400BadRequest, "Enter your first and last name.");
        }
        if (phone.Count(char.IsAsciiDigit) < 7 || phone.Length > 30)
        {
            return Problem(StatusCodes.Status400BadRequest, "Enter a phone number we can reach you on.");
        }
        // The schedule's today (Demo:Now), like the mock's DEMO_DATE.
        var dateOfBirth = DatesOfBirth.Parse(input.DateOfBirth, DateOnly.FromDateTime(demoClock.GetLocalNow().DateTime));
        if (dateOfBirth is null) return Problem(StatusCodes.Status400BadRequest, DatesOfBirth.Problem);
        if (!EmailPattern().IsMatch(email) || email.Length > 254)
        {
            return Problem(StatusCodes.Status400BadRequest, "Enter an email like name@example.com.");
        }
        if (PatientPasswords.Problem(password) is { } passwordProblem) return Problem(StatusCodes.Status400BadRequest, passwordProblem);
        // A shared demo server shows sign-ups to every visitor (the board, the
        // inbox), so only made-up addresses on the reserved example.com.
        if (IsDemo(config) && !email.EndsWith("@example.com", StringComparison.Ordinal))
        {
            return Problem(StatusCodes.Status400BadRequest, "On this demo, use a made-up email ending in @example.com.");
        }

        const string taken = "An account with that email already exists. Sign in instead.";
        if (await db.PatientAccounts.AnyAsync(a => a.Email == email)) return Problem(StatusCodes.Status409Conflict, taken);

        var patientId = $"p-new-{Guid.NewGuid():N}"[..18];
        var hash = PatientPasswords.Hash(password);
        db.Patients.Add(new Patient
        {
            Id = patientId,
            PracticeId = input.PracticeId,
            FirstName = firstName,
            LastName = lastName,
            Phone = phone,
            DateOfBirth = dateOfBirth,
            InsuranceProvider = null, // the desk adds it at the first visit
        });
        db.PatientAccounts.Add(new PatientAccount { PatientId = patientId, Email = email, PasswordHash = hash });
        var token = StartSession(db, patientId, clock);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another sign-up took the email first (the unique index).
            return Problem(StatusCodes.Status409Conflict, taken);
        }
        return Results.Ok(new PatientToken(token));
    }

    private static async Task<IResult> SignIn(
        PatientSignInRequest input, HttpContext http, FrontDeskDb db, PatientIpGate gate, PatientLimits limits,
        [FromKeyedServices(SecurityClock.Key)] TimeProvider clock)
    {
        if (gate.Attempt(http.Connection.RemoteIpAddress) is > 0 and var wait) return PatientIpGate.TooMany(wait);

        var email = NormalEmail(input.Email);
        // Counted for every email, known or not, so a lock reveals nothing.
        var limitKey = $"sign-in:{email}";
        if (await limits.LockedForMinutes(limitKey, PatientLimits.SignIn) is > 0 and var minutes)
        {
            return Problem(StatusCodes.Status429TooManyRequests, PatientLimits.TooManyTries(minutes));
        }

        var account = await db.PatientAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Email == email);
        // One message for a wrong password and an unknown email, which takes
        // as long to check, so the form doesn't say which emails have accounts.
        if (!PatientPasswords.Matches(account?.PasswordHash, input.Password ?? "") || account is null)
        {
            await limits.Record(limitKey, PatientLimits.SignIn);
            return Problem(StatusCodes.Status401Unauthorized, "That email and password don't match.");
        }

        await limits.Clear(limitKey); // a good sign-in clears the count
        var token = StartSession(db, account.PatientId, clock);
        await db.SaveChangesAsync();
        return Results.Ok(new PatientToken(token));
    }

    private static async Task<IResult> SignOut(HttpContext http, FrontDeskDb db)
    {
        if (PatientSessionHandler.TokenFrom(http.Request) is { } token)
        {
            var hash = Secrets.Hash(token);
            await db.PatientSessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync();
        }
        return Results.NoContent();
    }

    private static string StartSession(FrontDeskDb db, string patientId, TimeProvider clock)
    {
        var token = PatientSessionHandler.NewToken();
        var now = clock.NowMs();
        db.PatientSessions.Add(new PatientSession
        {
            TokenHash = Secrets.Hash(token),
            PatientId = patientId,
            CreatedAtMs = now,
            LastSeenAtMs = now,
        });
        return token;
    }

    // ── Forgot, reset and change password ──

    // "Emails" a single-use link that works for 30 minutes. The answer is the
    // same whether or not the email has an account, and over the limit.
    private static async Task<IResult> ForgotPassword(
        ForgotPasswordRequest input, HttpContext http, FrontDeskDb db, PatientIpGate gate, PatientLimits limits,
        [FromKeyedServices(SecurityClock.Key)] TimeProvider clock)
    {
        if (gate.Attempt(http.Connection.RemoteIpAddress) is > 0 and var wait) return PatientIpGate.TooMany(wait);

        var to = NormalEmail(input.Email);
        var limitKey = $"reset-email:{to}";
        if (await limits.LockedForMinutes(limitKey, PatientLimits.ResetEmail) > 0) return Results.NoContent();
        await limits.Record(limitKey, PatientLimits.ResetEmail);

        var account = await db.PatientAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Email == to);
        if (account is null) return Results.NoContent();

        var practiceName = await db.Patients.Where(p => p.Id == account.PatientId)
            .Join(db.Practices, p => p.PracticeId, pr => pr.Id, (p, pr) => pr.Name)
            .FirstOrDefaultAsync() ?? "your dental office";

        var token = Secrets.NewToken();
        var now = clock.NowMs();
        // A newer link replaces any older one.
        await db.PasswordResets.Where(r => r.PatientId == account.PatientId).ExecuteDeleteAsync();
        db.PasswordResets.Add(new PasswordReset
        {
            TokenHash = Secrets.Hash(token),
            PatientId = account.PatientId,
            ExpiresAtMs = now + (long)ResetLifetime.TotalMilliseconds,
        });
        db.DemoEmails.Add(new DemoEmail
        {
            To = to,
            Subject = "Reset your password",
            Body = $"Someone asked to reset the password for your {practiceName} patient account. The link works once, " +
                $"for {ResetMinutes} minutes. If it wasn't you, you can ignore this email.",
            Link = $"/patient/reset-password?token={token}",
            SentAtMs = now,
        });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    // Sets a new password from a reset link. The link is spent in the same
    // transaction as the change, so two tabs using it: one works. Every
    // session for the patient ends.
    private static async Task<IResult> ResetPassword(
        ResetPasswordRequest input, FrontDeskDb db, [FromKeyedServices(SecurityClock.Key)] TimeProvider clock)
    {
        var tokenHash = Secrets.Hash(input.Token ?? "");
        var now = clock.NowMs();
        var reset = await db.PasswordResets.AsNoTracking()
            .FirstOrDefaultAsync(r => r.TokenHash == tokenHash && r.ExpiresAtMs > now);
        if (string.IsNullOrEmpty(input.Token) || reset is null) return Problem(StatusCodes.Status400BadRequest, ResetRefused);
        if (PatientPasswords.Problem(input.Password ?? "") is { } problem) return Problem(StatusCodes.Status400BadRequest, problem);

        var hash = PatientPasswords.Hash(input.Password!);
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var spent = await db.PasswordResets.Where(r => r.TokenHash == tokenHash && r.ExpiresAtMs > now).ExecuteDeleteAsync();
            if (spent != 1) return Problem(StatusCodes.Status400BadRequest, ResetRefused);
            await db.PatientAccounts.Where(a => a.PatientId == reset.PatientId)
                .ExecuteUpdateAsync(a => a.SetProperty(x => x.PasswordHash, hash));
            await db.PatientSessions.Where(s => s.PatientId == reset.PatientId).ExecuteDeleteAsync();
            await tx.CommitAsync();
        }
        catch (Exception e) when (ScheduleEndpoints.IsDatabaseRefusal(e))
        {
            return Problem(StatusCodes.Status400BadRequest, ResetRefused); // another tab spent it first
        }
        return Results.NoContent();
    }

    // The current password is needed, so someone at an unlocked phone can't
    // take over the account. Every other session ends; this one stays.
    private static async Task<IResult> ChangePassword(
        ChangePasswordRequest input, ClaimsPrincipal principal, FrontDeskDb db, PatientLimits limits)
    {
        var patientId = PatientId(principal);
        var limitKey = $"change-password:{patientId}";
        if (await limits.LockedForMinutes(limitKey, PatientLimits.ChangePassword) is > 0 and var minutes)
        {
            return Problem(StatusCodes.Status429TooManyRequests, PatientLimits.TooManyTries(minutes));
        }

        var account = await db.PatientAccounts.FirstOrDefaultAsync(a => a.PatientId == patientId);
        if (account is null) return Problem(StatusCodes.Status401Unauthorized, PatientSessionHandler.SignedOut);
        var current = input.Current ?? "";
        var next = input.Next ?? "";
        if (!PatientPasswords.Matches(account.PasswordHash, current))
        {
            await limits.Record(limitKey, PatientLimits.ChangePassword);
            return Problem(StatusCodes.Status400BadRequest, "Your current password isn't right.");
        }
        if (PatientPasswords.Problem(next) is { } problem) return Problem(StatusCodes.Status400BadRequest, problem);
        if (next == current)
        {
            return Problem(StatusCodes.Status400BadRequest, "Choose a new password that is different from the current one.");
        }

        account.PasswordHash = PatientPasswords.Hash(next);
        var session = principal.FindFirstValue(PatientSessionHandler.SessionClaim);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.SaveChangesAsync();
        await db.PatientSessions.Where(s => s.PatientId == patientId && s.TokenHash != session).ExecuteDeleteAsync();
        await db.PasswordResets.Where(r => r.PatientId == patientId).ExecuteDeleteAsync();
        await tx.CommitAsync();
        await limits.Clear(limitKey); // a good change clears the count
        return Results.NoContent();
    }

    private static async Task<IResult> DemoInbox(IConfiguration config, FrontDeskDb db)
    {
        if (!IsDemo(config)) return Problem(StatusCodes.Status404NotFound, "There is no demo inbox on this server.");
        var emails = await db.DemoEmails.AsNoTracking().OrderByDescending(m => m.Id).ToListAsync();
        return Results.Ok(emails.Select(m => new DemoEmailView(
            m.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), m.To, m.Subject, m.Body, m.Link,
            DateTimeOffset.FromUnixTimeMilliseconds(m.SentAtMs))));
    }

    // ── The patient's own visits ──

    private static async Task<IResult> Me(DateOnly date, ClaimsPrincipal principal, FrontDeskDb db)
    {
        var patientId = PatientId(principal);
        var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == patientId);
        var practice = patient is null ? null : await db.Practices.AsNoTracking().FirstOrDefaultAsync(p => p.Id == patient.PracticeId);
        var email = await db.PatientAccounts.Where(a => a.PatientId == patientId).Select(a => a.Email).FirstOrDefaultAsync();
        if (patient is null || practice is null || email is null)
        {
            return Problem(StatusCodes.Status401Unauthorized, PatientSessionHandler.SignedOut);
        }

        var dayStart = date.ToDateTime(TimeOnly.MinValue);
        var dayEnd = dayStart.AddDays(1);
        var visits = await db.Appointments.AsNoTracking()
            .Where(a => a.PatientId == patientId && a.PracticeId == patient.PracticeId && a.Start >= dayStart && a.Start < dayEnd)
            .OrderBy(a => a.Start).ThenBy(a => a.Id)
            .ToListAsync();

        var mine = new List<MyVisit>();
        foreach (var visit in visits) mine.Add(await ToMyVisit(db, patient, visit));
        return Results.Ok(new MyAccount(
            new MyDetails(patient.FirstName, patient.LastName, email, patient.Phone, patient.DateOfBirth, patient.InsuranceProvider),
            practice,
            mine));
    }

    private static async Task<IResult> GetVisit(string visitId, ClaimsPrincipal principal, FrontDeskDb db)
    {
        var (patient, visit) = await OwnVisit(db, principal, visitId, tracked: false);
        return patient is null || visit is null
            ? Problem(StatusCodes.Status404NotFound, NotFoundVisit)
            : Results.Ok(await ToMyVisit(db, patient, visit));
    }

    // Another patient's visit (or a visit at another office) is "not found",
    // the same as one that doesn't exist, so ids can't be probed.
    private static async Task<(Patient? Patient, Appointment? Visit)> OwnVisit(
        FrontDeskDb db, ClaimsPrincipal principal, string visitId, bool tracked)
    {
        var patientId = PatientId(principal);
        var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == patientId);
        if (patient is null) return (null, null);
        var visits = tracked ? db.Appointments : db.Appointments.AsNoTracking();
        var visit = await visits.FirstOrDefaultAsync(a =>
            a.Id == visitId && a.PatientId == patient.Id && a.PracticeId == patient.PracticeId);
        return (patient, visit);
    }

    private static async Task<IResult> CheckIn(
        string visitId, PatientCheckInRequest change, ClaimsPrincipal principal, FrontDeskDb db)
    {
        const string conflict = "This visit changed at the same moment. Reload it, then try again.";
        return await ScheduleEndpoints.Serializable(db, conflict, async () =>
        {
            var (patient, appt) = await OwnVisit(db, principal, visitId, tracked: true);
            if (patient is null || appt is null) return Problem(StatusCodes.Status404NotFound, NotFoundVisit);

            if (change.Arrived == true)
            {
                if (appt.Status is not (AppointmentStatus.Scheduled or AppointmentStatus.Confirmed))
                {
                    return Problem(StatusCodes.Status409Conflict, "This visit can't be checked in.");
                }
                appt.Status = AppointmentStatus.Arrived;
                appt.Version += 1; // a status change (see Appointment.Version)
            }
            // Only the patient's own boxes, merged, so the desk's ticks stay.
            if (change.Checklist?.FormsComplete is { } forms) appt.Checklist.FormsComplete = forms;
            if (change.Checklist?.MedicalHistoryReviewed is { } history) appt.Checklist.MedicalHistoryReviewed = history;

            await db.SaveChangesAsync();
            return Results.Ok(await ToMyVisit(db, patient, appt));
        });
    }

    // ── Booking ──

    private static async Task<IResult> Practices(FrontDeskDb db) =>
        Results.Ok(await db.Practices.AsNoTracking().OrderBy(p => p.Name).ToListAsync());

    // Public: anyone can see when an office is free. Only start and end times
    // come back: no patients, visits or chairs.
    private static async Task<IResult> GetOpenTimes(string practiceId, int minutes, FrontDeskDb db, TimeProvider demoClock)
    {
        var practice = await db.Practices.AsNoTracking().FirstOrDefaultAsync(p => p.Id == practiceId);
        if (practice is null) return Problem(StatusCodes.Status404NotFound, $"Unknown practice: {practiceId}");
        if (!OpenTimes.PatientVisits.Values.Contains(minutes))
        {
            return Problem(StatusCodes.Status400BadRequest, "Ask for a visit length of 30 or 60 minutes.");
        }

        var now = demoClock.GetLocalNow().DateTime;
        var times = await TimesFor(db, practice, DateOnly.FromDateTime(now), minutes, now);
        return Results.Ok(new PatientOpenTimes(practice, times.Select(t => new OpenTimeSlot(t.Start, t.End)).ToList()));
    }

    private static async Task<List<OpenTime>> TimesFor(FrontDeskDb db, Practice practice, DateOnly date, int minutes, DateTime now)
    {
        var dayStart = date.ToDateTime(TimeOnly.MinValue);
        var dayEnd = dayStart.AddDays(1);
        var chairs = await db.Chairs.AsNoTracking().Where(c => c.PracticeId == practice.Id).OrderBy(c => c.Id).ToListAsync();
        var appointments = await db.Appointments.AsNoTracking()
            .Where(a => a.PracticeId == practice.Id && a.Start < dayEnd && a.End > dayStart)
            .ToListAsync();
        return OpenTimes.For(practice, date, chairs, appointments, minutes, now);
    }

    // Books for the signed-in patient only, at their own office. The server
    // picks the chair (the first free one at that time) and the end time, and
    // re-checks the time in the same serializable transaction as the insert,
    // so two patients can't both take the last chair.
    private static async Task<IResult> Book(
        PatientBookingRequest booking, ClaimsPrincipal principal, FrontDeskDb db, TimeProvider demoClock)
    {
        var patientId = PatientId(principal);
        var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == patientId);
        if (patient is null) return Problem(StatusCodes.Status401Unauthorized, PatientSessionHandler.SignedOut);
        if (patient.PracticeId != booking.PracticeId)
        {
            return Problem(StatusCodes.Status403Forbidden, "You can only book at your own dental office.");
        }
        if (!OpenTimes.PatientVisits.TryGetValue(booking.Type, out var minutes))
        {
            return Problem(StatusCodes.Status400BadRequest, "Please call the office to book that visit.");
        }
        var practice = await db.Practices.AsNoTracking().FirstAsync(p => p.Id == patient.PracticeId);

        const string taken = "That time was just taken. Pick another time.";
        return await ScheduleEndpoints.Serializable(db, taken, async () =>
        {
            var now = demoClock.GetLocalNow().DateTime; // never a time that has already passed
            var slot = (await TimesFor(db, practice, DateOnly.FromDateTime(booking.Start), minutes, now))
                .FirstOrDefault(t => t.Start == booking.Start);
            if (slot is null) return Problem(StatusCodes.Status409Conflict, taken);

            var appointment = new Appointment
            {
                Id = $"b-{Guid.NewGuid():N}"[..14],
                PracticeId = practice.Id,
                PatientId = patient.Id,
                ChairId = slot.ChairId,
                Start = slot.Start,
                End = slot.End,
                Type = booking.Type,
            };
            db.Appointments.Add(appointment);
            await db.SaveChangesAsync();
            return Results.Created($"/api/patient/visits/{appointment.Id}", await ToMyVisit(db, patient, appointment));
        });
    }

    // ── Helpers ──

    private static async Task<MyVisit> ToMyVisit(FrontDeskDb db, Patient patient, Appointment a)
    {
        var provider = await db.Chairs.Where(c => c.Id == a.ChairId).Select(c => c.Provider).FirstOrDefaultAsync();
        return new MyVisit(
            a.Id, a.Type, a.Start, a.End, a.Status, provider,
            new MyChecklist(a.Checklist.FormsComplete, a.Checklist.MedicalHistoryReviewed),
            await BillFor(db, patient, a));
    }

    // What a patient sees of their own bill once checked out, read only: the
    // same balance the desk sees, worked out from the server's fees and plan.
    private static async Task<MyBill?> BillFor(FrontDeskDb db, Patient patient, Appointment a)
    {
        if (a.Status != AppointmentStatus.Completed) return null;
        var fees = await db.Fees.AsNoTracking().Where(f => f.PracticeId == a.PracticeId).ToListAsync();
        var items = Billing.LineItemsFor(a.Type, fees);
        var estimate = Billing.EstimateVisit(items, patient.Insurance);
        var payments = await db.Payments.AsNoTracking().Where(p => p.AppointmentId == a.Id).ToListAsync();
        var balance = Billing.BalanceDue(estimate.PatientCents, payments);
        return new MyBill(
            items.Select(f => new MyBillItem(f.Name, f.Cents)).ToList(),
            estimate.TotalCents, estimate.InsuranceCents, estimate.PatientCents,
            estimate.PatientCents - balance, balance);
    }

    private static string PatientId(ClaimsPrincipal principal) =>
        principal.FindFirstValue(PatientSessionHandler.PatientClaim)!;

    private static string NormalEmail(string? email) => (email ?? "").Trim().ToLowerInvariant();

    private static bool IsDemo(IConfiguration config) =>
        (config["Auth:Mode"] ?? "Demo").Equals("Demo", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex EmailPattern();

    private static IResult Problem(int status, string detail) => Results.Problem(statusCode: status, detail: detail);
}
