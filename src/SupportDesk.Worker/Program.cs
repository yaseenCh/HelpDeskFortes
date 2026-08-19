using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SupportDesk.Application;
using SupportDesk.Application.Abstractions;
using SupportDesk.Infrastructure;
using SupportDesk.Worker.Services;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSupportDeskApplication();
builder.Services.AddSupportDeskInfrastructure(builder.Configuration, builder.Environment.IsDevelopment());

// Background processing acts as the system identity.
builder.Services.AddScoped<ICurrentUser, SystemUser>();

var otel = builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("SupportDesk.Worker"))
    .WithTracing(tracing => tracing
        .AddHttpClientInstrumentation()
        .AddSource("SupportDesk"));
if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    otel.UseOtlpExporter();
}

builder.Services.AddHostedService<MigrationHostedService>();
builder.Services.AddHostedService<EmailPollingService>();
builder.Services.AddHostedService<JobProcessorService>();
builder.Services.AddHostedService<SubscriptionRenewalService>();
builder.Services.AddHostedService<SlaMonitorService>();
builder.Services.AddHostedService<MaintenanceHostedService>();

var host = builder.Build();
host.Run();
