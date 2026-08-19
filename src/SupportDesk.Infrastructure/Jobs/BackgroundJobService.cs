using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Infrastructure.Jobs;

/// <summary>PostgreSQL-backed durable job queue. Jobs survive restarts and are retried
/// with exponential backoff by the worker's job processor.</summary>
public class BackgroundJobService : IBackgroundJobService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly BackgroundJobOptions _options;

    public BackgroundJobService(IApplicationDbContext db, IClock clock, IOptions<BackgroundJobOptions> options)
    {
        _db = db;
        _clock = clock;
        _options = options.Value;
    }

    public async Task EnqueueAsync(string jobType, object? payload, string? dedupKey = null, TimeSpan? delay = null, CancellationToken ct = default)
    {
        if (dedupKey is not null)
        {
            var exists = await _db.BackgroundJobs.AsNoTracking()
                .AnyAsync(j => j.DedupKey == dedupKey && j.Status == BackgroundJobStatus.Pending, ct);
            if (exists)
            {
                return;
            }
        }

        var now = _clock.UtcNow;
        _db.BackgroundJobs.Add(new BackgroundJob
        {
            JobType = jobType,
            PayloadJson = payload is null ? null : JsonSerializer.Serialize(payload),
            Status = BackgroundJobStatus.Pending,
            MaxAttempts = _options.MaxAttempts,
            CreatedAtUtc = now,
            RunAtUtc = now + (delay ?? TimeSpan.Zero),
            DedupKey = dedupKey,
        });
        await _db.SaveChangesAsync(ct);
    }
}

/// <summary>Well-known job type names.</summary>
public static class JobTypes
{
    public const string ProcessGraphNotification = "process-graph-notification";
    public const string SyncMailbox = "sync-mailbox";
}

public sealed record ProcessGraphNotificationPayload(Guid MailboxId, string GraphMessageId);
public sealed record SyncMailboxPayload(Guid MailboxId);
