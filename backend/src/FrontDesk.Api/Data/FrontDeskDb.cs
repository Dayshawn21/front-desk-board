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
    }
}

public sealed class SqliteFrontDeskDb(DbContextOptions<SqliteFrontDeskDb> options) : FrontDeskDb(options);

public sealed class PostgresFrontDeskDb(DbContextOptions<PostgresFrontDeskDb> options) : FrontDeskDb(options);
