using FrontDesk.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Data;

// The app's tables. One model, two databases: SQLite on a laptop and
// PostgreSQL (Amazon RDS) in AWS. Each has its own subclass below, because
// EF Core migrations are written for one provider: each subclass owns its
// migrations (Data/Migrations/Sqlite, Data/Migrations/Postgres). The
// endpoints only ever ask for FrontDeskDb.
public abstract class FrontDeskDb(DbContextOptions options) : DbContext(options)
{
    public DbSet<Practice> Practices => Set<Practice>();
    public DbSet<Chair> Chairs => Set<Chair>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<Fee> Fees => Set<Fee>();
    public DbSet<Payment> Payments => Set<Payment>();

    // Patient sign-in (docs/specs/patient-auth-server.md).
    public DbSet<PatientAccount> PatientAccounts => Set<PatientAccount>();
    public DbSet<PatientSession> PatientSessions => Set<PatientSession>();
    public DbSet<PasswordReset> PasswordResets => Set<PasswordReset>();
    public DbSet<LimitTry> LimitTries => Set<LimitTry>();
    public DbSet<DemoEmail> DemoEmails => Set<DemoEmail>();

    // Patients imported from an old system (docs/specs/patient-import.md).
    public DbSet<PatientImportId> PatientImportIds => Set<PatientImportId>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Fee>(e =>
        {
            e.HasOne<Practice>().WithMany().HasForeignKey(f => f.PracticeId);
            e.HasIndex(f => f.PracticeId);
            e.Property(f => f.Category).HasConversion<string>().HasMaxLength(20);
        });

        model.Entity<Payment>(e =>
        {
            e.HasOne<Practice>().WithMany().HasForeignKey(p => p.PracticeId);
            e.HasOne<Appointment>().WithMany().HasForeignKey(p => p.AppointmentId);
            e.HasIndex(p => p.AppointmentId);
            e.Property(p => p.Method).HasConversion<string>().HasMaxLength(10);
        });

        model.Entity<Practice>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(200);
        });

        model.Entity<Chair>(e =>
        {
            e.HasOne<Practice>().WithMany().HasForeignKey(c => c.PracticeId);
            e.HasIndex(c => c.PracticeId);
        });

        model.Entity<Patient>(e =>
        {
            e.HasOne<Practice>().WithMany().HasForeignKey(p => p.PracticeId);
            e.HasIndex(p => p.PracticeId);

            // The plan's terms are one JSON column (jsonb in Postgres); null = self-pay.
            e.OwnsOne(p => p.Insurance, i =>
            {
                i.ToJson();
                i.OwnsOne(c => c.Percent);
            });
        });

        model.Entity<Appointment>(e =>
        {
            e.HasOne<Practice>().WithMany().HasForeignKey(a => a.PracticeId);
            e.HasOne<Chair>().WithMany().HasForeignKey(a => a.ChairId);
            e.HasOne<Patient>().WithMany().HasForeignKey(a => a.PatientId);

            // The day's schedule is read by practice and date.
            e.HasIndex(a => new { a.PracticeId, a.Start });

            // Visit times are practice wall-clock times with no zone
            // (DateTimeKind.Unspecified). Npgsql maps DateTime to
            // "timestamp with time zone" by default and refuses those, so on
            // PostgreSQL they're stored as "timestamp without time zone".
            // (SQLite stores both as text either way.)
            if (Database.IsNpgsql())
            {
                e.Property(a => a.Start).HasColumnType("timestamp without time zone");
                e.Property(a => a.End).HasColumnType("timestamp without time zone");
            }

            // Enums are stored as their names, so the table is readable.
            e.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.CancelReason).HasConversion<string>().HasMaxLength(30);

            // The checklist is four columns on the appointment row.
            e.OwnsOne(a => a.Checklist);

            // Two saves that both passed the version check at the same moment:
            // the database refuses the second (UPDATE ... WHERE Version = old),
            // and the endpoint turns that into the same 409.
            e.Property(a => a.Version).IsConcurrencyToken();
        });

        // ── Patient sign-in. Email is stored lower-cased, so a plain unique
        // index means "one account per email, any case" on both databases. ──
        model.Entity<PatientAccount>(e =>
        {
            e.HasKey(a => a.PatientId);
            e.HasOne<Patient>().WithOne().HasForeignKey<PatientAccount>(a => a.PatientId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => a.Email).IsUnique();
            e.Property(a => a.Email).HasMaxLength(254);
            e.Property(a => a.PasswordHash).HasMaxLength(200);
        });

        model.Entity<PatientSession>(e =>
        {
            e.HasKey(s => s.TokenHash);
            e.HasOne<Patient>().WithMany().HasForeignKey(s => s.PatientId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => s.PatientId);
            e.Property(s => s.TokenHash).HasMaxLength(64);
        });

        model.Entity<PasswordReset>(e =>
        {
            e.HasKey(r => r.TokenHash);
            e.HasOne<Patient>().WithMany().HasForeignKey(r => r.PatientId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => r.PatientId);
            e.Property(r => r.TokenHash).HasMaxLength(64);
        });

        model.Entity<LimitTry>(e =>
        {
            e.HasIndex(t => new { t.KeyHash, t.AtMs });
            e.Property(t => t.KeyHash).HasMaxLength(64);
        });

        model.Entity<DemoEmail>(e =>
        {
            e.Property(m => m.To).HasMaxLength(254);
            e.Property(m => m.Subject).HasMaxLength(200);
            e.Property(m => m.Link).HasMaxLength(500);
        });

        // The key means an old ID is imported once per practice, whatever
        // races: the database refuses the second.
        model.Entity<PatientImportId>(e =>
        {
            e.HasKey(i => new { i.PracticeId, i.ExternalId });
            e.HasOne<Practice>().WithMany().HasForeignKey(i => i.PracticeId);
            e.HasOne<Patient>().WithMany().HasForeignKey(i => i.PatientId).OnDelete(DeleteBehavior.Cascade);
            e.Property(i => i.ExternalId).HasMaxLength(64);
        });
    }
}

public sealed class SqliteFrontDeskDb(DbContextOptions<SqliteFrontDeskDb> options) : FrontDeskDb(options);

public sealed class PostgresFrontDeskDb(DbContextOptions<PostgresFrontDeskDb> options) : FrontDeskDb(options);
