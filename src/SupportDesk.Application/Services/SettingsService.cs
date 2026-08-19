using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Reads/writes runtime system settings. Database values override the
/// configured defaults so admins can change behavior without redeploying.</summary>
public class SettingsService
{
    private readonly IApplicationDbContext _db;
    private readonly TicketOptions _ticketDefaults;
    private readonly SlaOptions _slaDefaults;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;

    public SettingsService(IApplicationDbContext db, IOptions<TicketOptions> ticketDefaults, IOptions<SlaOptions> slaDefaults, IClock clock, ICurrentUser currentUser)
    {
        _db = db;
        _ticketDefaults = ticketDefaults.Value;
        _slaDefaults = slaDefaults.Value;
        _clock = clock;
        _currentUser = currentUser;
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
        => await _db.SystemSettings.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

    public async Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken ct = default)
    {
        var raw = await GetAsync(key, ct);
        return bool.TryParse(raw, out var value) ? value : fallback;
    }

    public async Task<int> GetIntAsync(string key, int fallback, CancellationToken ct = default)
    {
        var raw = await GetAsync(key, ct);
        return int.TryParse(raw, out var value) ? value : fallback;
    }

    public Task<bool> GetReopenClosedOnReplyAsync(CancellationToken ct = default)
        => GetBoolAsync(SystemSettingKeys.ReopenClosedTicketOnCustomerReply, _ticketDefaults.ReopenClosedTicketOnCustomerReply, ct);

    public Task<int> GetAutoCloseResolvedAfterDaysAsync(CancellationToken ct = default)
        => GetIntAsync(SystemSettingKeys.AutoCloseResolvedAfterDays, _ticketDefaults.AutoCloseResolvedAfterDays, ct);

    public Task<bool> GetSendAcknowledgementAsync(CancellationToken ct = default)
        => GetBoolAsync(SystemSettingKeys.SendAutomaticAcknowledgement, _ticketDefaults.SendAutomaticAcknowledgement, ct);

    public Task<bool> GetPauseSlaWhenPendingCustomerAsync(CancellationToken ct = default)
        => GetBoolAsync(SystemSettingKeys.PauseSlaWhenPendingCustomer, _slaDefaults.PauseSlaWhenPendingCustomer, ct);

    public async Task<string> GetTicketPrefixAsync(CancellationToken ct = default)
        => await GetAsync(SystemSettingKeys.TicketPrefix, ct) is { Length: > 0 } value ? value : _ticketDefaults.TicketPrefix;

    public async Task SetAsync(string key, string value, string? description = null, CancellationToken ct = default)
    {
        var existing = await _db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (existing is null)
        {
            _db.SystemSettings.Add(new SystemSetting
            {
                Key = key,
                Value = value,
                Description = description,
                CreatedAtUtc = _clock.UtcNow,
                CreatedBy = _currentUser.AuditName,
            });
        }
        else
        {
            existing.Value = value;
            existing.ModifiedAtUtc = _clock.UtcNow;
            existing.ModifiedBy = _currentUser.AuditName;
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SystemSetting>> ListAsync(CancellationToken ct = default)
        => await _db.SystemSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(ct);
}
