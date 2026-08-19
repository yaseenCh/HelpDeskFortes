using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Delta-based mailbox synchronization. Used by the polling worker, the
/// reconciliation sweep (webhook fallback) and the admin "Synchronize Now" action.
/// Webhook notifications and polling both funnel into <see cref="EmailIngestionService"/>,
/// and processing is idempotent, so overlap is harmless.</summary>
public class MailboxSyncService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly IEmailProvider _emailProvider;
    private readonly EmailIngestionService _ingestion;
    private readonly ILogger<MailboxSyncService> _logger;

    public MailboxSyncService(
        IApplicationDbContext db,
        IClock clock,
        IEmailProvider emailProvider,
        EmailIngestionService ingestion,
        ILogger<MailboxSyncService> logger)
    {
        _db = db;
        _clock = clock;
        _emailProvider = emailProvider;
        _ingestion = ingestion;
        _logger = logger;
    }

    public async Task<int> SyncAllMailboxesAsync(CancellationToken ct)
    {
        var mailboxes = await _db.EmailMailboxes
            .Where(m => m.IsActive && !m.IsDeleted)
            .ToListAsync(ct);

        var processed = 0;
        foreach (var mailbox in mailboxes)
        {
            processed += await SyncMailboxAsync(mailbox.Id, ct);
        }

        return processed;
    }

    public async Task<int> SyncMailboxAsync(Guid mailboxId, CancellationToken ct)
    {
        var mailbox = await _db.EmailMailboxes.FirstOrDefaultAsync(m => m.Id == mailboxId, ct)
            ?? throw new InvalidOperationException($"Mailbox {mailboxId} not found.");

        var syncState = await _db.EmailSyncStates
            .FirstOrDefaultAsync(s => s.MailboxId == mailboxId && s.FolderName == "Inbox", ct);
        if (syncState is null)
        {
            syncState = new EmailSyncState
            {
                MailboxId = mailboxId,
                FolderName = "Inbox",
                CreatedAtUtc = _clock.UtcNow,
            };
            _db.EmailSyncStates.Add(syncState);
        }

        FetchResult result;
        try
        {
            result = await _emailProvider.FetchInboxAsync(mailbox.Address, syncState.DeltaLink, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Mailbox sync failed for {Mailbox}", mailbox.Address);
            throw;
        }

        var processed = 0;
        foreach (var email in result.Messages)
        {
            ct.ThrowIfCancellationRequested();
            var outcome = await _ingestion.ProcessAsync(mailboxId, email, ct);
            if (outcome.Outcome is IngestionOutcome.CreatedTicket or IngestionOutcome.AppendedToTicket)
            {
                processed++;
            }
        }

        syncState.DeltaLink = result.NextDeltaLink;
        syncState.LastSyncAtUtc = _clock.UtcNow;
        syncState.ModifiedAtUtc = _clock.UtcNow;
        mailbox.LastSyncAtUtc = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return processed;
    }

    /// <summary>Fetch and process a single message (webhook path).</summary>
    public async Task<IngestionResult?> ProcessSingleMessageAsync(Guid mailboxId, string providerMessageId, CancellationToken ct)
    {
        var mailbox = await _db.EmailMailboxes.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mailboxId, ct);
        if (mailbox is null)
        {
            return null;
        }

        var email = await _emailProvider.GetMessageAsync(mailbox.Address, providerMessageId, ct);
        if (email is null)
        {
            return null;
        }

        return await _ingestion.ProcessAsync(mailboxId, email, ct);
    }

    /// <summary>Retries failed email processing entries that are due.</summary>
    public async Task<int> RetryFailedAsync(int maxAttempts, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var due = await _db.EmailProcessingLogs.AsNoTracking()
            .Where(l => l.Status == EmailProcessingStatus.Failed &&
                        l.AttemptCount < maxAttempts &&
                        (l.NextRetryAtUtc == null || l.NextRetryAtUtc <= now))
            .OrderBy(l => l.FirstSeenAtUtc)
            .Take(50)
            .Select(l => new { l.MailboxId, l.GraphMessageId })
            .ToListAsync(ct);

        var recovered = 0;
        foreach (var item in due)
        {
            var result = await ProcessSingleMessageAsync(item.MailboxId, item.GraphMessageId, ct);
            if (result?.Outcome is IngestionOutcome.CreatedTicket or IngestionOutcome.AppendedToTicket or IngestionOutcome.Duplicate)
            {
                recovered++;
            }
        }

        return recovered;
    }
}
