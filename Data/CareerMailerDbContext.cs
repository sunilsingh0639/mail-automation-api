using mail_automation.Entities;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Data;

public class CareerMailerDbContext : DbContext
{
    public CareerMailerDbContext(DbContextOptions<CareerMailerDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<GoogleAccount> GoogleAccounts => Set<GoogleAccount>();
    public DbSet<MailTemplate> MailTemplates => Set<MailTemplate>();
    public DbSet<Resume> Resumes => Set<Resume>();
    public DbSet<EmailHistory> EmailHistory => Set<EmailHistory>();
    public DbSet<EmailBatch> EmailBatches => Set<EmailBatch>();
    public DbSet<EmailBatchRecipient> EmailBatchRecipients => Set<EmailBatchRecipient>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(x => x.Email).IsUnique();
        b.Entity<User>().HasIndex(x => x.GoogleSubject)
            .IsUnique()
            .HasFilter("[GoogleSubject] IS NOT NULL");
        b.Entity<GoogleAccount>().HasIndex(x => x.UserId).IsUnique();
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
    }
}
