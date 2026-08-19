using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Common;
using SupportDesk.Application.Options;
using SupportDesk.Application.Tickets;
using SupportDesk.Domain;
using SupportDesk.Domain.Common;
using SupportDesk.Domain.Entities;
using SupportDesk.Domain.Services;

namespace SupportDesk.Application.Services;

public class TicketService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IEmailProvider _emailProvider;
    private readonly IFileStorage _fileStorage;
    private readonly IHtmlSanitizerService _sanitizer;
    private readonly ITicketNumberGenerator _ticketNumbers;
    private readonly TicketAuthorizationService _authorization;
    private readonly SlaService _sla;
    private readonly AuditService _audit;
    private readonly SettingsService _settings;
    private readonly SecureTokenService _tokens;
    private readonly SecurityOptions _security;
    private readonly ILogger<TicketService> _logger;

    public TicketService(
        IApplicationDbContext db,
        IClock clock,
        ICurrentUser currentUser,
        IEmailProvider emailProvider,
        IFileStorage fileStorage,
        IHtmlSanitizerService sanitizer,
        ITicketNumberGenerator ticketNumbers,
        TicketAuthorizationService authorization,
        SlaService sla,
        AuditService audit,
        SettingsService settings,
        SecureTokenService tokens,
        IOptions<SecurityOptions> security,
        ILogger<TicketService> logger)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _emailProvider = emailProvider;
        _fileStorage = fileStorage;
        _sanitizer = sanitizer;
        _ticketNumbers = ticketNumbers;
        _authorization = authorization;
        _sla = sla;
        _audit = audit;
        _settings = settings;
        _tokens = tokens;
        _security = security.Value;
        _logger = logger;
    }

    // ---------- Queries ----------

    public async Task<PagedResult<TicketListItemDto>> ListAsync(TicketListFilter filter, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(filter.Page, filter.PageSize);
        var now = _clock.UtcNow;

        var query = _db.Tickets.AsNoTracking().AsQueryable();
        query = await _authorization.ApplyVisibilityAsync(query, ct);

        query = filter.View switch
        {
            TicketView.MyTickets => query.Where(t => t.AssignedToUserId == _currentUser.UserId),
            TicketView.MyTeamTickets => query, // visibility filter already restricts to accessible teams
            TicketView.Unassigned => query.Where(t => t.AssignedToUserId == null && t.Status != TicketStatus.Closed),
            TicketView.New => query.Where(t => t.Status == TicketStatus.New),
            TicketView.Open => query.Where(t => t.Status == TicketStatus.Open),
            TicketView.PendingCustomer => query.Where(t => t.Status == TicketStatus.PendingCustomer),
            TicketView.PendingInternal => query.Where(t => t.Status == TicketStatus.PendingInternal),
            TicketView.Resolved => query.Where(t => t.Status == TicketStatus.Resolved),
            TicketView.Closed => query.Where(t => t.Status == TicketStatus.Closed),
            TicketView.SlaBreached => query.Where(t =>
                t.Status != TicketStatus.Closed && t.Sla != null &&
                (t.Sla.FirstResponseBreached || t.Sla.ResolutionBreached)),
            TicketView.SlaAtRisk => query.Where(t =>
                t.Status != TicketStatus.Closed && t.Sla != null &&
                !t.Sla.FirstResponseBreached && !t.Sla.ResolutionBreached &&
                ((t.Sla.FirstResponseAtUtc == null && t.Sla.FirstResponseDueAtUtc != null && t.Sla.FirstResponseDueAtUtc < now.AddHours(4)) ||
                 (t.Sla.ResolvedAtUtc == null && t.Sla.ResolutionDueAtUtc != null && t.Sla.ResolutionDueAtUtc < now.AddHours(4)))),
            _ => query,
        };

        if (filter.TeamId is not null)
        {
            query = query.Where(t => t.SupportTeamId == filter.TeamId);
        }

        if (filter.AssignedToUserId is not null)
        {
            query = query.Where(t => t.AssignedToUserId == filter.AssignedToUserId);
        }

        if (filter.Status is not null)
        {
            query = query.Where(t => t.Status == filter.Status);
        }

        if (filter.Priority is not null)
        {
            query = query.Where(t => t.Priority == filter.Priority);
        }

        if (filter.CreatedFromUtc is not null)
        {
            query = query.Where(t => t.CreatedAtUtc >= filter.CreatedFromUtc);
        }

        if (filter.CreatedToUtc is not null)
        {
            query = query.Where(t => t.CreatedAtUtc <= filter.CreatedToUtc);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // Provider-neutral case-insensitive search (translates to LOWER(...) LIKE).
            var term = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(t =>
                t.TicketNumber.ToLower().Contains(term) ||
                t.Subject.ToLower().Contains(term) ||
                t.RequesterEmail.ToLower().Contains(term) ||
                (t.RequesterName != null && t.RequesterName.ToLower().Contains(term)) ||
                t.Messages.Any(m => m.PlainTextBody != null && m.PlainTextBody.ToLower().Contains(term)));
        }

        query = (filter.SortBy, filter.SortDescending) switch
        {
            ("Created", false) => query.OrderBy(t => t.CreatedAtUtc),
            ("Created", true) => query.OrderByDescending(t => t.CreatedAtUtc),
            ("Priority", false) => query.OrderBy(t => t.Priority).ThenByDescending(t => t.LastActivityAtUtc),
            ("Priority", true) => query.OrderByDescending(t => t.Priority).ThenByDescending(t => t.LastActivityAtUtc),
            ("Status", false) => query.OrderBy(t => t.Status).ThenByDescending(t => t.LastActivityAtUtc),
            ("Status", true) => query.OrderByDescending(t => t.Status).ThenByDescending(t => t.LastActivityAtUtc),
            ("TicketNumber", false) => query.OrderBy(t => t.TicketNumber),
            ("TicketNumber", true) => query.OrderByDescending(t => t.TicketNumber),
            (_, false) => query.OrderBy(t => t.LastActivityAtUtc),
            _ => query.OrderByDescending(t => t.LastActivityAtUtc),
        };

        var total = await query.CountAsync(ct);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TicketListItemDto(
                t.Id,
                t.TicketNumber,
                t.Subject,
                t.Status,
                t.Priority,
                t.RequesterEmail,
                t.RequesterName,
                t.SupportTeam != null ? t.SupportTeam.Name : null,
                t.AssignedToUser != null ? t.AssignedToUser.DisplayName : null,
                t.CreatedAtUtc,
                t.LastActivityAtUtc,
                t.Sla != null ? t.Sla.FirstResponseDueAtUtc : null,
                t.Sla != null ? t.Sla.ResolutionDueAtUtc : null,
                t.Sla != null && (t.Sla.FirstResponseBreached || t.Sla.ResolutionBreached)))
            .ToListAsync(ct);

        return new PagedResult<TicketListItemDto>(items, total, page, pageSize);
    }

    public async Task<TicketDetailDto> GetDetailAsync(Guid ticketId, CancellationToken ct)
    {
        var ticket = await _db.Tickets.AsNoTracking()
            .Include(t => t.SupportTeam)
            .Include(t => t.AssignedToUser)
            .Include(t => t.Sla)
            .Include(t => t.Participants)
            .Include(t => t.Tags).ThenInclude(tt => tt.Tag)
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct)
            ?? throw new NotFoundException($"Ticket {ticketId} not found.");

        await _authorization.EnsureCanAccessTicketAsync(ticket, ct);

        var messages = await _db.TicketMessages.AsNoTracking()
            .Include(m => m.Recipients)
            .Include(m => m.Attachments.Where(a => !a.IsDeleted))
            .Include(m => m.SentByConsultant)
            .Where(m => m.TicketId == ticketId)
            .OrderBy(m => m.CreatedAtUtc)
            .ToListAsync(ct);

        var statusHistory = await _db.TicketStatusHistory.AsNoTracking()
            .Where(h => h.TicketId == ticketId).ToListAsync(ct);
        var assignmentHistory = await _db.TicketAssignmentHistory.AsNoTracking()
            .Where(h => h.TicketId == ticketId).ToListAsync(ct);
        var priorityHistory = await _db.TicketPriorityHistory.AsNoTracking()
            .Where(h => h.TicketId == ticketId).ToListAsync(ct);

        var userNames = await _db.Users.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var teamNames = await _db.SupportTeams.AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        var timeline = new List<TimelineEntryDto>();
        foreach (var m in messages)
        {
            var kind = m.Direction switch
            {
                MessageDirection.Incoming => TimelineEventKind.IncomingEmail,
                MessageDirection.Outgoing => TimelineEventKind.OutgoingEmail,
                _ => TimelineEventKind.InternalNote,
            };
            timeline.Add(new TimelineEntryDto(
                kind,
                m.CreatedAtUtc,
                m.SentByConsultant?.DisplayName ?? m.FromName ?? m.FromEmail,
                kind switch
                {
                    TimelineEventKind.IncomingEmail => $"Email from {m.FromName ?? m.FromEmail}",
                    TimelineEventKind.OutgoingEmail => $"Reply sent by {m.SentByConsultant?.DisplayName ?? "system"}",
                    _ => $"Internal note by {m.SentByConsultant?.DisplayName ?? m.FromName ?? "unknown"}",
                },
                ToMessageDto(m)));
        }

        timeline.AddRange(statusHistory.Select(h => new TimelineEntryDto(
            TimelineEventKind.StatusChange, h.ChangedAtUtc, h.ChangedBy,
            $"Status: {h.FromStatus.ToDisplayName()} → {h.ToStatus.ToDisplayName()}" + (h.Reason is null ? string.Empty : $" ({h.Reason})"), null)));
        timeline.AddRange(assignmentHistory.Select(h => new TimelineEntryDto(
            TimelineEventKind.AssignmentChange, h.ChangedAtUtc, h.ChangedBy,
            AssignmentSummary(h, userNames, teamNames), null)));
        timeline.AddRange(priorityHistory.Select(h => new TimelineEntryDto(
            TimelineEventKind.PriorityChange, h.ChangedAtUtc, h.ChangedBy,
            $"Priority: {h.FromPriority.ToDisplayName()} → {h.ToPriority.ToDisplayName()}", null)));

        return new TicketDetailDto(
            ticket.Id,
            ticket.TicketNumber,
            ticket.Subject,
            ticket.Status,
            ticket.Priority,
            ticket.RequesterEmail,
            ticket.RequesterName,
            ticket.SupportTeamId,
            ticket.SupportTeam?.Name,
            ticket.AssignedToUserId,
            ticket.AssignedToUser?.DisplayName,
            ticket.CreatedAtUtc,
            ticket.LastActivityAtUtc,
            ticket.FirstResponseAtUtc,
            ticket.ResolvedAtUtc,
            ticket.ClosedAtUtc,
            ticket.Sla?.FirstResponseDueAtUtc,
            ticket.Sla?.ResolutionDueAtUtc,
            ticket.Sla?.FirstResponseBreached ?? false,
            ticket.Sla?.ResolutionBreached ?? false,
            ticket.Sla?.PausedAtUtc is not null,
            ticket.ReopenCount,
            ticket.RowVersion,
            ticket.Participants.Select(p => new ParticipantDto(p.Email, p.Name, p.Role)).ToList(),
            ticket.Tags.Where(t => t.Tag != null).Select(t => t.Tag!.Name).ToList(),
            timeline.OrderBy(e => e.TimestampUtc).ToList());
    }

    private static string AssignmentSummary(
        TicketAssignmentHistory h,
        IReadOnlyDictionary<Guid, string> users,
        IReadOnlyDictionary<Guid, string> teams)
    {
        string Name(Guid? id, IReadOnlyDictionary<Guid, string> map, string none)
            => id is null ? none : map.GetValueOrDefault(id.Value, "unknown");

        if (h.FromTeamId != h.ToTeamId)
        {
            return $"Team: {Name(h.FromTeamId, teams, "none")} → {Name(h.ToTeamId, teams, "none")}";
        }

        return $"Assignee: {Name(h.FromUserId, users, "unassigned")} → {Name(h.ToUserId, users, "unassigned")}";
    }

    private static TicketMessageDto ToMessageDto(TicketMessage m) => new(
        m.Id,
        m.Direction,
        m.FromEmail,
        m.FromName,
        m.Subject,
        m.SanitizedHtmlBody,
        m.PlainTextBody,
        m.CreatedAtUtc,
        m.SentAtUtc,
        m.ReceivedAtUtc,
        m.SentByConsultant?.DisplayName,
        m.Recipients.Select(r => new RecipientDto(r.Type, r.Email, r.Name)).ToList(),
        m.Attachments.Where(a => !a.IsDeleted).Select(a => new AttachmentDto(a.Id, a.FileName, a.ContentType, a.SizeBytes)).ToList());

    // ---------- Commands ----------

    public async Task<Ticket> CreateManualAsync(CreateTicketRequest request, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var ticket = new Ticket
        {
            TicketNumber = await _ticketNumbers.NextAsync(ct),
            Subject = request.Subject.Trim(),
            RequesterEmail = request.RequesterEmail.Trim().ToLowerInvariant(),
            RequesterName = request.RequesterName?.Trim(),
            SupportTeamId = request.TeamId,
            Priority = request.Priority,
            Status = TicketStatus.New,
            CreatedAtUtc = now,
            CreatedBy = _currentUser.AuditName,
            LastActivityAtUtc = now,
            LastCustomerActivityAtUtc = now,
        };
        ticket.Participants.Add(new TicketParticipant
        {
            TicketId = ticket.Id,
            Email = ticket.RequesterEmail,
            Name = ticket.RequesterName,
            Role = ParticipantRole.Requester,
            AddedAtUtc = now,
        });

        if (!string.IsNullOrWhiteSpace(request.Body))
        {
            ticket.Messages.Add(new TicketMessage
            {
                TicketId = ticket.Id,
                Direction = MessageDirection.InternalNote,
                FromEmail = _currentUser.Email ?? "system",
                FromName = _currentUser.DisplayName,
                PlainTextBody = request.Body,
                SanitizedHtmlBody = _sanitizer.Sanitize(request.Body.Replace("\n", "<br>")),
                SentByConsultantId = _currentUser.UserId,
                CreatedAtUtc = now,
                CreatedBy = _currentUser.AuditName,
            });
        }

        _db.Tickets.Add(ticket);
        await _sla.ApplySlaAsync(ticket, ct);
        _audit.Log(AuditActions.TicketCreated, nameof(Ticket), ticket.Id.ToString(), newValue: ticket.TicketNumber);
        await _db.SaveChangesAsync(ct);
        return ticket;
    }

    public async Task ChangeStatusAsync(Guid ticketId, TicketStatus newStatus, uint expectedRowVersion, string? reason, CancellationToken ct)
    {
        var ticket = await LoadForUpdateAsync(ticketId, expectedRowVersion == 0 ? null : expectedRowVersion, ct);
        await TransitionAsync(ticket, newStatus, reason, ct);
        await SaveWithConcurrencyAsync(ct);
    }

    /// <summary>Performs a status transition on an already-tracked ticket. Caller owns SaveChanges.</summary>
    public async Task TransitionAsync(Ticket ticket, TicketStatus newStatus, string? reason, CancellationToken ct)
    {
        var allowReopenClosed = await _settings.GetReopenClosedOnReplyAsync(ct) || _currentUser.IsAdmin || _currentUser.UserId is not null;
        // Internal users may always reopen closed tickets; the configuration switch governs customer replies.
        TicketStateMachine.EnsureTransition(ticket.Status, newStatus, allowReopenClosed);
        var from = ticket.Status;
        var now = _clock.UtcNow;

        ticket.Status = newStatus;
        ticket.LastActivityAtUtc = now;
        ticket.ModifiedAtUtc = now;
        ticket.ModifiedBy = _currentUser.AuditName;

        switch (newStatus)
        {
            case TicketStatus.Resolved:
                ticket.ResolvedAtUtc = now;
                break;
            case TicketStatus.Closed:
                ticket.ClosedAtUtc = now;
                break;
            case TicketStatus.Open when from is TicketStatus.Resolved or TicketStatus.Closed:
                ticket.ResolvedAtUtc = null;
                ticket.ClosedAtUtc = null;
                ticket.ReopenCount++;
                _audit.Log(AuditActions.TicketReopened, nameof(Ticket), ticket.Id.ToString(), oldValue: from.ToDisplayName());
                break;
        }

        // Explicit DbSet.Add: children attached to an already-tracked parent would
        // otherwise be classified Modified (their GUID keys are client-generated).
        _db.TicketStatusHistory.Add(new TicketStatusHistory
        {
            TicketId = ticket.Id,
            FromStatus = from,
            ToStatus = newStatus,
            ChangedAtUtc = now,
            ChangedBy = _currentUser.AuditName,
            Reason = reason,
        });

        if (ticket.Sla is null)
        {
            ticket.Sla = await _db.TicketSlas.FirstOrDefaultAsync(s => s.TicketId == ticket.Id, ct);
        }

        await _sla.HandleStatusChangeAsync(ticket, from, newStatus, ct);
        _audit.Log(AuditActions.TicketStatusChanged, nameof(Ticket), ticket.Id.ToString(), from.ToDisplayName(), newStatus.ToDisplayName());
    }

    public async Task AssignAsync(Guid ticketId, Guid? userId, Guid? teamId, uint expectedRowVersion, CancellationToken ct)
    {
        var ticket = await LoadForUpdateAsync(ticketId, expectedRowVersion == 0 ? null : expectedRowVersion, ct);
        var now = _clock.UtcNow;

        if (userId is not null)
        {
            var isMember = teamId is null && ticket.SupportTeamId is null
                || await _db.SupportTeamMembers.AsNoTracking()
                    .AnyAsync(m => m.UserId == userId && m.SupportTeamId == (teamId ?? ticket.SupportTeamId), ct);
            if (!isMember && !_currentUser.IsAdmin)
            {
                throw new DomainException("The selected consultant is not a member of the ticket's team.");
            }
        }

        var history = new TicketAssignmentHistory
        {
            TicketId = ticket.Id,
            FromUserId = ticket.AssignedToUserId,
            ToUserId = userId,
            FromTeamId = ticket.SupportTeamId,
            ToTeamId = teamId ?? ticket.SupportTeamId,
            ChangedAtUtc = now,
            ChangedBy = _currentUser.AuditName,
        };

        var teamChanged = teamId is not null && teamId != ticket.SupportTeamId;
        ticket.AssignedToUserId = userId;
        if (teamId is not null)
        {
            ticket.SupportTeamId = teamId;
        }

        ticket.LastActivityAtUtc = now;
        ticket.ModifiedAtUtc = now;
        ticket.ModifiedBy = _currentUser.AuditName;
        _db.TicketAssignmentHistory.Add(history);

        if (ticket.Status == TicketStatus.New && userId is not null)
        {
            await TransitionAsync(ticket, TicketStatus.Open, "Assigned", ct);
        }

        if (teamChanged)
        {
            ticket.Sla ??= await _db.TicketSlas.FirstOrDefaultAsync(s => s.TicketId == ticket.Id, ct);
            await _sla.ApplySlaAsync(ticket, ct);
        }

        _audit.Log(AuditActions.TicketAssigned, nameof(Ticket), ticket.Id.ToString(),
            history.FromUserId?.ToString(), history.ToUserId?.ToString());
        await SaveWithConcurrencyAsync(ct);
    }

    public async Task ChangePriorityAsync(Guid ticketId, TicketPriority priority, uint expectedRowVersion, CancellationToken ct)
    {
        var ticket = await LoadForUpdateAsync(ticketId, expectedRowVersion == 0 ? null : expectedRowVersion, ct);
        if (ticket.Priority == priority)
        {
            return;
        }

        var now = _clock.UtcNow;
        var from = ticket.Priority;
        ticket.Priority = priority;
        ticket.LastActivityAtUtc = now;
        ticket.ModifiedAtUtc = now;
        ticket.ModifiedBy = _currentUser.AuditName;
        _db.TicketPriorityHistory.Add(new TicketPriorityHistory
        {
            TicketId = ticket.Id,
            FromPriority = from,
            ToPriority = priority,
            ChangedAtUtc = now,
            ChangedBy = _currentUser.AuditName,
        });

        ticket.Sla ??= await _db.TicketSlas.FirstOrDefaultAsync(s => s.TicketId == ticket.Id, ct);
        await _sla.ApplySlaAsync(ticket, ct);
        _audit.Log(AuditActions.TicketPriorityChanged, nameof(Ticket), ticket.Id.ToString(), from.ToDisplayName(), priority.ToDisplayName());
        await SaveWithConcurrencyAsync(ct);
    }

    public async Task<TicketMessage> AddInternalNoteAsync(InternalNoteRequest request, CancellationToken ct)
    {
        var ticket = await LoadForUpdateAsync(request.TicketId, expectedRowVersion: null, ct);
        var now = _clock.UtcNow;

        var note = new TicketMessage
        {
            TicketId = ticket.Id,
            Direction = MessageDirection.InternalNote,
            FromEmail = _currentUser.Email ?? "system",
            FromName = _currentUser.DisplayName,
            SanitizedHtmlBody = _sanitizer.Sanitize(request.HtmlBody),
            HtmlBody = request.HtmlBody,
            PlainTextBody = HtmlToText(request.HtmlBody),
            SentByConsultantId = _currentUser.UserId,
            CreatedAtUtc = now,
            CreatedBy = _currentUser.AuditName,
        };

        foreach (var file in request.Attachments)
        {
            note.Attachments.Add(await SaveAttachmentAsync(ticket, note, file, ct));
        }

        _db.TicketMessages.Add(note);
        ticket.LastActivityAtUtc = now;
        _audit.Log(AuditActions.InternalNote, nameof(Ticket), ticket.Id.ToString());
        await _db.SaveChangesAsync(ct);
        return note;
    }

    public async Task<TicketMessage> ReplyAsync(ReplyRequest request, CancellationToken ct)
    {
        var ticket = await LoadForUpdateAsync(request.TicketId, request.ExpectedRowVersion == 0 ? null : request.ExpectedRowVersion, ct);
        var now = _clock.UtcNow;

        var mailbox = await ResolveMailboxAsync(ticket, ct);
        var to = request.To.Count > 0
            ? request.To
            : [ticket.RequesterEmail];

        var subject = request.SubjectOverride is { Length: > 0 }
            ? request.SubjectOverride
            : BuildReplySubject(ticket);

        // Reply to the most recent incoming email so providers preserve threading headers.
        var lastIncoming = await _db.TicketMessages.AsNoTracking()
            .Where(m => m.TicketId == ticket.Id && m.Direction == MessageDirection.Incoming && m.GraphMessageId != null)
            .OrderByDescending(m => m.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        var sanitizedBody = _sanitizer.Sanitize(request.HtmlBody);
        var resolveToken = _tokens.CreateToken(ticket.Id, SecureActionType.ResolveTicket);
        var resolveLink = $"{_security.PublicBaseUrl.TrimEnd('/')}/tickets/resolve?token={Uri.EscapeDataString(resolveToken)}";
        var outgoingHtml = sanitizedBody +
            $"""
             <hr style="margin-top:24px;border:none;border-top:1px solid #ddd">
             <p style="font-size:12px;color:#666">Ticket {ticket.TicketNumber} &middot;
             If your issue is solved you can <a href="{resolveLink}">mark this ticket as resolved</a>.</p>
             """;

        var attachments = new List<OutgoingAttachment>();
        foreach (var file in request.Attachments)
        {
            ValidateAttachment(file);
            attachments.Add(new OutgoingAttachment(SafeFileName(file.FileName), file.ContentType, file.Content));
        }

        var sendRequest = new OutgoingEmailRequest
        {
            MailboxAddress = mailbox,
            To = to.Select(a => new EmailAddress(a)).ToList(),
            Cc = request.Cc.Select(a => new EmailAddress(a)).ToList(),
            Subject = subject,
            HtmlBody = outgoingHtml,
            Attachments = attachments,
            ReplyToProviderMessageId = lastIncoming?.GraphMessageId,
            ReplyToInternetMessageId = lastIncoming?.InternetMessageId,
        };

        var result = await _emailProvider.SendEmailAsync(sendRequest, ct);

        var message = new TicketMessage
        {
            TicketId = ticket.Id,
            Direction = MessageDirection.Outgoing,
            FromEmail = mailbox,
            FromName = null,
            Subject = subject,
            HtmlBody = outgoingHtml,
            SanitizedHtmlBody = _sanitizer.Sanitize(outgoingHtml),
            PlainTextBody = HtmlToText(sanitizedBody),
            InternetMessageId = result.InternetMessageId,
            GraphMessageId = result.ProviderMessageId,
            GraphConversationId = result.ConversationId,
            MailboxId = ticket.MailboxId,
            SentAtUtc = result.SentAtUtc,
            SentByConsultantId = _currentUser.UserId,
            CreatedAtUtc = now,
            CreatedBy = _currentUser.AuditName,
        };

        foreach (var addr in to)
        {
            message.Recipients.Add(new TicketMessageRecipient { TicketMessageId = message.Id, Type = RecipientType.To, Email = addr.ToLowerInvariant() });
        }

        foreach (var addr in request.Cc)
        {
            message.Recipients.Add(new TicketMessageRecipient { TicketMessageId = message.Id, Type = RecipientType.Cc, Email = addr.ToLowerInvariant() });
            await AddParticipantIfMissingAsync(ticket, addr, null, ParticipantRole.Cc, ct);
        }

        foreach (var file in request.Attachments)
        {
            message.Attachments.Add(await SaveAttachmentAsync(ticket, message, file, ct));
        }

        _db.TicketMessages.Add(message);
        ticket.LastActivityAtUtc = now;
        _sla.RecordFirstResponse(ticket);

        if (ticket.Status == TicketStatus.New)
        {
            await TransitionAsync(ticket, TicketStatus.Open, "First reply", ct);
        }

        if (request.NewStatus is { } target && target != ticket.Status)
        {
            await TransitionAsync(ticket, target, "Set while replying", ct);
        }

        var mailboxEntity = await _db.EmailMailboxes.FirstOrDefaultAsync(m => m.Address == mailbox, ct);
        if (mailboxEntity is not null)
        {
            mailboxEntity.LastOutgoingEmailAtUtc = now;
        }

        _audit.Log(AuditActions.OutgoingEmail, nameof(Ticket), ticket.Id.ToString(), newValue: string.Join(";", to));
        await SaveWithConcurrencyAsync(ct);
        return message;
    }

    /// <summary>Customer-facing resolve action via secure email link. Never closes.</summary>
    public async Task<bool> ResolveViaTokenAsync(string token, CancellationToken ct)
    {
        var ticketId = await _tokens.ConsumeAsync(token, SecureActionType.ResolveTicket, ct);
        if (ticketId is null)
        {
            return false;
        }

        var ticket = await _db.Tickets.Include(t => t.Sla).Include(t => t.StatusHistory)
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct);
        if (ticket is null)
        {
            return false;
        }

        if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed)
        {
            await _db.SaveChangesAsync(ct); // persist token consumption
            return true;
        }

        if (ticket.Status == TicketStatus.New)
        {
            await TransitionAsync(ticket, TicketStatus.Open, "Customer resolve link", ct);
        }

        await TransitionAsync(ticket, TicketStatus.Resolved, "Resolved by customer via secure link", ct);
        _audit.Log(AuditActions.TicketResolvedByCustomer, nameof(Ticket), ticket.Id.ToString());
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ---------- Attachments ----------

    public void ValidateAttachment(UploadedFile file)
    {
        var maxBytes = (long)_security.MaxAttachmentSizeMb * 1024 * 1024;
        if (file.Content.LongLength > maxBytes)
        {
            throw new DomainException($"Attachment '{file.FileName}' exceeds the maximum size of {_security.MaxAttachmentSizeMb} MB.");
        }

        if (file.Content.Length == 0)
        {
            throw new DomainException($"Attachment '{file.FileName}' is empty.");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (_security.BlockedAttachmentExtensions.Contains(extension))
        {
            throw new DomainException($"Attachments of type '{extension}' are not allowed.");
        }

        if (string.IsNullOrWhiteSpace(file.ContentType) || file.ContentType.Contains('/') == false)
        {
            throw new DomainException("Attachment content type is invalid.");
        }
    }

    // Explicit set (not Path.GetInvalidFileNameChars) so behavior is identical on Linux and Windows.
    private static readonly char[] UnsafeFileNameChars =
        ['<', '>', ':', '"', '/', '\\', '|', '?', '*', '\0', '\n', '\r', '\t'];

    public static string SafeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        foreach (var c in UnsafeFileNameChars)
        {
            name = name.Replace(c, '_');
        }

        name = name.Trim().TrimStart('.');
        if (name.Length == 0)
        {
            name = "attachment";
        }

        return name.Length > 150 ? name[^150..] : name;
    }

    private async Task<TicketAttachment> SaveAttachmentAsync(Ticket ticket, TicketMessage message, UploadedFile file, CancellationToken ct)
    {
        ValidateAttachment(file);
        var safeName = SafeFileName(file.FileName);
        var key = $"tickets/{ticket.Id:N}/{Guid.NewGuid():N}/{safeName}";
        using var stream = new MemoryStream(file.Content);
        await _fileStorage.SaveAsync(key, stream, file.ContentType, ct);
        return new TicketAttachment
        {
            TicketId = ticket.Id,
            TicketMessageId = message.Id,
            FileName = safeName,
            ContentType = file.ContentType,
            SizeBytes = file.Content.LongLength,
            StorageKey = key,
            CreatedAtUtc = _clock.UtcNow,
            CreatedBy = _currentUser.AuditName,
        };
    }

    public async Task<(Stream Content, string FileName, string ContentType)> DownloadAttachmentAsync(Guid attachmentId, CancellationToken ct)
    {
        var attachment = await _db.TicketAttachments.AsNoTracking()
            .Include(a => a.Ticket)
            .FirstOrDefaultAsync(a => a.Id == attachmentId && !a.IsDeleted, ct)
            ?? throw new NotFoundException("Attachment not found.");

        await _authorization.EnsureCanAccessTicketAsync(attachment.Ticket!, ct);
        var stream = await _fileStorage.OpenReadAsync(attachment.StorageKey, ct);
        return (stream, attachment.FileName, attachment.ContentType);
    }

    // ---------- Helpers ----------

    public static string BuildReplySubject(Ticket ticket)
    {
        var baseSubject = ticket.Subject;
        var marker = $"[{ticket.TicketNumber}]";
        var prefix = baseSubject.StartsWith("RE:", StringComparison.OrdinalIgnoreCase) ? string.Empty : "RE: ";
        return baseSubject.Contains(marker, StringComparison.OrdinalIgnoreCase)
            ? $"{prefix}{baseSubject}"
            : $"{prefix}{baseSubject} {marker}";
    }

    internal async Task AddParticipantIfMissingAsync(Ticket ticket, string email, string? name, ParticipantRole role, CancellationToken ct)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var exists = ticket.Participants.Any(p => p.Email == normalized)
            || await _db.TicketParticipants.AsNoTracking().AnyAsync(p => p.TicketId == ticket.Id && p.Email == normalized, ct);
        if (!exists)
        {
            var participant = new TicketParticipant
            {
                TicketId = ticket.Id,
                Email = normalized,
                Name = name,
                Role = role,
                AddedAtUtc = _clock.UtcNow,
            };
            ticket.Participants.Add(participant);
            _db.TicketParticipants.Add(participant);
        }
    }

    private async Task<string> ResolveMailboxAsync(Ticket ticket, CancellationToken ct)
    {
        if (ticket.MailboxId is not null)
        {
            var address = await _db.EmailMailboxes.AsNoTracking()
                .Where(m => m.Id == ticket.MailboxId)
                .Select(m => m.Address)
                .FirstOrDefaultAsync(ct);
            if (address is not null)
            {
                return address;
            }
        }

        var defaultMailbox = await _db.EmailMailboxes.AsNoTracking()
            .Where(m => m.IsActive && !m.IsDeleted)
            .OrderByDescending(m => m.IsDefault)
            .Select(m => m.Address)
            .FirstOrDefaultAsync(ct);
        return defaultMailbox ?? throw new DomainException("No active support mailbox is configured.");
    }

    private async Task<Ticket> LoadForUpdateAsync(Guid ticketId, uint? expectedRowVersion, CancellationToken ct)
    {
        var ticket = await _db.Tickets
            .Include(t => t.Sla)
            .Include(t => t.Participants)
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct)
            ?? throw new NotFoundException($"Ticket {ticketId} not found.");

        await _authorization.EnsureCanAccessTicketAsync(ticket, ct);

        if (expectedRowVersion is not null && ticket.RowVersion != expectedRowVersion)
        {
            throw new ConcurrencyConflictException();
        }

        return ticket;
    }

    private async Task SaveWithConcurrencyAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConcurrencyConflictException();
        }
    }

    public static string HtmlToText(string html)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(html, "<(br|/p|/div|/tr)[^>]*>", "\n",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        return System.Net.WebUtility.HtmlDecode(text).Trim();
    }
}
