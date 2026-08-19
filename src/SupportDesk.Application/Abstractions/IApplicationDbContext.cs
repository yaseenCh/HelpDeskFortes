using Microsoft.EntityFrameworkCore;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Abstractions;

/// <summary>EF Core context abstraction. The Application layer depends on EF Core's
/// provider-neutral API only; PostgreSQL specifics live in Infrastructure.</summary>
public interface IApplicationDbContext
{
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<SupportTeam> SupportTeams { get; }
    DbSet<SupportTeamMember> SupportTeamMembers { get; }
    DbSet<Ticket> Tickets { get; }
    DbSet<TicketSla> TicketSlas { get; }
    DbSet<TicketMessage> TicketMessages { get; }
    DbSet<TicketMessageRecipient> TicketMessageRecipients { get; }
    DbSet<TicketParticipant> TicketParticipants { get; }
    DbSet<TicketAttachment> TicketAttachments { get; }
    DbSet<TicketStatusHistory> TicketStatusHistory { get; }
    DbSet<TicketAssignmentHistory> TicketAssignmentHistory { get; }
    DbSet<TicketPriorityHistory> TicketPriorityHistory { get; }
    DbSet<Tag> Tags { get; }
    DbSet<TicketTag> TicketTags { get; }
    DbSet<RoutingRule> RoutingRules { get; }
    DbSet<RoutingRuleCondition> RoutingRuleConditions { get; }
    DbSet<SlaPolicy> SlaPolicies { get; }
    DbSet<BusinessCalendar> BusinessCalendars { get; }
    DbSet<BusinessHours> BusinessHours { get; }
    DbSet<BusinessHoliday> BusinessHolidays { get; }
    DbSet<EmailMailbox> EmailMailboxes { get; }
    DbSet<EmailSubscription> EmailSubscriptions { get; }
    DbSet<EmailSyncState> EmailSyncStates { get; }
    DbSet<EmailProcessingLog> EmailProcessingLogs { get; }
    DbSet<EmailTemplate> EmailTemplates { get; }
    DbSet<SecureActionToken> SecureActionTokens { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<BackgroundJob> BackgroundJobs { get; }
    DbSet<SystemSetting> SystemSettings { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
