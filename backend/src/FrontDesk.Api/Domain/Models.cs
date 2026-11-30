namespace FrontDesk.Api.Domain;

// The same shapes as src/types.ts in the React app. All data is fake.
// Enums go over the wire in kebab case ("in-chair", "front-desk"), like the
// TypeScript string unions (see Program.cs for the JSON setup).

public enum Role
{
    FrontDesk,
    Provider,
    OfficeManager,
}

public enum AppointmentType
{
    Cleaning,
    Exam,
    Filling,
    Crown,
    Consult,
    Emergency,
}

public enum AppointmentStatus
{
    Scheduled,
    Confirmed,
    Arrived,
    InChair,
    Completed,
    Cancelled,
    NoShow, // never arrived; set after the start time has passed
}

// Why a visit was cancelled, for follow-up and reporting.
public enum CancelReason
{
    PatientCancelled,
    LateCancel,
    OfficeRescheduled,
    Other,
}

public class Practice
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required TimeOnly OpenTime { get; set; } // practice wall clock
    public required TimeOnly CloseTime { get; set; }
}

public class Chair
{
    public required string Id { get; init; }
    public required string PracticeId { get; init; }
    public required string Name { get; set; } // e.g. "Chair 1"
    public required string Provider { get; set; } // fake provider name
}

public class Patient
{
    public required string Id { get; init; }
    public required string PracticeId { get; init; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string Phone { get; set; } // fake 555-01xx numbers only
    public string? InsuranceProvider { get; set; } // null = self-pay
}

public class CheckInChecklist
{
    public bool InsuranceVerified { get; set; }
    public bool FormsComplete { get; set; }
    public bool MedicalHistoryReviewed { get; set; }
    public bool CopayCollected { get; set; }
}

public class Appointment
{
    public required string Id { get; init; }
    public required string PracticeId { get; init; }
    public required string PatientId { get; set; }
    public required string ChairId { get; set; }

    // Practice wall-clock time with no time zone, like the app's
    // "2026-11-17T09:00:00" strings. Stored as timestamp without time zone.
    public required DateTime Start { get; set; }
    public required DateTime End { get; set; }

    public required AppointmentType Type { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Scheduled;
    public CheckInChecklist Checklist { get; set; } = new();
    public string Notes { get; set; } = "";
    public CancelReason? CancelReason { get; set; } // set when cancelled

    // Goes up by one with each change to a field a save overwrites (status,
    // notes, cancel reason, chair, time), so a save based on an older copy is
    // refused with a 409 instead of overwriting someone else's change.
    // Checklist ticks merge box by box, so they don't change it.
    public int Version { get; set; } = 1;
}

// A demo staff member. A real deployment gets these from Cognito.
public record StaffUser(string Id, string Name, string Title, Role Role, string PracticeId);
