using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Options;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Infrastructure.Persistence;

/// <summary>Applies EF migrations and seeds required reference data. Sample/demo data
/// (consultants, tickets) is seeded ONLY in development.</summary>
public class DbInitializer
{
    private readonly SupportDeskDbContext _db;
    private readonly MailboxOptions _mailboxOptions;
    private readonly TicketOptions _ticketOptions;
    private readonly AuthOptions _authOptions;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly ILogger<DbInitializer> _logger;

    public DbInitializer(
        SupportDeskDbContext db,
        IOptions<MailboxOptions> mailboxOptions,
        IOptions<TicketOptions> ticketOptions,
        IOptions<AuthOptions> authOptions,
        IPasswordHasher<User> passwordHasher,
        ILogger<DbInitializer> logger)
    {
        _db = db;
        _mailboxOptions = mailboxOptions.Value;
        _ticketOptions = ticketOptions.Value;
        _authOptions = authOptions.Value;
        _passwordHasher = passwordHasher;
        _logger = logger;
    }

    public async Task InitializeAsync(bool applyMigrations, bool seedDevelopmentData, CancellationToken ct = default)
    {
        if (applyMigrations)
        {
            var pending = (await _db.Database.GetPendingMigrationsAsync(ct)).ToList();
            if (pending.Count > 0)
            {
                _logger.LogInformation("Applying {Count} pending migrations: {Migrations}", pending.Count, string.Join(", ", pending));
                await _db.Database.MigrateAsync(ct);
            }
        }

        await SeedReferenceDataAsync(ct);
        await SeedStaffAccountsAsync(ct);
        if (seedDevelopmentData)
        {
            await SeedDevelopmentDataAsync(ct);
        }
    }

    /// <summary>Idempotently creates the real staff accounts (admin + consultants) with
    /// local passwords and team memberships. Existing users are never modified, so
    /// password changes made through the admin UI stick.</summary>
    private async Task SeedStaffAccountsAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var adminRole = await _db.Roles.FirstAsync(r => r.Name == Role.Admin, ct);
        var consultantRole = await _db.Roles.FirstAsync(r => r.Name == Role.Consultant, ct);
        var teams = await _db.SupportTeams.Where(t => !t.IsDeleted).ToListAsync(ct);

        async Task EnsureUserAsync(string email, string displayName, bool isAdmin, string? teamName)
        {
            var normalized = email.Trim().ToLowerInvariant();
            var user = await _db.Users.Include(u => u.Roles)
                .FirstOrDefaultAsync(u => u.Email == normalized, ct);
            if (user is null)
            {
                user = new User { Email = normalized, DisplayName = displayName, CreatedAtUtc = now, CreatedBy = "seed" };
                user.PasswordHash = _passwordHasher.HashPassword(user, _authOptions.SeedUserPassword);
                _db.Users.Add(user);
                _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = consultantRole.Id });
                if (isAdmin)
                {
                    _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = adminRole.Id });
                }

                _logger.LogInformation("Seeded staff account {Email}", normalized);
            }

            if (teamName is not null && teams.FirstOrDefault(t => t.Name == teamName) is { } team &&
                !await _db.SupportTeamMembers.AnyAsync(m => m.UserId == user.Id && m.SupportTeamId == team.Id, ct))
            {
                _db.SupportTeamMembers.Add(new SupportTeamMember { SupportTeamId = team.Id, UserId = user.Id, AddedAtUtc = now, AddedBy = "seed" });
            }
        }

        await EnsureUserAsync("admin@systemsltd.com", "Administrator", isAdmin: true, teamName: null);
        await EnsureUserAsync("syed.ahsanali@systemsltd.com", "Ahsan Ali", isAdmin: false, teamName: "SAP FICO");
        await EnsureUserAsync("zeeshan.azhar@systemsltd.com", "Zeeshan Azhar", isAdmin: false, teamName: "SAP SD");
        await EnsureUserAsync("kabir.tareen@systemsltd.com", "Kabir Khan", isAdmin: false, teamName: "SAP MM");

        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedReferenceDataAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        // Roles
        foreach (var roleName in new[] { Role.Admin, Role.Consultant })
        {
            if (!await _db.Roles.AnyAsync(r => r.Name == roleName, ct))
            {
                _db.Roles.Add(new Role { Name = roleName });
            }
        }

        // Default business calendar (Mon-Fri 08:00-17:00 Asia/Dubai)
        if (!await _db.BusinessCalendars.AnyAsync(ct))
        {
            var calendar = new BusinessCalendar
            {
                Name = "Default Business Hours",
                TimezoneId = "Asia/Dubai",
                IsDefault = true,
                CreatedAtUtc = now,
                CreatedBy = "seed",
            };
            foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
            {
                calendar.Hours.Add(new BusinessHours
                {
                    DayOfWeek = day,
                    StartTime = new TimeOnly(8, 0),
                    EndTime = new TimeOnly(17, 0),
                });
            }

            _db.BusinessCalendars.Add(calendar);
        }

        // Default mailbox
        EmailMailbox? mailbox = null;
        if (!string.IsNullOrWhiteSpace(_mailboxOptions.SupportMailbox))
        {
            var address = _mailboxOptions.SupportMailbox.Trim().ToLowerInvariant();
            mailbox = await _db.EmailMailboxes.FirstOrDefaultAsync(m => m.Address == address, ct);
            if (mailbox is null)
            {
                mailbox = new EmailMailbox
                {
                    Address = address,
                    DisplayName = _mailboxOptions.DisplayName,
                    IsActive = true,
                    IsDefault = true,
                    CreatedAtUtc = now,
                    CreatedBy = "seed",
                };
                _db.EmailMailboxes.Add(mailbox);
            }
        }

        // Support teams
        var teamNames = new[] { "SAP FICO", "SAP SD", "SAP MM", "SAP HCM", "SAP Technical" };
        var teams = new Dictionary<string, SupportTeam>();
        foreach (var name in teamNames)
        {
            var team = await _db.SupportTeams.FirstOrDefaultAsync(t => t.Name == name, ct);
            if (team is null)
            {
                team = new SupportTeam { Name = name, IsActive = true, CreatedAtUtc = now, CreatedBy = "seed" };
                _db.SupportTeams.Add(team);
            }

            teams[name] = team;
        }

        // Routing rules
        if (!await _db.RoutingRules.AnyAsync(ct))
        {
            void AddRule(string name, int priority, string team, string keywords)
            {
                _db.RoutingRules.Add(new RoutingRule
                {
                    RuleName = name,
                    Priority = priority,
                    Enabled = true,
                    DestinationTeamId = teams[team].Id,
                    CreatedAtUtc = now,
                    CreatedBy = "seed",
                    Conditions =
                    [
                        new RoutingRuleCondition
                        {
                            SourceField = RoutingSourceField.SubjectOrBody,
                            Operator = RoutingOperator.ContainsAny,
                            Value = keywords,
                        },
                    ],
                });
            }

            AddRule("FICO keywords", 10, "SAP FICO", "invoice;finance;payment;GL;posting");
            AddRule("SD keywords", 20, "SAP SD", "sales order;delivery;billing;pricing");
            AddRule("MM keywords", 30, "SAP MM", "purchase order;vendor;material;inventory");
            AddRule("HCM keywords", 40, "SAP HCM", "payroll;leave;personnel;time sheet;hr");
            AddRule("Technical keywords", 50, "SAP Technical", "abap;short dump;transport;basis;authorization;performance");
        }

        // SLA policies (business minutes)
        if (!await _db.SlaPolicies.AnyAsync(ct))
        {
            _db.SlaPolicies.AddRange(
                new SlaPolicy { Name = "Critical", Priority = TicketPriority.Critical, FirstResponseMinutes = 15, ResolutionMinutes = 240, CreatedAtUtc = now, CreatedBy = "seed" },
                new SlaPolicy { Name = "High", Priority = TicketPriority.High, FirstResponseMinutes = 60, ResolutionMinutes = 480, CreatedAtUtc = now, CreatedBy = "seed" },
                new SlaPolicy { Name = "Normal", Priority = TicketPriority.Normal, FirstResponseMinutes = 240, ResolutionMinutes = 1440, CreatedAtUtc = now, CreatedBy = "seed" },
                new SlaPolicy { Name = "Low", Priority = TicketPriority.Low, FirstResponseMinutes = 480, ResolutionMinutes = 2880, CreatedAtUtc = now, CreatedBy = "seed" });
        }

        // Email templates
        if (!await _db.EmailTemplates.AnyAsync(ct))
        {
            _db.EmailTemplates.AddRange(
                new EmailTemplate
                {
                    Key = "Acknowledgement",
                    Name = "Automatic acknowledgement",
                    SubjectTemplate = "We have received your request",
                    BodyTemplate =
                        """
                        <p>Dear {{CustomerName}},</p>
                        <p>We have received your request.</p>
                        <p><b>Ticket:</b> {{TicketNumber}}<br><b>Subject:</b> {{Subject}}</p>
                        <p>Our support team will review your request.</p>
                        <p>If your issue is already solved you can <a href="{{ResolveLink}}">mark it as resolved</a>.</p>
                        """,
                    Enabled = true,
                    CreatedAtUtc = now,
                    CreatedBy = "seed",
                },
                new EmailTemplate
                {
                    Key = "ResolvedNotification",
                    Name = "Ticket resolved notification",
                    SubjectTemplate = "Your ticket has been resolved",
                    BodyTemplate =
                        """
                        <p>Dear {{CustomerName}},</p>
                        <p>Your ticket <b>{{TicketNumber}}</b> ({{Subject}}) has been marked as resolved by {{ConsultantName}}.</p>
                        <p>If the issue is not solved, simply reply to this email and the ticket will be reopened.</p>
                        """,
                    Enabled = true,
                    CreatedAtUtc = now,
                    CreatedBy = "seed",
                },
                new EmailTemplate
                {
                    Key = "ClosedNotification",
                    Name = "Ticket closed notification",
                    SubjectTemplate = "Your ticket has been closed",
                    BodyTemplate =
                        """
                        <p>Dear {{CustomerName}},</p>
                        <p>Your ticket <b>{{TicketNumber}}</b> ({{Subject}}) has been closed.</p>
                        """,
                    Enabled = false,
                    CreatedAtUtc = now,
                    CreatedBy = "seed",
                });
        }

        // System settings
        async Task EnsureSettingAsync(string key, string value, string description)
        {
            if (!await _db.SystemSettings.AnyAsync(s => s.Key == key, ct))
            {
                _db.SystemSettings.Add(new SystemSetting { Key = key, Value = value, Description = description, CreatedAtUtc = now, CreatedBy = "seed" });
            }
        }

        await EnsureSettingAsync(SystemSettingKeys.TicketPrefix, _ticketOptions.TicketPrefix, "Prefix used in ticket numbers.");
        await EnsureSettingAsync(SystemSettingKeys.AutoCloseResolvedAfterDays, _ticketOptions.AutoCloseResolvedAfterDays.ToString(), "Days after which resolved tickets close automatically (0 disables).");
        await EnsureSettingAsync(SystemSettingKeys.ReopenClosedTicketOnCustomerReply, _ticketOptions.ReopenClosedTicketOnCustomerReply.ToString(), "Reopen closed tickets when the customer replies; otherwise a follow-up ticket is created.");
        await EnsureSettingAsync(SystemSettingKeys.SendAutomaticAcknowledgement, _ticketOptions.SendAutomaticAcknowledgement.ToString(), "Send an automatic acknowledgement for new tickets.");
        await EnsureSettingAsync(SystemSettingKeys.PauseSlaWhenPendingCustomer, "True", "Pause the resolution SLA while waiting for the customer.");

        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedDevelopmentDataAsync(CancellationToken ct)
    {
        if (await _db.Users.AnyAsync(u => u.Email == "admin@supportdesk.local", ct))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var adminRole = await _db.Roles.FirstAsync(r => r.Name == Role.Admin, ct);
        var consultantRole = await _db.Roles.FirstAsync(r => r.Name == Role.Consultant, ct);
        var teams = await _db.SupportTeams.ToListAsync(ct);

        var admin = new User { Email = "admin@supportdesk.local", DisplayName = "Alice Admin", CreatedAtUtc = now, CreatedBy = "seed" };
        admin.Roles.Add(new UserRole { UserId = admin.Id, RoleId = adminRole.Id });
        admin.Roles.Add(new UserRole { UserId = admin.Id, RoleId = consultantRole.Id });
        _db.Users.Add(admin);

        var consultantNames = new (string Name, string Email, string Team)[]
        {
            ("Carlos FICO", "carlos@supportdesk.local", "SAP FICO"),
            ("Sara SD", "sara@supportdesk.local", "SAP SD"),
            ("Miguel MM", "miguel@supportdesk.local", "SAP MM"),
            ("Hana HCM", "hana@supportdesk.local", "SAP HCM"),
            ("Tariq Tech", "tariq@supportdesk.local", "SAP Technical"),
        };

        foreach (var (name, email, teamName) in consultantNames)
        {
            var user = new User { Email = email, DisplayName = name, CreatedAtUtc = now, CreatedBy = "seed" };
            user.Roles.Add(new UserRole { UserId = user.Id, RoleId = consultantRole.Id });
            _db.Users.Add(user);
            var team = teams.First(t => t.Name == teamName);
            _db.SupportTeamMembers.Add(new SupportTeamMember { SupportTeamId = team.Id, UserId = user.Id, AddedAtUtc = now, AddedBy = "seed" });
        }

        // Admin is also a FICO consultant (per business requirement).
        _db.SupportTeamMembers.Add(new SupportTeamMember
        {
            SupportTeamId = teams.First(t => t.Name == "SAP FICO").Id,
            UserId = admin.Id,
            AddedAtUtc = now,
            AddedBy = "seed",
        });

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Seeded development users and team memberships");
    }
}
