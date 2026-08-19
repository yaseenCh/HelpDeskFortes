using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Infrastructure.Persistence;

namespace SupportDesk.Web.Health;

public class DatabaseHealthCheck : IHealthCheck
{
    private readonly SupportDeskDbContext _db;

    public DatabaseHealthCheck(SupportDeskDbContext db)
    {
        _db = db;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        => await _db.Database.CanConnectAsync(ct)
            ? HealthCheckResult.Healthy("PostgreSQL reachable")
            : HealthCheckResult.Unhealthy("Cannot connect to PostgreSQL");
}

public class StorageHealthCheck : IHealthCheck
{
    private readonly IFileStorage _storage;

    public StorageHealthCheck(IFileStorage storage)
    {
        _storage = storage;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        => await _storage.IsHealthyAsync(ct)
            ? HealthCheckResult.Healthy("Object storage reachable")
            : HealthCheckResult.Unhealthy("Object storage unavailable");
}

/// <summary>Reports whether Microsoft Graph credentials are configured. Unconfigured
/// Graph is Degraded (the app still works; email integration is off).</summary>
public class GraphConfigurationHealthCheck : IHealthCheck
{
    private readonly MicrosoftGraphOptions _options;

    public GraphConfigurationHealthCheck(IOptions<MicrosoftGraphOptions> options)
    {
        _options = options.Value;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        => Task.FromResult(_options.IsConfigured
            ? HealthCheckResult.Healthy("Microsoft Graph configured")
            : HealthCheckResult.Degraded("Microsoft Graph is not configured; email integration disabled"));
}

/// <summary>Degraded when the worker has not written its heartbeat recently.</summary>
public class WorkerHeartbeatHealthCheck : IHealthCheck
{
    public const string HeartbeatSettingKey = "WorkerHeartbeatUtc";

    private readonly SupportDeskDbContext _db;

    public WorkerHeartbeatHealthCheck(SupportDeskDbContext db)
    {
        _db = db;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var raw = await _db.SystemSettings.AsNoTracking()
            .Where(s => s.Key == HeartbeatSettingKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

        if (raw is null || !DateTimeOffset.TryParse(raw, out var heartbeat))
        {
            return HealthCheckResult.Degraded("Worker has not reported a heartbeat yet");
        }

        return DateTimeOffset.UtcNow - heartbeat < TimeSpan.FromMinutes(5)
            ? HealthCheckResult.Healthy($"Worker heartbeat at {heartbeat:O}")
            : HealthCheckResult.Degraded($"Worker heartbeat is stale ({heartbeat:O})");
    }
}
