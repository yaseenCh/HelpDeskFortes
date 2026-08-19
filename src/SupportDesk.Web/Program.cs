using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Components.Server.Circuits;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SupportDesk.Application;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Infrastructure;
using SupportDesk.Infrastructure.Persistence;
using SupportDesk.Web.Api;
using SupportDesk.Web.Auth;
using SupportDesk.Web.Components;
using SupportDesk.Web.Health;

var builder = WebApplication.CreateBuilder(args);

// ----- Application + Infrastructure
builder.Services.AddSupportDeskApplication();
builder.Services.AddSupportDeskInfrastructure(builder.Configuration, builder.Environment.IsDevelopment());

// ----- UI
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();

// ----- Identity of the caller for application services (SSR, APIs and circuits)
builder.Services.AddScoped<CurrentUserContext>();
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUserContext>());
builder.Services.AddScoped<CircuitHandler, UserCircuitHandler>();

// ----- AuthN/AuthZ
var authOptions = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
var developmentAuth = string.Equals(authOptions.Mode, "Development", StringComparison.OrdinalIgnoreCase);
builder.AddSupportDeskAuthentication();

// ----- Health checks
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgresql", tags: ["ready"])
    .AddCheck<StorageHealthCheck>("storage", tags: ["ready"])
    .AddCheck<GraphConfigurationHealthCheck>("microsoft-graph", tags: ["ready"])
    .AddCheck<WorkerHeartbeatHealthCheck>("worker", tags: ["ready"]);

// ----- Rate limiting
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("api", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("webhook", context => RateLimitPartition.GetFixedWindowLimiter(
        "webhook",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("public", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

// ----- OpenTelemetry (export via OTLP when OTEL_EXPORTER_OTLP_ENDPOINT is configured)
var otel = builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("SupportDesk.Web"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation(o => o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health"))
        .AddHttpClientInstrumentation()
        .AddSource("SupportDesk"))
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation());
if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    otel.UseOtlpExporter();
}

builder.Services.AddAntiforgery();

var app = builder.Build();

// ----- Database migration + seed
using (var scope = app.Services.CreateScope())
{
    var dbOptions = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseOptions>>().Value;
    var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
    await initializer.InitializeAsync(dbOptions.ApplyMigrationsAtStartup, app.Environment.IsDevelopment());
}

// ----- Pipeline
app.UseSupportDeskExceptionHandling();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Security headers on every response.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    // 'unsafe-inline' styles are required by sanitized email HTML; scripts stay restricted.
    headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// ----- Endpoints
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = _ => false,
}).AllowAnonymous();
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
}).AllowAnonymous();

app.MapSupportDeskApi();
app.MapGraphWebhook();
app.MapPublicEndpoints();
app.MapAuthEndpoints(authOptions.Mode);
if (developmentAuth && app.Environment.IsDevelopment())
{
    app.MapDevAuthEndpoints();
}

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

/// <summary>Exposed for WebApplicationFactory-based tests.</summary>
public partial class Program
{
}
