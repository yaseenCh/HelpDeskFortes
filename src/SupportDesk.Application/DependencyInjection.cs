using Microsoft.Extensions.DependencyInjection;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Services;

namespace SupportDesk.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddSupportDeskApplication(this IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<ITicketClassificationService, RuleBasedTicketClassificationService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<AuditService>();
        services.AddScoped<SecureTokenService>();
        services.AddScoped<TicketAuthorizationService>();
        services.AddScoped<SlaService>();
        services.AddScoped<TicketService>();
        services.AddScoped<EmailIngestionService>();
        services.AddScoped<MailboxSyncService>();
        services.AddScoped<MaintenanceService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ReportService>();
        services.AddScoped<UserProvisioningService>();
        return services;
    }
}
