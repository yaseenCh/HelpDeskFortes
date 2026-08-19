using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Application.Services;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;
using SupportDesk.Infrastructure.Jobs;
using SupportDesk.Infrastructure.Persistence;

namespace SupportDesk.Worker.Services;

/// <summary>Waits for the database and applies migrations before other services start
/// (only when the web app hasn't already done so).</summary>
public class MigrationHostedService : IHostedService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<MigrationHostedService> _logger;

    public MigrationHostedService(IServiceProvider services, ILogger<MigrationHostedService> logger)
    {
        _services = services;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            try
            {
                using var scope = _services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<SupportDeskDbContext>();
                if (await db.Database.CanConnectAsync(cancellationToken))
                {
                    var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);
                    if (pending.Any())
                    {
                        _logger.LogInformation("Applying pending migrations from worker");
                        await db.Database.MigrateAsync(cancellationToken);
                    }

                    return;
                }
            }
            catch (Exception ex) when (attempt < 10 && ex is not OperationCanceledException)
            {
                _logger.LogWarning("Database not ready (attempt {Attempt}): {Message}", attempt, ex.Message);
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, attempt * 3)), cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Base class for periodic scoped work with error isolation.</summary>
public abstract class PeriodicService : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger _logger;

    protected PeriodicService(IServiceProvider services, ILogger logger)
    {
        _services = services;
        _logger = logger;
    }

    protected abstract TimeSpan Interval { get; }

    protected virtual TimeSpan InitialDelay => TimeSpan.FromSeconds(10);

    protected abstract Task RunOnceAsync(IServiceProvider scoped, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(InitialDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _services.CreateScope();
                await RunOnceAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Service} iteration failed", GetType().Name);
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

/// <summary>Fetches new mail. In Polling mode this is the primary ingestion path; in
/// GraphWebhook mode it acts as the reconciliation fallback so mail is never lost.</summary>
public class EmailPollingService : PeriodicService
{
    private readonly EmailProcessingOptions _options;

    public EmailPollingService(IServiceProvider services, ILogger<EmailPollingService> logger, IOptions<EmailProcessingOptions> options)
        : base(services, logger)
    {
        _options = options.Value;
    }

    protected override TimeSpan Interval => TimeSpan.FromSeconds(
        _options.Mode == EmailProcessingMode.Polling ? _options.PollingIntervalSeconds : _options.ReconciliationIntervalSeconds);

    protected override async Task RunOnceAsync(IServiceProvider scoped, CancellationToken ct)
    {
        var sync = scoped.GetRequiredService<MailboxSyncService>();
        await sync.SyncAllMailboxesAsync(ct);
    }
}

/// <summary>Processes durable background jobs with optimistic claiming (safe with
/// multiple worker instances) and exponential retry backoff.</summary>
public class JobProcessorService : PeriodicService
{
    private readonly BackgroundJobOptions _options;
    private readonly ILogger<JobProcessorService> _logger;

    public JobProcessorService(IServiceProvider services, ILogger<JobProcessorService> logger, IOptions<BackgroundJobOptions> options)
        : base(services, logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    protected override TimeSpan Interval => TimeSpan.FromSeconds(_options.PollIntervalSeconds);

    protected override async Task RunOnceAsync(IServiceProvider scoped, CancellationToken ct)
    {
        var db = scoped.GetRequiredService<SupportDeskDbContext>();
        var clock = scoped.GetRequiredService<IClock>();
        var now = clock.UtcNow;

        var candidates = await db.BackgroundJobs.AsNoTracking()
            .Where(j => j.Status == BackgroundJobStatus.Pending && j.RunAtUtc <= now)
            .OrderBy(j => j.RunAtUtc)
            .Take(20)
            .Select(j => j.Id)
            .ToListAsync(ct);

        foreach (var jobId in candidates)
        {
            // Optimistic claim: only one processor can flip Pending -> Running.
            var claimed = await db.BackgroundJobs
                .Where(j => j.Id == jobId && j.Status == BackgroundJobStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, BackgroundJobStatus.Running)
                    .SetProperty(j => j.StartedAtUtc, now), ct);
            if (claimed == 0)
            {
                continue;
            }

            var job = await db.BackgroundJobs.FirstAsync(j => j.Id == jobId, ct);
            try
            {
                await ExecuteJobAsync(scoped, job, ct);
                job.Status = BackgroundJobStatus.Succeeded;
                job.CompletedAtUtc = clock.UtcNow;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                job.AttemptCount++;
                job.LastError = ex.Message.Length > 1900 ? ex.Message[..1900] : ex.Message;
                if (job.AttemptCount >= job.MaxAttempts)
                {
                    job.Status = BackgroundJobStatus.Abandoned;
                    _logger.LogError(ex, "Job {JobId} ({JobType}) abandoned after {Attempts} attempts", job.Id, job.JobType, job.AttemptCount);
                }
                else
                {
                    job.Status = BackgroundJobStatus.Pending;
                    var delay = TimeSpan.FromSeconds(_options.RetryBaseDelaySeconds * Math.Pow(2, job.AttemptCount - 1));
                    job.RunAtUtc = clock.UtcNow + (delay > TimeSpan.FromHours(6) ? TimeSpan.FromHours(6) : delay);
                    _logger.LogWarning(ex, "Job {JobId} ({JobType}) failed; retry {Attempt}/{Max} at {RunAt}", job.Id, job.JobType, job.AttemptCount, job.MaxAttempts, job.RunAtUtc);
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task ExecuteJobAsync(IServiceProvider scoped, BackgroundJob job, CancellationToken ct)
    {
        var sync = scoped.GetRequiredService<MailboxSyncService>();
        switch (job.JobType)
        {
            case JobTypes.ProcessGraphNotification:
            {
                var payload = JsonSerializer.Deserialize<ProcessGraphNotificationPayload>(job.PayloadJson!)
                    ?? throw new InvalidOperationException("Invalid job payload.");
                var result = await sync.ProcessSingleMessageAsync(payload.MailboxId, payload.GraphMessageId, ct);
                if (result is { Outcome: IngestionOutcome.Failed })
                {
                    throw new InvalidOperationException("Email ingestion reported failure; see EmailProcessingLogs.");
                }

                break;
            }

            case JobTypes.SyncMailbox:
            {
                var payload = JsonSerializer.Deserialize<SyncMailboxPayload>(job.PayloadJson!)
                    ?? throw new InvalidOperationException("Invalid job payload.");
                await sync.SyncMailboxAsync(payload.MailboxId, ct);
                break;
            }

            default:
                throw new InvalidOperationException($"Unknown job type '{job.JobType}'.");
        }
    }
}

/// <summary>Keeps Graph change-notification subscriptions alive in webhook mode:
/// creates missing ones, renews expiring ones, recreates expired ones.</summary>
public class SubscriptionRenewalService : PeriodicService
{
    private readonly EmailProcessingOptions _options;
    private readonly ILogger<SubscriptionRenewalService> _logger;

    public SubscriptionRenewalService(IServiceProvider services, ILogger<SubscriptionRenewalService> logger, IOptions<EmailProcessingOptions> options)
        : base(services, logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    protected override TimeSpan Interval => TimeSpan.FromMinutes(10);

    protected override async Task RunOnceAsync(IServiceProvider scoped, CancellationToken ct)
    {
        if (_options.Mode != EmailProcessingMode.GraphWebhook)
        {
            return;
        }

        var db = scoped.GetRequiredService<SupportDeskDbContext>();
        var manager = scoped.GetRequiredService<IGraphSubscriptionManager>();
        var clock = scoped.GetRequiredService<IClock>();
        var now = clock.UtcNow;
        var renewalThreshold = now.AddMinutes(_options.SubscriptionRenewalLeadMinutes);

        var mailboxes = await db.EmailMailboxes.Where(m => m.IsActive && !m.IsDeleted).ToListAsync(ct);
        foreach (var mailbox in mailboxes)
        {
            var subscription = await db.EmailSubscriptions
                .Where(s => s.MailboxId == mailbox.Id && s.IsActive)
                .OrderByDescending(s => s.ExpiresAtUtc)
                .FirstOrDefaultAsync(ct);

            try
            {
                if (subscription is null || subscription.ExpiresAtUtc <= now)
                {
                    if (subscription is not null)
                    {
                        subscription.IsActive = false;
                    }

                    var clientState = Guid.NewGuid().ToString("N");
                    var info = await manager.CreateAsync(mailbox.Address, clientState, ct);
                    db.EmailSubscriptions.Add(new EmailSubscription
                    {
                        MailboxId = mailbox.Id,
                        GraphSubscriptionId = info.SubscriptionId,
                        ClientState = clientState,
                        ExpiresAtUtc = info.ExpiresAtUtc,
                        IsActive = true,
                        CreatedAtUtc = now,
                        CreatedBy = "worker",
                    });
                    _logger.LogInformation("Created Graph subscription for {Mailbox}, expires {Expires}", mailbox.Address, info.ExpiresAtUtc);
                }
                else if (subscription.ExpiresAtUtc <= renewalThreshold)
                {
                    var info = await manager.RenewAsync(subscription.GraphSubscriptionId, ct);
                    subscription.ExpiresAtUtc = info.ExpiresAtUtc;
                    subscription.LastRenewedAtUtc = now;
                    _logger.LogInformation("Renewed Graph subscription for {Mailbox}, expires {Expires}", mailbox.Address, info.ExpiresAtUtc);
                }

                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Subscription maintenance failed for {Mailbox}", mailbox.Address);
            }
        }
    }
}

/// <summary>Marks SLA breaches and writes the worker heartbeat.</summary>
public class SlaMonitorService : PeriodicService
{
    public SlaMonitorService(IServiceProvider services, ILogger<SlaMonitorService> logger)
        : base(services, logger)
    {
    }

    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);

    protected override async Task RunOnceAsync(IServiceProvider scoped, CancellationToken ct)
    {
        var sla = scoped.GetRequiredService<SlaService>();
        await sla.CheckBreachesAsync(ct);

        // Heartbeat consumed by the web app's /health/ready worker check.
        var db = scoped.GetRequiredService<SupportDeskDbContext>();
        var clock = scoped.GetRequiredService<IClock>();
        var heartbeat = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == "WorkerHeartbeatUtc", ct);
        if (heartbeat is null)
        {
            db.SystemSettings.Add(new SystemSetting
            {
                Key = "WorkerHeartbeatUtc",
                Value = clock.UtcNow.ToString("O"),
                Description = "Timestamp of the worker's last liveness heartbeat.",
                CreatedAtUtc = clock.UtcNow,
                CreatedBy = "worker",
            });
        }
        else
        {
            heartbeat.Value = clock.UtcNow.ToString("O");
            heartbeat.ModifiedAtUtc = clock.UtcNow;
            heartbeat.ModifiedBy = "worker";
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Hourly housekeeping: auto-close, failed email retries, expired token cleanup.</summary>
public class MaintenanceHostedService : PeriodicService
{
    private readonly BackgroundJobOptions _jobOptions;

    public MaintenanceHostedService(IServiceProvider services, ILogger<MaintenanceHostedService> logger, IOptions<BackgroundJobOptions> jobOptions)
        : base(services, logger)
    {
        _jobOptions = jobOptions.Value;
    }

    protected override TimeSpan Interval => TimeSpan.FromMinutes(15);

    protected override async Task RunOnceAsync(IServiceProvider scoped, CancellationToken ct)
    {
        var maintenance = scoped.GetRequiredService<MaintenanceService>();
        await maintenance.AutoCloseResolvedTicketsAsync(ct);
        await maintenance.CleanupExpiredTokensAsync(ct);

        var sync = scoped.GetRequiredService<MailboxSyncService>();
        await sync.RetryFailedAsync(_jobOptions.MaxAttempts, ct);
    }
}
