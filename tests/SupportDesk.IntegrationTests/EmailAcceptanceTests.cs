using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Services;
using SupportDesk.Application.Tickets;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;
using SupportDesk.Infrastructure.Persistence;
using Xunit;

namespace SupportDesk.IntegrationTests;

/// <summary>The ten mandated end-to-end email acceptance scenarios, running against a
/// real PostgreSQL database with the full application service stack.</summary>
[Collection("postgres")]
public class EmailAcceptanceTests : IAsyncLifetime
{
    private readonly PostgresFixture _fixture;
    private AppHost _host = null!;
    private Guid _mailboxId;

    public EmailAcceptanceTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_fixture);
        using var scope = _host.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        _mailboxId = await db.EmailMailboxes.Where(m => m.Address == "support@company.com").Select(m => m.Id).FirstAsync();
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private async Task<IngestionResult> IngestAsync(IncomingEmail email)
    {
        using var scope = _host.NewScope();
        var ingestion = scope.ServiceProvider.GetRequiredService<EmailIngestionService>();
        return await ingestion.ProcessAsync(_mailboxId, email, CancellationToken.None);
    }

    private async Task<Ticket> GetTicketAsync(Guid id)
    {
        using var scope = _host.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        return await db.Tickets.AsNoTracking()
            .Include(t => t.Messages).ThenInclude(m => m.Recipients)
            .Include(t => t.Participants)
            .FirstAsync(t => t.Id == id);
    }

    // Test 1: New external email creates a new ticket.
    [Fact]
    public async Task NewEmail_creates_new_ticket()
    {
        var result = await IngestAsync(TestEmails.New());

        Assert.Equal(IngestionOutcome.CreatedTicket, result.Outcome);
        var ticket = await GetTicketAsync(result.TicketId!.Value);
        Assert.Equal(TicketStatus.New, ticket.Status);
        Assert.Equal("john@company.com", ticket.RequesterEmail);
        Assert.StartsWith("SUP-", ticket.TicketNumber);
        Assert.Contains(ticket.Messages, m => m.Direction == MessageDirection.Incoming);
        // Automatic acknowledgement was sent.
        Assert.Contains(_host.EmailProvider.SentEmails, e => e.To.Any(t => t.Address == "john@company.com"));
    }

    // Test 2: Consultant reply produces a stored outgoing message.
    [Fact]
    public async Task Consultant_reply_stores_outgoing_message()
    {
        var created = await IngestAsync(TestEmails.New());
        using var scope = _host.NewScope();
        var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();

        var message = await tickets.ReplyAsync(new ReplyRequest
        {
            TicketId = created.TicketId!.Value,
            HtmlBody = "<p>We are looking into it.</p>",
        }, CancellationToken.None);

        Assert.Equal(MessageDirection.Outgoing, message.Direction);
        Assert.NotNull(message.InternetMessageId);
        var ticket = await GetTicketAsync(created.TicketId.Value);
        Assert.Contains(ticket.Messages, m => m.Direction == MessageDirection.Outgoing);
        Assert.NotNull(ticket.FirstResponseAtUtc);
        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.Contains(_host.EmailProvider.SentEmails, e => e.Subject.Contains(ticket.TicketNumber));
    }

    // Test 3: Customer reply lands on the SAME ticket; no duplicate ticket.
    [Fact]
    public async Task Customer_reply_stays_on_same_ticket()
    {
        var created = await IngestAsync(TestEmails.New(subject: "Printer on fire"));
        var ticket = await GetTicketAsync(created.TicketId!.Value);
        var incoming = ticket.Messages.First(m => m.Direction == MessageDirection.Incoming);

        var reply = await IngestAsync(TestEmails.New(
            subject: "RE: Printer on fire",
            inReplyTo: incoming.InternetMessageId,
            references: [incoming.InternetMessageId!]));

        Assert.Equal(IngestionOutcome.AppendedToTicket, reply.Outcome);
        Assert.Equal(created.TicketId, reply.TicketId);

        using var scope = _host.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        Assert.Equal(1, await db.Tickets.CountAsync(t => t.Subject == "Printer on fire"));
    }

    // Test 4: Reply All keeps the ticket and preserves CC.
    [Fact]
    public async Task ReplyAll_preserves_cc_on_same_ticket()
    {
        var created = await IngestAsync(TestEmails.New(subject: "VPN issue"));
        var ticket = await GetTicketAsync(created.TicketId!.Value);
        var incoming = ticket.Messages.First();

        var replyAll = await IngestAsync(TestEmails.New(
            subject: "RE: VPN issue",
            inReplyTo: incoming.InternetMessageId,
            cc: ["manager@company.com", "finance@company.com"]));

        Assert.Equal(IngestionOutcome.AppendedToTicket, replyAll.Outcome);
        Assert.Equal(created.TicketId, replyAll.TicketId);
        var updated = await GetTicketAsync(created.TicketId.Value);
        var replyMessage = updated.Messages.First(m => m.Id == replyAll.TicketMessageId);
        Assert.Contains(replyMessage.Recipients, r => r.Type == RecipientType.Cc && r.Email == "manager@company.com");
        Assert.Contains(updated.Participants, p => p.Email == "finance@company.com");
    }

    // Test 5: Consultant adds a new CC; it is stored and mailed.
    [Fact]
    public async Task Consultant_added_cc_is_stored()
    {
        var created = await IngestAsync(TestEmails.New());
        using var scope = _host.NewScope();
        var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();

        var message = await tickets.ReplyAsync(new ReplyRequest
        {
            TicketId = created.TicketId!.Value,
            HtmlBody = "<p>Adding your manager.</p>",
            Cc = ["boss@company.com"],
        }, CancellationToken.None);

        Assert.Contains(message.Recipients, r => r.Type == RecipientType.Cc && r.Email == "boss@company.com");
        Assert.Contains(_host.EmailProvider.SentEmails, e => e.Cc.Any(c => c.Address == "boss@company.com"));
        var ticket = await GetTicketAsync(created.TicketId.Value);
        Assert.Contains(ticket.Participants, p => p.Email == "boss@company.com");
    }

    // Test 6: Reply to a Resolved ticket reopens it (Resolved -> Open).
    [Fact]
    public async Task Reply_to_resolved_ticket_reopens_it()
    {
        var created = await IngestAsync(TestEmails.New(subject: "Payroll wrong"));
        var ticket = await GetTicketAsync(created.TicketId!.Value);
        var incoming = ticket.Messages.First();

        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.ChangeStatusAsync(created.TicketId.Value, TicketStatus.Open, 0, null, CancellationToken.None);
            await tickets.ChangeStatusAsync(created.TicketId.Value, TicketStatus.Resolved, 0, null, CancellationToken.None);
        }

        var reply = await IngestAsync(TestEmails.New(
            subject: "RE: Payroll wrong",
            inReplyTo: incoming.InternetMessageId));

        Assert.Equal(IngestionOutcome.AppendedToTicket, reply.Outcome);
        var reopened = await GetTicketAsync(created.TicketId.Value);
        Assert.Equal(TicketStatus.Open, reopened.Status);
        Assert.Equal(1, reopened.ReopenCount);
        Assert.Null(reopened.ResolvedAtUtc);
    }

    // Test 7: The same Graph message processed repeatedly yields exactly one TicketMessage.
    [Fact]
    public async Task Duplicate_graph_message_is_processed_once()
    {
        var email = TestEmails.New(subject: "Dup test");
        var first = await IngestAsync(email);
        var second = await IngestAsync(email);
        var third = await IngestAsync(email);

        Assert.Equal(IngestionOutcome.CreatedTicket, first.Outcome);
        Assert.Equal(IngestionOutcome.Duplicate, second.Outcome);
        Assert.Equal(IngestionOutcome.Duplicate, third.Outcome);
        Assert.Equal(first.TicketId, second.TicketId);

        using var scope = _host.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        Assert.Equal(1, await db.TicketMessages.CountAsync(m => m.GraphMessageId == email.ProviderMessageId));
    }

    // Test 8: Subject changed but References still match -> same ticket.
    [Fact]
    public async Task Changed_subject_with_matching_references_stays_on_ticket()
    {
        var created = await IngestAsync(TestEmails.New(subject: "Original subject"));
        var ticket = await GetTicketAsync(created.TicketId!.Value);
        var incoming = ticket.Messages.First();

        var reply = await IngestAsync(TestEmails.New(
            subject: "Totally different subject",
            references: ["<unrelated@company.com>", incoming.InternetMessageId!]));

        Assert.Equal(IngestionOutcome.AppendedToTicket, reply.Outcome);
        Assert.Equal(created.TicketId, reply.TicketId);
    }

    // Test 9: Resolved ticket past the inactivity threshold auto-closes.
    [Fact]
    public async Task Resolved_ticket_auto_closes_after_inactivity()
    {
        var created = await IngestAsync(TestEmails.New(subject: "Auto close me"));
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.ChangeStatusAsync(created.TicketId!.Value, TicketStatus.Open, 0, null, CancellationToken.None);
            await tickets.ChangeStatusAsync(created.TicketId.Value, TicketStatus.Resolved, 0, null, CancellationToken.None);
        }

        // Backdate resolution and last customer activity beyond the 5-day default.
        using (var scope = _host.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupportDeskDbContext>();
            await db.Tickets.Where(t => t.Id == created.TicketId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.ResolvedAtUtc, DateTimeOffset.UtcNow.AddDays(-10))
                    .SetProperty(t => t.LastCustomerActivityAtUtc, DateTimeOffset.UtcNow.AddDays(-10)));
        }

        using (var scope = _host.NewScope())
        {
            var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceService>();
            var closed = await maintenance.AutoCloseResolvedTicketsAsync(CancellationToken.None);
            Assert.True(closed >= 1);
        }

        var ticket = await GetTicketAsync(created.TicketId!.Value);
        Assert.Equal(TicketStatus.Closed, ticket.Status);
        Assert.NotNull(ticket.ClosedAtUtc);

        using var auditScope = _host.NewScope();
        var auditDb = auditScope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        Assert.True(await auditDb.AuditLogs.AnyAsync(a => a.Action == AuditActions.TicketAutoClosed && a.EntityId == ticket.Id.ToString()));
    }

    // Test 10: The secure link resolves the ticket — never closes it — and is single-use.
    [Fact]
    public async Task Secure_resolve_link_resolves_but_never_closes()
    {
        var created = await IngestAsync(TestEmails.New(subject: "Customer resolves"));
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            await tickets.ChangeStatusAsync(created.TicketId!.Value, TicketStatus.Open, 0, null, CancellationToken.None);
        }

        string token;
        using (var scope = _host.NewScope())
        {
            var tokens = scope.ServiceProvider.GetRequiredService<SecureTokenService>();
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            token = tokens.CreateToken(created.TicketId!.Value, SecureActionType.ResolveTicket);
            await db.SaveChangesAsync();
        }

        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            Assert.True(await tickets.ResolveViaTokenAsync(token, CancellationToken.None));
        }

        var ticket = await GetTicketAsync(created.TicketId!.Value);
        Assert.Equal(TicketStatus.Resolved, ticket.Status);
        Assert.NotEqual(TicketStatus.Closed, ticket.Status);
        Assert.Null(ticket.ClosedAtUtc);

        // Single use: a second consumption fails.
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            Assert.False(await tickets.ResolveViaTokenAsync(token, CancellationToken.None));
        }

        // Tampered token fails.
        using (var scope = _host.NewScope())
        {
            var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
            Assert.False(await tickets.ResolveViaTokenAsync(token[..^2] + "xx", CancellationToken.None));
        }
    }
}
