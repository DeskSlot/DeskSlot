using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

public class AppDbContext : DbContext
{
    public const string ActivePerServiceIndex = "UX_Reservations_ActivePerService";

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    /// <summary>True if saving failed on the unique index for active reservations (SQLite reports the columns, not the name).</summary>
    public static bool IsActivePerServiceViolation(DbUpdateException e) =>
        e.InnerException is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 19 } s
        && s.Message.Contains("Reservations.Sam, Reservations.ServiceId", StringComparison.Ordinal);

    public DbSet<Service> Services => Set<Service>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<Hold> Holds => Set<Hold>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<CapacityOverride> CapacityOverrides => Set<CapacityOverride>();
    public DbSet<LocalUser> LocalUsers => Set<LocalUser>();
    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();
    public DbSet<CalendarSync> CalendarSync => Set<CalendarSync>();
    public DbSet<Person> People => Set<Person>();
    public DbSet<Reminder> Reminders => Set<Reminder>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<DeskCancellation> DeskCancellations => Set<DeskCancellation>();
    public DbSet<DayReportSend> DayReports => Set<DayReportSend>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserIdentity> UserIdentities => Set<UserIdentity>();
    public DbSet<ServiceAccessRule> ServiceAccessRules => Set<ServiceAccessRule>();
    public DbSet<ServiceAccessCondition> ServiceAccessConditions => Set<ServiceAccessCondition>();
    public DbSet<PersonalAccess> PersonalAccess => Set<PersonalAccess>();
    public DbSet<ServiceAssetType> ServiceAssetTypes => Set<ServiceAssetType>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<CampaignService> CampaignServices => Set<CampaignService>();
    public DbSet<CampaignPerson> CampaignPeople => Set<CampaignPerson>();
    public DbSet<CampaignMail> CampaignMails => Set<CampaignMail>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Reservation>().HasIndex(r => r.StartUtc);
        b.Entity<Reservation>().HasIndex(r => r.Sam);
        b.Entity<Reservation>().HasIndex(r => r.TokenHash).IsUnique();
        // At most one active (Booked or Attended) reservation per user per service; Cancelled and NoShow may repeat.
        b.Entity<Reservation>().HasIndex(r => new { r.Sam, r.ServiceId }).IsUnique()
            // Only Booked: Attended, NoShow, Cancelled and Unregistered never block a new booking.
            .HasFilter($"\"Status\" = {(int)ReservationStatus.Booked}")
            .HasDatabaseName(ActivePerServiceIndex);
        b.Entity<Hold>().HasIndex(h => h.ExpiresUtc);
        b.Entity<Hold>().HasIndex(h => h.Sam);
        b.Entity<Setting>().HasKey(x => x.Key);
        b.Entity<LocalUser>().HasIndex(u => u.Username).IsUnique();
        b.Entity<AuditEntry>().HasIndex(a => a.WhenUtc);
        // Calendar outbox: one row per reservation. DesiredVersion is a concurrency token, so a worker never saves a
        // result over a change of the reservation it has not seen.
        b.Entity<CalendarSync>().HasKey(x => x.ReservationId);
        b.Entity<CalendarSync>().HasOne<Reservation>().WithOne().HasForeignKey<CalendarSync>(x => x.ReservationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<CalendarSync>().Property(x => x.DesiredVersion).IsConcurrencyToken();
        b.Entity<CalendarSync>().HasIndex(x => new { x.State, x.NextAttemptUtc });
        // Reminders: one row per reservation, so a reminder is never sent twice for the same appointment.
        b.Entity<Reminder>().HasKey(x => x.ReservationId);
        b.Entity<Reminder>().HasOne<Reservation>().WithOne().HasForeignKey<Reminder>(x => x.ReservationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Reminder>().HasIndex(x => new { x.State, x.NextAttemptUtc });
        // Invitations again after Niet verschenen: one row per reservation, so at most one per appointment.
        b.Entity<Invitation>().HasKey(x => x.ReservationId);
        b.Entity<Invitation>().HasOne<Reservation>().WithOne().HasForeignKey<Invitation>(x => x.ReservationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Invitation>().HasIndex(x => new { x.State, x.NextAttemptUtc });
        // Cancelled by the desk: one row per reservation, so at most one mail per appointment; the reason goes
        // with the reservation (cascade) and with the anonymisation of the clean-up task.
        b.Entity<DeskCancellation>().HasKey(x => x.ReservationId);
        b.Entity<DeskCancellation>().HasOne<Reservation>().WithOne().HasForeignKey<DeskCancellation>(x => x.ReservationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DeskCancellation>().HasIndex(x => new { x.State, x.NextAttemptUtc });
        // The day report by e-mail: one row per report date, so a report goes at most once per date.
        b.Entity<DayReportSend>().ToTable("DayReports").HasKey(x => x.ReportDate);
        b.Entity<DayReportSend>().HasIndex(x => x.State);
        // Last known address per user key. The key is neutral text without a length limit.
        b.Entity<Person>().HasKey(x => x.Sam);
        // Users who sign in with SSO: an internal id plus external identities, unique per (provider, value).
        b.Entity<AppUser>().ToTable("Users").HasKey(u => u.Id);
        b.Entity<UserIdentity>().ToTable("UserIdentities");
        b.Entity<UserIdentity>().HasIndex(i => new { i.Provider, i.Value }).IsUnique();
        b.Entity<UserIdentity>().HasIndex(i => i.UserId);
        b.Entity<UserIdentity>().HasOne<AppUser>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Restrict);
        // Access rules per service: rules with conditions; operator and kind as text, the values of a
        // condition as a JSON list in one text column (EF value conversion, no provider-specific type).
        b.Entity<ServiceAccessRule>().ToTable("ServiceAccessRules");
        b.Entity<ServiceAccessRule>().HasIndex(r => r.ServiceId);
        b.Entity<ServiceAccessRule>().HasOne<Service>().WithMany().HasForeignKey(r => r.ServiceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ServiceAccessRule>().Property(r => r.Kind).HasConversion<string>();
        b.Entity<ServiceAccessRule>().HasMany(r => r.Conditions).WithOne().HasForeignKey(c => c.RuleId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ServiceAccessCondition>().ToTable("ServiceAccessConditions");
        b.Entity<ServiceAccessCondition>().Property(c => c.Operator).HasConversion<string>();
        b.Entity<ServiceAccessCondition>().Property(c => c.Values).HasConversion(
            v => System.Text.Json.JsonSerializer.Serialize(v, (System.Text.Json.JsonSerializerOptions?)null),
            v => System.Text.Json.JsonSerializer.Deserialize<List<string>>(v, (System.Text.Json.JsonSerializerOptions?)null) ?? new List<string>(),
            new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<string>>(
                (a, b) => a!.SequenceEqual(b!), v => v.Aggregate(0, (h, x) => HashCode.Combine(h, x.GetHashCode())), v => v.ToList()));
        // Personal exceptions: one per person per service through PersonKey (no filtered index,
        // so nothing provider-specific); kind as text. The user id is neutral text, like the user key elsewhere.
        // The Soorten of a service for the TOPdesk filter: they go with the service.
        b.Entity<ServiceAssetType>().ToTable("ServiceAssetTypes");
        b.Entity<ServiceAssetType>().HasIndex(t => t.ServiceId);
        b.Entity<ServiceAssetType>().HasOne<Service>().WithMany().HasForeignKey(t => t.ServiceId).OnDelete(DeleteBehavior.Cascade);
        // The invitation campaign: settings only; the services of a campaign go with the campaign and with the service.
        b.Entity<Campaign>().ToTable("Campaigns");
        b.Entity<Campaign>().Property(c => c.Status).HasConversion<int>();
        b.Entity<CampaignService>().ToTable("CampaignServices").HasKey(x => new { x.CampaignId, x.ServiceId });
        b.Entity<CampaignService>().HasIndex(x => x.ServiceId);
        b.Entity<CampaignService>().HasOne<Campaign>().WithMany(c => c.Services).HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<CampaignService>().HasOne<Service>().WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Cascade);
        // The participants go with the campaign, the mails with the participant. No foreign key to
        // the service or the reservation: a participant keeps its history when those go (the retention cleans it up).
        b.Entity<CampaignPerson>().ToTable("CampaignPeople");
        b.Entity<CampaignPerson>().Property(p => p.State).HasConversion<int>();
        b.Entity<CampaignPerson>().HasIndex(p => new { p.CampaignId, p.TopdeskId }).IsUnique();
        b.Entity<CampaignPerson>().HasIndex(p => p.UsernameKey);
        b.Entity<CampaignPerson>().HasIndex(p => p.Email);
        b.Entity<CampaignPerson>().HasIndex(p => p.ReservationId);
        b.Entity<CampaignPerson>().HasOne<Campaign>().WithMany().HasForeignKey(p => p.CampaignId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<CampaignMail>().ToTable("CampaignMails");
        b.Entity<CampaignMail>().Property(m => m.Kind).HasConversion<int>();
        b.Entity<CampaignMail>().Property(m => m.State).HasConversion<int>();
        b.Entity<CampaignMail>().HasIndex(m => new { m.PersonId, m.Kind, m.Number }).IsUnique();
        b.Entity<CampaignMail>().HasIndex(m => new { m.CampaignId, m.CreatedUtc });
        b.Entity<CampaignMail>().HasIndex(m => m.SentUtc);
        b.Entity<CampaignMail>().HasOne<CampaignPerson>().WithMany().HasForeignKey(m => m.PersonId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PersonalAccess>().ToTable("PersonalAccess");
        b.Entity<PersonalAccess>().HasIndex(p => new { p.ServiceId, p.PersonKey }).IsUnique();
        b.Entity<PersonalAccess>().HasIndex(p => p.PersonKey);
        b.Entity<PersonalAccess>().HasIndex(p => p.UserId);
        b.Entity<PersonalAccess>().HasOne<Service>().WithMany().HasForeignKey(p => p.ServiceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PersonalAccess>().Property(p => p.Kind).HasConversion<string>();
    }
}
