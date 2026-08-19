using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Common;
using SupportDesk.Application.Services;
using SupportDesk.Application.Tickets;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;
using SupportDesk.Infrastructure.Persistence;
using Xunit;

namespace SupportDesk.IntegrationTests;

[Collection("postgres")]
public class CoreInfrastructureTests : IAsyncLifetime
{
    private readonly PostgresFixture _fixture;
    private AppHost _host = null!;

    public CoreInfrastructureTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync() => _host = await AppHost.CreateAsync(_fixture);

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Migrations_produce_expected_schema_and_seed()
    {
        using var scope = _host.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

        Assert.Equal(5, await db.SupportTeams.CountAsync());
        Assert.True(await db.SupportTeams.AnyAsync(t => t.Name == "SAP FICO"));
        Assert.True(await db.Roles.AnyAsync(r => r.Name == Role.Admin));
        Assert.True(await db.RoutingRules.AnyAsync());
        Assert.True(await db.SlaPolicies.AnyAsync());
        Assert.True(await db.EmailTemplates.AnyAsync(t => t.Key == "Acknowledgement"));
        Assert.True(await db.BusinessCalendars.Include(c => c.Hours).AnyAsync(c => c.IsDefault && c.Hours.Count == 5));
        Assert.True(await db.EmailMailboxes.AnyAsync(m => m.Address == "support@company.com"));
    }

    [Fact]
    public async Task Ticket_numbers_are_unique_under_concurrency()
    {
        var numbers = new System.Collections.Concurrent.ConcurrentBag<string>();
        var tasks = Enumerable.Range(0, 20).Select(async _ =>
        {
            using var scope = _host.NewScope();
            var generator = scope.ServiceProvider.GetRequiredService<ITicketNumberGenerator>();
            numbers.Add(await generator.NextAsync(CancellationToken.None));
        });
        await Task.WhenAll(tasks);

        Assert.Equal(20, numbers.Distinct().Count());
        Assert.All(numbers, n => Assert.Matches(@"^SUP-\d{4}-\d{6}$", n));
    }

    [Fact]
    public async Task Optimistic_concurrency_rejects_stale_updates()
    {
        Guid ticketId;
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            var ticket = await tickets.CreateManualAsync(new CreateTicketRequest
            {
                Subject = "Concurrency test",
                RequesterEmail = "c@company.com",
            }, CancellationToken.None);
            ticketId = ticket.Id;
        }

        uint originalVersion;
        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            originalVersion = await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId).Select(t => t.RowVersion).FirstAsync();
        }

        // First writer wins.
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.ChangePriorityAsync(ticketId, TicketPriority.High, originalVersion, CancellationToken.None);
        }

        // Second writer with the stale version must get a conflict.
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
                tickets.ChangePriorityAsync(ticketId, TicketPriority.Low, originalVersion, CancellationToken.None));
        }
    }

    [Fact]
    public async Task Routing_rules_route_invoice_mail_to_fico()
    {
        using var scope = _host.NewScope();
        var classifier = scope.ServiceProvider.GetRequiredService<ITicketClassificationService>();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

        var result = await classifier.ClassifyAsync(new EmailClassificationInput(
            "someone@company.com", "support@company.com", "Cannot post invoice in SAP", "GL account blocked"), CancellationToken.None);

        var ficoId = await db.SupportTeams.Where(t => t.Name == "SAP FICO").Select(t => t.Id).FirstAsync();
        Assert.Equal(ficoId, result.TeamId);
        Assert.NotNull(result.MatchedRuleName);

        var unrouted = await classifier.ClassifyAsync(new EmailClassificationInput(
            "someone@company.com", "support@company.com", "hello there", "general question"), CancellationToken.None);
        Assert.Null(unrouted.TeamId);
    }

    [Fact]
    public async Task Sla_policy_is_applied_and_pending_customer_pauses_clock()
    {
        Guid ticketId;
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            var ticket = await tickets.CreateManualAsync(new CreateTicketRequest
            {
                Subject = "SLA test",
                RequesterEmail = "s@company.com",
                Priority = TicketPriority.Critical,
            }, CancellationToken.None);
            ticketId = ticket.Id;
        }

        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var sla = await db.TicketSlas.AsNoTracking().FirstAsync(s => s.TicketId == ticketId);
            Assert.NotNull(sla.FirstResponseDueAtUtc);
            Assert.NotNull(sla.ResolutionDueAtUtc);
            Assert.Null(sla.PausedAtUtc);
        }

        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.ChangeStatusAsync(ticketId, TicketStatus.Open, 0, null, CancellationToken.None);
            await tickets.ChangeStatusAsync(ticketId, TicketStatus.PendingCustomer, 0, null, CancellationToken.None);
        }

        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var sla = await db.TicketSlas.AsNoTracking().FirstAsync(s => s.TicketId == ticketId);
            Assert.NotNull(sla.PausedAtUtc);
        }

        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.ChangeStatusAsync(ticketId, TicketStatus.Open, 0, null, CancellationToken.None);
        }

        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var sla = await db.TicketSlas.AsNoTracking().FirstAsync(s => s.TicketId == ticketId);
            Assert.Null(sla.PausedAtUtc);
        }
    }

    [Fact]
    public async Task Team_authorization_hides_other_teams_tickets()
    {
        Guid ficoTeamId, sdTeamId, consultantId;
        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            ficoTeamId = await db.SupportTeams.Where(t => t.Name == "SAP FICO").Select(t => t.Id).FirstAsync();
            sdTeamId = await db.SupportTeams.Where(t => t.Name == "SAP SD").Select(t => t.Id).FirstAsync();
            consultantId = await db.Users.Where(u => u.Email == "carlos@supportdesk.local").Select(u => u.Id).FirstAsync();
        }

        // Create one ticket per team as admin.
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.CreateManualAsync(new CreateTicketRequest { Subject = "FICO ticket", RequesterEmail = "a@c.com", TeamId = ficoTeamId }, CancellationToken.None);
            await tickets.CreateManualAsync(new CreateTicketRequest { Subject = "SD ticket", RequesterEmail = "b@c.com", TeamId = sdTeamId }, CancellationToken.None);
        }

        // Act as Carlos (FICO consultant, not admin).
        _host.CurrentUser.IsAdmin = false;
        _host.CurrentUser.UserId = consultantId;
        try
        {
            using var scope = _host.NewScope();
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            var list = await tickets.ListAsync(new TicketListFilter(), CancellationToken.None);
            Assert.Contains(list.Items, t => t.Subject == "FICO ticket");
            Assert.DoesNotContain(list.Items, t => t.Subject == "SD ticket");

            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var sdTicketId = await db.Tickets.Where(t => t.Subject == "SD ticket").Select(t => t.Id).FirstAsync();
            await Assert.ThrowsAsync<ForbiddenException>(() => tickets.GetDetailAsync(sdTicketId, CancellationToken.None));
        }
        finally
        {
            _host.CurrentUser.IsAdmin = true;
            _host.CurrentUser.UserId = null;
        }
    }

    [Fact]
    public async Task Reports_run_and_export()
    {
        using var scope = _host.NewScope();
        var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
        await tickets.CreateManualAsync(new CreateTicketRequest { Subject = "Report ticket", RequesterEmail = "r@c.com" }, CancellationToken.None);

        var reports = scope.ServiceProvider.GetRequiredService<ReportService>();
        foreach (var (key, _) in ReportService.AvailableReports)
        {
            var report = await reports.RunAsync(key, new ReportFilter(null, null, null, null), CancellationToken.None);
            Assert.NotEmpty(report.Columns);
        }

        var backlog = await reports.RunAsync("backlog", new ReportFilter(null, null, null, null), CancellationToken.None);
        Assert.Contains(backlog.Rows, r => r.Contains("Report ticket"));

        var csv = ReportService.ToCsv(backlog);
        Assert.True(csv.Length > 0);

        var excel = scope.ServiceProvider.GetRequiredService<IExcelExporter>().Export(backlog);
        Assert.True(excel.Length > 500); // valid xlsx zip
    }

    [Fact]
    public async Task Attachments_round_trip_through_storage()
    {
        using var scope = _host.NewScope();
        var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
        var ticket = await tickets.CreateManualAsync(new CreateTicketRequest { Subject = "Attach", RequesterEmail = "a@c.com" }, CancellationToken.None);

        var content = System.Text.Encoding.UTF8.GetBytes("hello attachment");
        var message = await tickets.ReplyAsync(new ReplyRequest
        {
            TicketId = ticket.Id,
            HtmlBody = "<p>See attached.</p>",
            Attachments = [new UploadedFile("../evil/../notes.txt", "text/plain", content)],
        }, CancellationToken.None);

        var attachment = Assert.Single(message.Attachments);
        Assert.Equal("notes.txt", attachment.FileName);

        var (stream, fileName, contentType) = await tickets.DownloadAttachmentAsync(attachment.Id, CancellationToken.None);
        using var reader = new StreamReader(stream);
        Assert.Equal("hello attachment", await reader.ReadToEndAsync());
        Assert.Equal("text/plain", contentType);
    }

    [Fact]
    public async Task Blocked_attachment_extensions_are_rejected()
    {
        using var scope = _host.NewScope();
        var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
        var ticket = await tickets.CreateManualAsync(new CreateTicketRequest { Subject = "Evil", RequesterEmail = "e@c.com" }, CancellationToken.None);

        await Assert.ThrowsAsync<SupportDesk.Domain.Common.DomainException>(() => tickets.ReplyAsync(new ReplyRequest
        {
            TicketId = ticket.Id,
            HtmlBody = "<p>x</p>",
            Attachments = [new UploadedFile("virus.exe", "application/octet-stream", [1, 2, 3])],
        }, CancellationToken.None));
    }

    [Fact]
    public async Task Background_jobs_dedupe_and_survive()
    {
        using var scope = _host.NewScope();
        var jobs = scope.ServiceProvider.GetRequiredService<IBackgroundJobService>();
        await jobs.EnqueueAsync("test-job", new { A = 1 }, dedupKey: "dup-1");
        await jobs.EnqueueAsync("test-job", new { A = 2 }, dedupKey: "dup-1");

        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        Assert.Equal(1, await db.BackgroundJobs.CountAsync(j => j.DedupKey == "dup-1"));
    }

    [Fact]
    public async Task Closed_ticket_reply_creates_followup_when_reopen_disabled()
    {
        // Flip the setting to create follow-up tickets instead of reopening.
        using (var scope = _host.NewScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<SettingsService>();
            await settings.SetAsync(SystemSettingKeys.ReopenClosedTicketOnCustomerReply, "False");
        }

        Guid mailboxId;
        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            mailboxId = await db.EmailMailboxes.Select(m => m.Id).FirstAsync();
        }

        IngestionResult created;
        using (var scope = _host.NewScope())
        {
            var ingestion = scope.ServiceProvider.GetRequiredService<EmailIngestionService>();
            created = await ingestion.ProcessAsync(mailboxId, TestEmails.New(subject: "Follow-up case"), CancellationToken.None);
        }

        string? incomingMessageId;
        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            incomingMessageId = await db.TicketMessages
                .Where(m => m.TicketId == created.TicketId && m.Direction == MessageDirection.Incoming)
                .Select(m => m.InternetMessageId)
                .FirstAsync();

            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.ChangeStatusAsync(created.TicketId!.Value, TicketStatus.Open, 0, null, CancellationToken.None);
            await tickets.ChangeStatusAsync(created.TicketId.Value, TicketStatus.Resolved, 0, null, CancellationToken.None);
            await tickets.ChangeStatusAsync(created.TicketId.Value, TicketStatus.Closed, 0, null, CancellationToken.None);
        }

        IngestionResult followUp;
        using (var scope = _host.NewScope())
        {
            var ingestion = scope.ServiceProvider.GetRequiredService<EmailIngestionService>();
            followUp = await ingestion.ProcessAsync(mailboxId, TestEmails.New(
                subject: "RE: Follow-up case", inReplyTo: incomingMessageId), CancellationToken.None);
        }

        Assert.Equal(IngestionOutcome.CreatedTicket, followUp.Outcome);
        Assert.NotEqual(created.TicketId, followUp.TicketId);

        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var newTicket = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == followUp.TicketId);
            Assert.Equal(created.TicketId, newTicket.PreviousTicketId);
            var original = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == created.TicketId);
            Assert.Equal(TicketStatus.Closed, original.Status);
        }
    }

    [Fact]
    public async Task Automated_email_never_creates_ticket_but_is_logged()
    {
        Guid mailboxId;
        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            mailboxId = await db.EmailMailboxes.Select(m => m.Id).FirstAsync();
        }

        IngestionResult result;
        using (var scope = _host.NewScope())
        {
            var ingestion = scope.ServiceProvider.GetRequiredService<EmailIngestionService>();
            result = await ingestion.ProcessAsync(mailboxId, TestEmails.New(
                from: "mailer-daemon@server.com",
                subject: "Undeliverable: your message",
                headers: new Dictionary<string, string> { ["Auto-Submitted"] = "auto-replied" }), CancellationToken.None);
        }

        Assert.Equal(IngestionOutcome.IgnoredAutomated, result.Outcome);
        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            Assert.True(await db.EmailProcessingLogs.AnyAsync(l => l.Status == EmailProcessingStatus.IgnoredAutomated));
            Assert.False(await db.Tickets.AnyAsync(t => t.RequesterEmail == "mailer-daemon@server.com"));
        }
    }
}
