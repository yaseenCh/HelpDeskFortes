using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Infrastructure.Persistence;

public class SupportDeskDbContext : DbContext, IApplicationDbContext
{
    public SupportDeskDbContext(DbContextOptions<SupportDeskDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<SupportTeam> SupportTeams => Set<SupportTeam>();
    public DbSet<SupportTeamMember> SupportTeamMembers => Set<SupportTeamMember>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketSla> TicketSlas => Set<TicketSla>();
    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    public DbSet<TicketMessageRecipient> TicketMessageRecipients => Set<TicketMessageRecipient>();
    public DbSet<TicketParticipant> TicketParticipants => Set<TicketParticipant>();
    public DbSet<TicketAttachment> TicketAttachments => Set<TicketAttachment>();
    public DbSet<TicketStatusHistory> TicketStatusHistory => Set<TicketStatusHistory>();
    public DbSet<TicketAssignmentHistory> TicketAssignmentHistory => Set<TicketAssignmentHistory>();
    public DbSet<TicketPriorityHistory> TicketPriorityHistory => Set<TicketPriorityHistory>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TicketTag> TicketTags => Set<TicketTag>();
    public DbSet<RoutingRule> RoutingRules => Set<RoutingRule>();
    public DbSet<RoutingRuleCondition> RoutingRuleConditions => Set<RoutingRuleCondition>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<BusinessCalendar> BusinessCalendars => Set<BusinessCalendar>();
    public DbSet<BusinessHours> BusinessHours => Set<BusinessHours>();
    public DbSet<BusinessHoliday> BusinessHolidays => Set<BusinessHoliday>();
    public DbSet<EmailMailbox> EmailMailboxes => Set<EmailMailbox>();
    public DbSet<EmailSubscription> EmailSubscriptions => Set<EmailSubscription>();
    public DbSet<EmailSyncState> EmailSyncStates => Set<EmailSyncState>();
    public DbSet<EmailProcessingLog> EmailProcessingLogs => Set<EmailProcessingLog>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<SecureActionToken> SecureActionTokens => Set<SecureActionToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<BackgroundJob> BackgroundJobs => Set<BackgroundJob>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    /// <summary>Infrastructure-only counter rows backing concurrency-safe ticket numbers.</summary>
    public DbSet<TicketSequence> TicketSequences => Set<TicketSequence>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<TicketSequence>(e =>
        {
            e.HasKey(x => x.Year);
            e.ToTable("TicketSequences");
        });

        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.ExternalObjectId);
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.ExternalObjectId).HasMaxLength(64);
            e.Property(x => x.PasswordHash).HasMaxLength(500);
        });

        b.Entity<Role>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Name).HasMaxLength(50);
        });

        b.Entity<UserRole>(e =>
        {
            e.HasKey(x => new { x.UserId, x.RoleId });
            e.HasOne(x => x.User).WithMany(u => u.Roles).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SupportTeam>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne(x => x.Mailbox).WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.BusinessCalendar).WithMany().HasForeignKey(x => x.BusinessCalendarId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<SupportTeamMember>(e =>
        {
            e.HasKey(x => new { x.SupportTeamId, x.UserId });
            e.HasOne(x => x.SupportTeam).WithMany(t => t.Members).HasForeignKey(x => x.SupportTeamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany(u => u.TeamMemberships).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Ticket>(e =>
        {
            e.HasIndex(x => x.TicketNumber).IsUnique();
            e.Property(x => x.TicketNumber).HasMaxLength(30);
            e.Property(x => x.Subject).HasMaxLength(500);
            e.Property(x => x.RequesterEmail).HasMaxLength(320);
            e.Property(x => x.RequesterName).HasMaxLength(200);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => new { x.SupportTeamId, x.Status });
            e.HasIndex(x => x.AssignedToUserId);
            e.HasIndex(x => x.RequesterEmail);
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasIndex(x => x.LastActivityAtUtc);
            e.HasOne(x => x.SupportTeam).WithMany().HasForeignKey(x => x.SupportTeamId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.AssignedToUser).WithMany().HasForeignKey(x => x.AssignedToUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Mailbox).WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.PreviousTicket).WithMany().HasForeignKey(x => x.PreviousTicketId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Sla).WithOne(s => s.Ticket!).HasForeignKey<TicketSla>(s => s.TicketId).OnDelete(DeleteBehavior.Cascade);
            // PostgreSQL system column xmin as optimistic concurrency token.
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        b.Entity<TicketSla>(e =>
        {
            e.HasIndex(x => x.TicketId).IsUnique();
            e.HasIndex(x => x.FirstResponseDueAtUtc);
            e.HasIndex(x => x.ResolutionDueAtUtc);
            e.HasOne(x => x.SlaPolicy).WithMany().HasForeignKey(x => x.SlaPolicyId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<TicketMessage>(e =>
        {
            e.HasIndex(x => x.TicketId);
            e.HasIndex(x => x.InternetMessageId);
            e.HasIndex(x => x.GraphConversationId);
            // Idempotency: the same mailbox message may be stored at most once.
            e.HasIndex(x => new { x.MailboxId, x.GraphMessageId }).IsUnique()
                .HasFilter("\"GraphMessageId\" IS NOT NULL AND \"MailboxId\" IS NOT NULL");
            e.HasIndex(x => new { x.MailboxId, x.InternetMessageId, x.Direction })
                .HasDatabaseName("IX_TicketMessages_Mailbox_InternetMessageId");
            e.Property(x => x.FromEmail).HasMaxLength(320);
            e.Property(x => x.FromName).HasMaxLength(200);
            e.Property(x => x.Subject).HasMaxLength(500);
            e.Property(x => x.InternetMessageId).HasMaxLength(500);
            e.Property(x => x.InReplyTo).HasMaxLength(500);
            e.Property(x => x.GraphMessageId).HasMaxLength(512);
            e.Property(x => x.GraphConversationId).HasMaxLength(512);
            e.HasOne(x => x.Ticket).WithMany(t => t.Messages).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Mailbox).WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.SentByConsultant).WithMany().HasForeignKey(x => x.SentByConsultantId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<TicketMessageRecipient>(e =>
        {
            e.HasIndex(x => x.TicketMessageId);
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne(x => x.TicketMessage).WithMany(m => m.Recipients).HasForeignKey(x => x.TicketMessageId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TicketParticipant>(e =>
        {
            e.HasIndex(x => new { x.TicketId, x.Email }).IsUnique();
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne(x => x.Ticket).WithMany(t => t.Participants).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TicketAttachment>(e =>
        {
            e.HasIndex(x => x.TicketId);
            e.HasIndex(x => x.TicketMessageId);
            e.Property(x => x.FileName).HasMaxLength(300);
            e.Property(x => x.ContentType).HasMaxLength(200);
            e.Property(x => x.StorageKey).HasMaxLength(600);
            e.HasOne(x => x.Ticket).WithMany(t => t.Attachments).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.TicketMessage).WithMany(m => m.Attachments).HasForeignKey(x => x.TicketMessageId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<TicketStatusHistory>(e =>
        {
            e.HasIndex(x => x.TicketId);
            e.HasOne(x => x.Ticket).WithMany(t => t.StatusHistory).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TicketAssignmentHistory>(e =>
        {
            e.HasIndex(x => x.TicketId);
            e.HasOne(x => x.Ticket).WithMany(t => t.AssignmentHistory).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TicketPriorityHistory>(e =>
        {
            e.HasIndex(x => x.TicketId);
            e.HasOne(x => x.Ticket).WithMany(t => t.PriorityHistory).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Tag>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Color).HasMaxLength(20);
        });

        b.Entity<TicketTag>(e =>
        {
            e.HasKey(x => new { x.TicketId, x.TagId });
            e.HasOne(x => x.Ticket).WithMany(t => t.Tags).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Tag).WithMany().HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RoutingRule>(e =>
        {
            e.HasIndex(x => x.Priority);
            e.Property(x => x.RuleName).HasMaxLength(200);
            e.HasOne(x => x.DestinationTeam).WithMany().HasForeignKey(x => x.DestinationTeamId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RoutingRuleCondition>(e =>
        {
            e.Property(x => x.Value).HasMaxLength(2000);
            e.HasOne(x => x.RoutingRule).WithMany(r => r.Conditions).HasForeignKey(x => x.RoutingRuleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SlaPolicy>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => new { x.SupportTeamId, x.Priority });
            e.HasOne(x => x.SupportTeam).WithMany().HasForeignKey(x => x.SupportTeamId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BusinessCalendar>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TimezoneId).HasMaxLength(100);
        });

        b.Entity<BusinessHours>(e =>
        {
            e.HasIndex(x => new { x.BusinessCalendarId, x.DayOfWeek }).IsUnique();
            e.HasOne(x => x.BusinessCalendar).WithMany(c => c.Hours).HasForeignKey(x => x.BusinessCalendarId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BusinessHoliday>(e =>
        {
            e.HasIndex(x => new { x.BusinessCalendarId, x.Date }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne(x => x.BusinessCalendar).WithMany(c => c.Holidays).HasForeignKey(x => x.BusinessCalendarId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EmailMailbox>(e =>
        {
            e.HasIndex(x => x.Address).IsUnique();
            e.Property(x => x.Address).HasMaxLength(320);
            e.Property(x => x.DisplayName).HasMaxLength(200);
        });

        b.Entity<EmailSubscription>(e =>
        {
            e.HasIndex(x => x.GraphSubscriptionId).IsUnique();
            e.Property(x => x.GraphSubscriptionId).HasMaxLength(200);
            e.Property(x => x.ClientState).HasMaxLength(200);
            e.HasOne(x => x.Mailbox).WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EmailSyncState>(e =>
        {
            e.HasIndex(x => new { x.MailboxId, x.FolderName }).IsUnique();
            e.Property(x => x.FolderName).HasMaxLength(100);
            e.HasOne(x => x.Mailbox).WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EmailProcessingLog>(e =>
        {
            e.HasIndex(x => new { x.MailboxId, x.GraphMessageId }).IsUnique();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.FirstSeenAtUtc);
            e.Property(x => x.GraphMessageId).HasMaxLength(512);
            e.Property(x => x.InternetMessageId).HasMaxLength(500);
            e.Property(x => x.Subject).HasMaxLength(500);
            e.Property(x => x.FromEmail).HasMaxLength(320);
            e.Property(x => x.Error).HasMaxLength(2000);
            e.HasOne(x => x.Mailbox).WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EmailTemplate>(e =>
        {
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.SubjectTemplate).HasMaxLength(500);
        });

        b.Entity<SecureActionToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.ExpiresAtUtc);
            e.HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.TimestampUtc);
            e.HasIndex(x => new { x.Entity, x.EntityId });
            e.Property(x => x.Actor).HasMaxLength(320);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.Entity).HasMaxLength(100);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.TraceId).HasMaxLength(64);
        });

        b.Entity<BackgroundJob>(e =>
        {
            e.HasIndex(x => new { x.Status, x.RunAtUtc });
            e.Property(x => x.JobType).HasMaxLength(200);
            e.Property(x => x.DedupKey).HasMaxLength(300);
            e.HasIndex(x => x.DedupKey).IsUnique().HasFilter("\"Status\" = 0 AND \"DedupKey\" IS NOT NULL");
        });

        b.Entity<SystemSetting>(e =>
        {
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(2000);
            e.Property(x => x.Description).HasMaxLength(500);
        });
    }
}
