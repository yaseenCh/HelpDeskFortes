using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;
using SupportDesk.Domain.Services;

namespace SupportDesk.Application.Services;

public enum IngestionOutcome
{
    CreatedTicket = 0,
    AppendedToTicket = 1,
    Duplicate = 2,
    IgnoredAutomated = 3,
    Failed = 4,
}

public sealed record IngestionResult(IngestionOutcome Outcome, Guid? TicketId, Guid? TicketMessageId);

/// <summary>Turns incoming emails into tickets/messages. Shared by the polling worker and
/// the Graph webhook path so both behave identically. Idempotent per provider message id.</summary>
public class EmailIngestionService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IEmailProvider _emailProvider;
    private readonly IFileStorage _fileStorage;
    private readonly IHtmlSanitizerService _sanitizer;
    private readonly ITicketNumberGenerator _ticketNumbers;
    private readonly ITicketClassificationService _classifier;
    private readonly SlaService _sla;
    private readonly AuditService _audit;
    private readonly SettingsService _settings;
    private readonly SecureTokenService _tokens;
    private readonly TicketService _ticketService;
    private readonly SecurityOptions _security;
    private readonly ILogger<EmailIngestionService> _logger;

    public EmailIngestionService(
        IApplicationDbContext db,
        IClock clock,
        ICurrentUser currentUser,
        IEmailProvider emailProvider,
        IFileStorage fileStorage,
        IHtmlSanitizerService sanitizer,
        ITicketNumberGenerator ticketNumbers,
        ITicketClassificationService classifier,
        SlaService sla,
        AuditService audit,
        SettingsService settings,
        SecureTokenService tokens,
        TicketService ticketService,
        IOptions<SecurityOptions> security,
        ILogger<EmailIngestionService> logger)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _emailProvider = emailProvider;
        _fileStorage = fileStorage;
        _sanitizer = sanitizer;
        _ticketNumbers = ticketNumbers;
        _classifier = classifier;
        _sla = sla;
        _audit = audit;
        _settings = settings;
        _tokens = tokens;
        _ticketService = ticketService;
        _security = security.Value;
        _logger = logger;
    }

    public async Task<IngestionResult> ProcessAsync(Guid mailboxId, IncomingEmail email, CancellationToken ct)
    {
        var mailbox = await _db.EmailMailboxes.FirstOrDefaultAsync(m => m.Id == mailboxId, ct)
            ?? throw new InvalidOperationException($"Mailbox {mailboxId} not found.");
        var now = _clock.UtcNow;

        // ---- Idempotency: one stored message per provider message id / internet message id.
        var log = await _db.EmailProcessingLogs
            .FirstOrDefaultAsync(l => l.MailboxId == mailboxId && l.GraphMessageId == email.ProviderMessageId, ct);
        if (log is { Status: EmailProcessingStatus.Processed or EmailProcessingStatus.Duplicate or EmailProcessingStatus.IgnoredAutomated })
        {
            return new IngestionResult(IngestionOutcome.Duplicate, log.TicketId, log.TicketMessageId);
        }

        if (log is null)
        {
            log = new EmailProcessingLog
            {
                MailboxId = mailboxId,
                GraphMessageId = email.ProviderMessageId,
                InternetMessageId = email.InternetMessageId,
                Subject = Truncate(email.Subject, 500),
                FromEmail = email.From.Address.ToLowerInvariant(),
                Status = EmailProcessingStatus.Pending,
                FirstSeenAtUtc = now,
            };
            _db.EmailProcessingLogs.Add(log);
        }

        log.AttemptCount++;

        try
        {
            if (email.InternetMessageId is not null)
            {
                var existing = await _db.TicketMessages.AsNoTracking()
                    .Where(m => m.InternetMessageId == email.InternetMessageId && m.MailboxId == mailboxId)
                    .Select(m => new { m.Id, m.TicketId })
                    .FirstOrDefaultAsync(ct);
                if (existing is not null)
                {
                    log.Status = EmailProcessingStatus.Duplicate;
                    log.TicketId = existing.TicketId;
                    log.TicketMessageId = existing.Id;
                    log.ProcessedAtUtc = now;
                    await _db.SaveChangesAsync(ct);
                    return new IngestionResult(IngestionOutcome.Duplicate, existing.TicketId, existing.Id);
                }
            }

            // ---- Self-sent mail (e.g. the mailbox's own outgoing copies) is never processed.
            if (string.Equals(email.From.Address, mailbox.Address, StringComparison.OrdinalIgnoreCase))
            {
                log.Status = EmailProcessingStatus.IgnoredAutomated;
                log.Error = "Sender is the support mailbox itself.";
                log.ProcessedAtUtc = now;
                await _db.SaveChangesAsync(ct);
                return new IngestionResult(IngestionOutcome.IgnoredAutomated, null, null);
            }

            var isAutomated = AutomatedEmailDetector.IsAutomated(email);
            var matchedTicket = await MatchTicketAsync(mailboxId, email, ct);

            if (matchedTicket is null && isAutomated)
            {
                // Automated mail never opens tickets (mail loop protection); it is recorded for diagnostics.
                log.Status = EmailProcessingStatus.IgnoredAutomated;
                log.ProcessedAtUtc = now;
                await _db.SaveChangesAsync(ct);
                return new IngestionResult(IngestionOutcome.IgnoredAutomated, null, null);
            }

            mailbox.LastIncomingEmailAtUtc = now;

            IngestionResult result;
            if (matchedTicket is not null)
            {
                result = await AppendToTicketAsync(mailbox, matchedTicket, email, isAutomated, log, ct);
            }
            else
            {
                result = await CreateTicketFromEmailAsync(mailbox, email, log, ct);
            }

            await _db.SaveChangesAsync(ct);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to process incoming email {GraphMessageId} for mailbox {Mailbox}", email.ProviderMessageId, mailbox.Address);
            log.Status = EmailProcessingStatus.Failed;
            log.Error = Truncate(ex.Message, 2000);
            log.NextRetryAtUtc = now.AddMinutes(Math.Min(60, Math.Pow(2, log.AttemptCount)));
            await _db.SaveChangesAsync(ct);
            return new IngestionResult(IngestionOutcome.Failed, null, null);
        }
    }

    /// <summary>Threading algorithm. Priority: In-Reply-To, References, subject ticket marker,
    /// then (safe) Graph conversation correlation. Subject text alone never merges tickets.</summary>
    public async Task<Ticket?> MatchTicketAsync(Guid mailboxId, IncomingEmail email, CancellationToken ct)
    {
        // 1. In-Reply-To header.
        if (!string.IsNullOrWhiteSpace(email.InReplyTo))
        {
            var ticket = await FindTicketByInternetMessageIdAsync(email.InReplyTo.Trim(), ct);
            if (ticket is not null)
            {
                return ticket;
            }
        }

        // 2. References header chain (newest last; search all).
        foreach (var reference in email.References.Reverse())
        {
            var ticket = await FindTicketByInternetMessageIdAsync(reference.Trim(), ct);
            if (ticket is not null)
            {
                return ticket;
            }
        }

        // 3. Ticket marker in subject, e.g. [SUP-2026-000421].
        var prefix = await _settings.GetTicketPrefixAsync(ct);
        var ticketNumber = TicketNumberFormatter.ExtractFromText(email.Subject, prefix);
        if (ticketNumber is not null)
        {
            var ticket = await _db.Tickets
                .Include(t => t.Sla).Include(t => t.Participants)
                .FirstOrDefaultAsync(t => t.TicketNumber == ticketNumber, ct);
            if (ticket is not null)
            {
                return ticket;
            }
        }

        // 4. Graph conversation correlation, restricted to the same mailbox and to conversations
        //    the sender already participates in (avoids merging unrelated mail).
        if (!string.IsNullOrWhiteSpace(email.ConversationId))
        {
            var sender = email.From.Address.ToLowerInvariant();
            var ticket = await _db.Tickets
                .Include(t => t.Sla).Include(t => t.Participants)
                .Where(t => t.MailboxId == mailboxId &&
                            t.Messages.Any(m => m.GraphConversationId == email.ConversationId) &&
                            (t.RequesterEmail == sender || t.Participants.Any(p => p.Email == sender)))
                .OrderByDescending(t => t.CreatedAtUtc)
                .FirstOrDefaultAsync(ct);
            if (ticket is not null)
            {
                return ticket;
            }
        }

        return null;
    }

    private async Task<Ticket?> FindTicketByInternetMessageIdAsync(string internetMessageId, CancellationToken ct)
    {
        if (internetMessageId.Length == 0)
        {
            return null;
        }

        var ticketId = await _db.TicketMessages.AsNoTracking()
            .Where(m => m.InternetMessageId == internetMessageId)
            .Select(m => (Guid?)m.TicketId)
            .FirstOrDefaultAsync(ct);
        if (ticketId is null)
        {
            return null;
        }

        return await _db.Tickets
            .Include(t => t.Sla).Include(t => t.Participants)
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct);
    }

    private async Task<IngestionResult> AppendToTicketAsync(
        EmailMailbox mailbox, Ticket ticket, IncomingEmail email, bool isAutomated, EmailProcessingLog log, CancellationToken ct)
    {
        var now = _clock.UtcNow;

        // Closed + customer reply: configuration decides between reopening and a follow-up ticket.
        if (ticket.Status == TicketStatus.Closed && !isAutomated)
        {
            var reopenClosed = await _settings.GetReopenClosedOnReplyAsync(ct);
            if (!reopenClosed)
            {
                return await CreateTicketFromEmailAsync(mailbox, email, log, ct, previousTicket: ticket);
            }
        }

        var message = BuildIncomingMessage(mailbox, ticket, email, isAutomated);
        _db.TicketMessages.Add(message);
        await StoreAttachmentsAsync(mailbox, ticket, message, email, ct);

        await _ticketService.AddParticipantIfMissingAsync(ticket, email.From.Address, email.From.Name, ParticipantRole.Cc, ct);
        foreach (var cc in email.Cc)
        {
            if (!string.Equals(cc.Address, mailbox.Address, StringComparison.OrdinalIgnoreCase))
            {
                await _ticketService.AddParticipantIfMissingAsync(ticket, cc.Address, cc.Name, ParticipantRole.Cc, ct);
            }
        }

        ticket.LastActivityAtUtc = now;
        if (!isAutomated)
        {
            ticket.LastCustomerActivityAtUtc = now;

            // Customer replies reopen resolved (and, per configuration, closed) tickets and
            // move Pending Customer tickets back to Open.
            if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed or TicketStatus.PendingCustomer)
            {
                await _ticketService.TransitionAsync(ticket, TicketStatus.Open, "Customer replied", ct);
            }
        }

        log.Status = isAutomated ? EmailProcessingStatus.IgnoredAutomated : EmailProcessingStatus.Processed;
        log.TicketId = ticket.Id;
        log.TicketMessageId = message.Id;
        log.ProcessedAtUtc = now;
        return new IngestionResult(IngestionOutcome.AppendedToTicket, ticket.Id, message.Id);
    }

    private async Task<IngestionResult> CreateTicketFromEmailAsync(
        EmailMailbox mailbox, IncomingEmail email, EmailProcessingLog log, CancellationToken ct, Ticket? previousTicket = null)
    {
        var now = _clock.UtcNow;
        var subject = string.IsNullOrWhiteSpace(email.Subject) ? "(no subject)" : email.Subject.Trim();

        var classification = await _classifier.ClassifyAsync(new EmailClassificationInput(
            email.From.Address,
            mailbox.Address,
            subject,
            email.TextBody ?? TicketService.HtmlToText(email.HtmlBody ?? string.Empty)), ct);

        var ticket = new Ticket
        {
            TicketNumber = await _ticketNumbers.NextAsync(ct),
            Subject = Truncate(subject, 500)!,
            RequesterEmail = email.From.Address.ToLowerInvariant(),
            RequesterName = email.From.Name,
            Status = TicketStatus.New,
            Priority = classification.Priority ?? TicketPriority.Normal,
            SupportTeamId = classification.TeamId,
            MailboxId = mailbox.Id,
            PreviousTicketId = previousTicket?.Id,
            CreatedAtUtc = now,
            CreatedBy = "email",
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
        foreach (var cc in email.Cc)
        {
            if (!string.Equals(cc.Address, mailbox.Address, StringComparison.OrdinalIgnoreCase))
            {
                ticket.Participants.Add(new TicketParticipant
                {
                    TicketId = ticket.Id,
                    Email = cc.Address.ToLowerInvariant(),
                    Name = cc.Name,
                    Role = ParticipantRole.Cc,
                    AddedAtUtc = now,
                });
            }
        }

        var message = BuildIncomingMessage(mailbox, ticket, email, isAutomated: false);
        ticket.Messages.Add(message);
        _db.Tickets.Add(ticket);
        await StoreAttachmentsAsync(mailbox, ticket, message, email, ct);
        await _sla.ApplySlaAsync(ticket, ct);

        _audit.Log(AuditActions.TicketCreated, nameof(Ticket), ticket.Id.ToString(), newValue: ticket.TicketNumber);
        if (classification.MatchedRuleName is not null)
        {
            _audit.Log(AuditActions.RoutingApplied, nameof(Ticket), ticket.Id.ToString(), newValue: classification.MatchedRuleName);
        }

        log.Status = EmailProcessingStatus.Processed;
        log.TicketId = ticket.Id;
        log.TicketMessageId = message.Id;
        log.ProcessedAtUtc = now;

        if (await _settings.GetSendAcknowledgementAsync(ct))
        {
            await SendAcknowledgementAsync(mailbox, ticket, email, ct);
        }

        return new IngestionResult(IngestionOutcome.CreatedTicket, ticket.Id, message.Id);
    }

    private TicketMessage BuildIncomingMessage(EmailMailbox mailbox, Ticket ticket, IncomingEmail email, bool isAutomated)
    {
        var message = new TicketMessage
        {
            TicketId = ticket.Id,
            Direction = MessageDirection.Incoming,
            FromEmail = email.From.Address.ToLowerInvariant(),
            FromName = email.From.Name,
            Subject = Truncate(email.Subject, 500),
            HtmlBody = email.HtmlBody,
            SanitizedHtmlBody = email.HtmlBody is null ? null : _sanitizer.Sanitize(email.HtmlBody),
            PlainTextBody = email.TextBody ?? (email.HtmlBody is null ? null : TicketService.HtmlToText(email.HtmlBody)),
            InternetMessageId = email.InternetMessageId,
            InReplyTo = email.InReplyTo,
            References = email.References.Count == 0 ? null : string.Join(" ", email.References),
            GraphMessageId = email.ProviderMessageId,
            GraphConversationId = email.ConversationId,
            MailboxId = mailbox.Id,
            ReceivedAtUtc = email.ReceivedAtUtc ?? _clock.UtcNow,
            IsAutomated = isAutomated,
            CreatedAtUtc = _clock.UtcNow,
            CreatedBy = "email",
        };

        foreach (var to in email.To)
        {
            message.Recipients.Add(new TicketMessageRecipient
            {
                TicketMessageId = message.Id,
                Type = RecipientType.To,
                Email = to.Address.ToLowerInvariant(),
                Name = to.Name,
            });
        }

        foreach (var cc in email.Cc)
        {
            message.Recipients.Add(new TicketMessageRecipient
            {
                TicketMessageId = message.Id,
                Type = RecipientType.Cc,
                Email = cc.Address.ToLowerInvariant(),
                Name = cc.Name,
            });
        }

        return message;
    }

    private async Task StoreAttachmentsAsync(EmailMailbox mailbox, Ticket ticket, TicketMessage message, IncomingEmail email, CancellationToken ct)
    {
        foreach (var info in email.Attachments.Where(a => !a.IsInline))
        {
            var maxBytes = (long)_security.MaxAttachmentSizeMb * 1024 * 1024;
            if (info.SizeBytes > maxBytes)
            {
                _logger.LogWarning("Skipping oversized attachment {FileName} ({Size} bytes) on message {MessageId}",
                    info.FileName, info.SizeBytes, email.ProviderMessageId);
                continue;
            }

            byte[] content;
            try
            {
                content = await _emailProvider.DownloadAttachmentAsync(mailbox.Address, email.ProviderMessageId, info.ProviderAttachmentId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Failed to download attachment {FileName} for message {MessageId}", info.FileName, email.ProviderMessageId);
                continue;
            }

            var safeName = TicketService.SafeFileName(info.FileName);
            var key = $"tickets/{ticket.Id:N}/{Guid.NewGuid():N}/{safeName}";
            using var stream = new MemoryStream(content);
            await _fileStorage.SaveAsync(key, stream, info.ContentType, ct);
            _db.TicketAttachments.Add(new TicketAttachment
            {
                TicketId = ticket.Id,
                TicketMessageId = message.Id,
                FileName = safeName,
                ContentType = info.ContentType,
                SizeBytes = content.LongLength,
                StorageKey = key,
                CreatedAtUtc = _clock.UtcNow,
                CreatedBy = "email",
            });
        }
    }

    private async Task SendAcknowledgementAsync(EmailMailbox mailbox, Ticket ticket, IncomingEmail email, CancellationToken ct)
    {
        try
        {
            var template = await _db.EmailTemplates.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Key == "Acknowledgement" && t.Enabled, ct);
            if (template is null)
            {
                return;
            }

            var resolveToken = _tokens.CreateToken(ticket.Id, SecureActionType.ResolveTicket);
            var resolveLink = $"{_security.PublicBaseUrl.TrimEnd('/')}/tickets/resolve?token={Uri.EscapeDataString(resolveToken)}";
            var variables = new Dictionary<string, string?>
            {
                ["TicketNumber"] = ticket.TicketNumber,
                ["CustomerName"] = ticket.RequesterName ?? ticket.RequesterEmail,
                ["Subject"] = ticket.Subject,
                ["SupportTeam"] = null,
                ["ConsultantName"] = null,
                ["ResolveLink"] = resolveLink,
            };

            var result = await _emailProvider.SendEmailAsync(new OutgoingEmailRequest
            {
                MailboxAddress = mailbox.Address,
                To = [new EmailAddress(ticket.RequesterEmail, ticket.RequesterName)],
                Subject = TemplateRenderer.Render(template.SubjectTemplate, variables, htmlEncode: false) + $" [{ticket.TicketNumber}]",
                HtmlBody = TemplateRenderer.Render(template.BodyTemplate, variables),
                ReplyToProviderMessageId = email.ProviderMessageId,
                ReplyToInternetMessageId = email.InternetMessageId,
            }, ct);

            _db.TicketMessages.Add(new TicketMessage
            {
                TicketId = ticket.Id,
                Direction = MessageDirection.Outgoing,
                FromEmail = mailbox.Address,
                Subject = $"Acknowledgement [{ticket.TicketNumber}]",
                PlainTextBody = "Automatic acknowledgement sent.",
                InternetMessageId = result.InternetMessageId,
                GraphMessageId = result.ProviderMessageId,
                GraphConversationId = result.ConversationId,
                MailboxId = mailbox.Id,
                SentAtUtc = result.SentAtUtc,
                IsAutomated = true,
                CreatedAtUtc = _clock.UtcNow,
                CreatedBy = "system",
            });
            mailbox.LastOutgoingEmailAtUtc = _clock.UtcNow;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Acknowledgement failures must not fail ticket creation.
            _logger.LogError(ex, "Failed to send acknowledgement for ticket {TicketNumber}", ticket.TicketNumber);
        }
    }

    private static string? Truncate(string? value, int max)
        => value is null ? null : (value.Length <= max ? value : value[..max]);
}
