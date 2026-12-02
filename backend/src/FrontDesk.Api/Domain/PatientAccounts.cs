namespace FrontDesk.Api.Domain;

// The patient side's sign-in records (docs/specs/patient-auth-server.md).
// Nothing secret is stored in clear: passwords as a PasswordHasher hash,
// session and reset tokens as their SHA-256, rate-limit keys (which hold an
// email or a patient id) as their SHA-256 too. Times are Unix milliseconds
// on the real clock, never Demo:Now: a bigint compares the same way on
// SQLite and PostgreSQL.

// One per patient who can sign in. Email is stored trimmed and lower-cased,
// and is unique.
public class PatientAccount
{
    public required string PatientId { get; init; }
    public required string Email { get; init; }
    public required string PasswordHash { get; set; }
}

public class PatientSession
{
    public required string TokenHash { get; init; }
    public required string PatientId { get; init; }
    public required long CreatedAtMs { get; init; }
    public required long LastSeenAtMs { get; set; }
}

// A forgot-password link: works once, until ExpiresAtMs. At most one per patient.
public class PasswordReset
{
    public required string TokenHash { get; init; }
    public required string PatientId { get; init; }
    public required long ExpiresAtMs { get; init; }
}

// One counted try against a rate limit (see PatientLimits).
public class LimitTry
{
    public long Id { get; init; }
    public required string KeyHash { get; init; }
    public required long AtMs { get; init; }
}

// An email the demo "sent". Readable at /api/patient/demo-inbox in Demo mode
// only; a real deployment would hand it to an email service instead.
public class DemoEmail
{
    public long Id { get; init; }
    public required string To { get; init; }
    public required string Subject { get; init; }
    public required string Body { get; init; }
    public required string Link { get; init; }
    public required long SentAtMs { get; init; }
}
