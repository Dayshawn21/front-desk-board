using FrontDesk.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FrontDesk.Api.Data;

public class FrontDeskDb(DbContextOptions<FrontDeskDb> options) : DbContext(options)
{
    public DbSet<Practice> Practices => Set<Practice>();
    public DbSet<Chair> Chairs => Set<Chair>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    protected override void OnModelCreating(ModelBuilder model)
    {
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
        });

        model.Entity<Appointment>(e =>
        {
            e.HasOne<Practice>().WithMany().HasForeignKey(a => a.PracticeId);
            e.HasOne<Chair>().WithMany().HasForeignKey(a => a.ChairId);
            e.HasOne<Patient>().WithMany().HasForeignKey(a => a.PatientId);

            // The day's schedule is read by practice and date.
            e.HasIndex(a => new { a.PracticeId, a.Start });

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
