using mail_automation.Entities;
using mail_automation.Entities.JobAutomation;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Data;

public class CareerMailerDbContext : DbContext
{
    public CareerMailerDbContext(DbContextOptions<CareerMailerDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<MailTemplate> MailTemplates => Set<MailTemplate>();
    public DbSet<Resume> Resumes => Set<Resume>();
    public DbSet<EmailHistory> EmailHistory => Set<EmailHistory>();
    public DbSet<EmailBatch> EmailBatches => Set<EmailBatch>();
    public DbSet<EmailBatchRecipient> EmailBatchRecipients => Set<EmailBatchRecipient>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<UserSmtpConfiguration> UserSmtpConfigurations => Set<UserSmtpConfiguration>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();

    // ── Job Automation (separate module — additive) ──────────────────────────
    public DbSet<JobPreference> JobPreferences => Set<JobPreference>();
    public DbSet<HiringPost> HiringPosts => Set<HiringPost>();
    public DbSet<DiscoveredJob> DiscoveredJobs => Set<DiscoveredJob>();
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();
    public DbSet<AutomationSettings> AutomationSettings => Set<AutomationSettings>();
    public DbSet<AutomationLog> AutomationLogs => Set<AutomationLog>();
    public DbSet<JobSourceConnection> JobSourceConnections => Set<JobSourceConnection>();
    public DbSet<ProviderSyncLog> ProviderSyncLogs => Set<ProviderSyncLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(x => x.Email).IsUnique();
        b.Entity<User>().Ignore(x => x.DisplayName);
        b.Entity<MailTemplate>().HasIndex(x => new { x.UserId, x.TemplateName }).IsUnique();
        b.Entity<Resume>().HasIndex(x => new { x.UserId, x.IsActive });
        b.Entity<EmailHistory>().HasIndex(x => new { x.UserId, x.CreatedDate });
        b.Entity<EmailHistory>().HasIndex(x => x.RecipientEmail);
        b.Entity<EmailBatch>().HasIndex(x => x.BatchId).IsUnique();
        b.Entity<EmailBatch>().Property(x => x.IdempotencyKey).HasMaxLength(128);
        b.Entity<EmailBatch>().Property(x => x.RequestHash).HasMaxLength(64);
        b.Entity<EmailBatch>().HasIndex(x => new { x.UserId, x.IdempotencyKey })
            .IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL");
        b.Entity<UserSmtpConfiguration>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<ActivityLog>().HasIndex(x => new { x.UserId, x.CreatedDate });

        // Job Automation indexes
        b.Entity<JobPreference>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<JobPreference>().Property(x => x.CountryCode).HasMaxLength(2).HasDefaultValue("in");
        b.Entity<JobPreference>().Property(x => x.MinExperienceYears).HasPrecision(5, 2);
        b.Entity<JobPreference>().Property(x => x.MaxExperienceYears).HasPrecision(5, 2);
        b.Entity<HiringPost>().HasIndex(x => new { x.UserId, x.CreatedDate });
        b.Entity<DiscoveredJob>().HasIndex(x => new { x.UserId, x.Status });
        b.Entity<DiscoveredJob>().HasIndex(x => new { x.UserId, x.HiringPostId });
        b.Entity<DiscoveredJob>().Property(x => x.SourceProvider).HasMaxLength(64);
        b.Entity<DiscoveredJob>().Property(x => x.ExternalJobId).HasMaxLength(1024);
        b.Entity<DiscoveredJob>().HasIndex(x => new { x.UserId, x.SourceProvider });
        b.Entity<JobApplication>().HasIndex(x => new { x.UserId, x.CreatedDate });
        b.Entity<AutomationSettings>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<AutomationLog>().HasIndex(x => new { x.UserId, x.CreatedDate });
        b.Entity<JobSourceConnection>().HasIndex(x => new { x.UserId, x.ProviderKey }).IsUnique();
        b.Entity<JobSourceConnection>().HasIndex(x => new { x.UserId, x.IsEnabled });
        b.Entity<ProviderSyncLog>().HasIndex(x => new { x.UserId, x.StartedDate });
        // Duplicate protection: one application per user per discovered job
        b.Entity<JobApplication>().HasIndex(x => new { x.UserId, x.DiscoveredJobId })
            .IsUnique()
            .HasFilter("[Status] != 'Cancelled'");
        // Fingerprint index for cross-source dedup
        b.Entity<DiscoveredJob>().HasIndex(x => new { x.UserId, x.JobFingerprint })
            .HasFilter("[JobFingerprint] IS NOT NULL");
    }
}
