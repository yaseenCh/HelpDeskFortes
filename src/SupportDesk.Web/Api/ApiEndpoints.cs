using Microsoft.AspNetCore.Mvc;
using SupportDesk.Application.Common;
using SupportDesk.Application.Services;
using SupportDesk.Application.Tickets;
using SupportDesk.Domain;

namespace SupportDesk.Web.Api;

/// <summary>JSON API used by integrations and scripting. The Blazor UI calls the
/// application services in-process; both paths share the same authorization.</summary>
public static class ApiEndpoints
{
    public static void MapSupportDeskApi(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().RequireRateLimiting("api");

        api.MapGet("/tickets", async (
            [AsParameters] TicketListQuery query, TicketService tickets, CancellationToken ct) =>
        {
            var result = await tickets.ListAsync(query.ToFilter(), ct);
            return Results.Ok(ApiResponse<PagedResult<TicketListItemDto>>.Ok(result));
        });

        api.MapGet("/tickets/{id:guid}", async (Guid id, TicketService tickets, CancellationToken ct) =>
            Results.Ok(ApiResponse<TicketDetailDto>.Ok(await tickets.GetDetailAsync(id, ct))));

        api.MapPost("/tickets", async ([FromBody] CreateTicketRequest request, TicketService tickets, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Subject))
            {
                return Results.BadRequest(ApiResponse<object>.Fail("Subject is required.", nameof(request.Subject)));
            }

            if (!System.Net.Mail.MailAddress.TryCreate(request.RequesterEmail, out _))
            {
                return Results.BadRequest(ApiResponse<object>.Fail("Requester email is invalid.", nameof(request.RequesterEmail)));
            }

            var ticket = await tickets.CreateManualAsync(request, ct);
            return Results.Created($"/api/tickets/{ticket.Id}", ApiResponse<TicketDetailDto>.Ok(await tickets.GetDetailAsync(ticket.Id, ct)));
        });

        api.MapPost("/tickets/{id:guid}/reply", async (Guid id, [FromBody] ApiReplyRequest request, TicketService tickets, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.HtmlBody))
            {
                return Results.BadRequest(ApiResponse<object>.Fail("Body is required.", nameof(request.HtmlBody)));
            }

            foreach (var address in request.To.Concat(request.Cc))
            {
                if (!System.Net.Mail.MailAddress.TryCreate(address, out _))
                {
                    return Results.BadRequest(ApiResponse<object>.Fail($"Invalid email address '{address}'."));
                }
            }

            var message = await tickets.ReplyAsync(new ReplyRequest
            {
                TicketId = id,
                HtmlBody = request.HtmlBody,
                To = request.To,
                Cc = request.Cc,
                NewStatus = request.NewStatus,
                ExpectedRowVersion = request.ExpectedRowVersion ?? 0,
            }, ct);
            return Results.Ok(ApiResponse<Guid>.Ok(message.Id));
        });

        api.MapPost("/tickets/{id:guid}/notes", async (Guid id, [FromBody] ApiNoteRequest request, TicketService tickets, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.HtmlBody))
            {
                return Results.BadRequest(ApiResponse<object>.Fail("Body is required.", nameof(request.HtmlBody)));
            }

            var note = await tickets.AddInternalNoteAsync(new InternalNoteRequest { TicketId = id, HtmlBody = request.HtmlBody }, ct);
            return Results.Ok(ApiResponse<Guid>.Ok(note.Id));
        });

        api.MapPut("/tickets/{id:guid}/status", async (Guid id, [FromBody] ApiStatusRequest request, TicketService tickets, CancellationToken ct) =>
        {
            await tickets.ChangeStatusAsync(id, request.Status, request.ExpectedRowVersion ?? 0, request.Reason, ct);
            return Results.Ok(ApiResponse<string>.Ok("updated"));
        });

        api.MapPut("/tickets/{id:guid}/assignment", async (Guid id, [FromBody] ApiAssignmentRequest request, TicketService tickets, CancellationToken ct) =>
        {
            await tickets.AssignAsync(id, request.UserId, request.TeamId, request.ExpectedRowVersion ?? 0, ct);
            return Results.Ok(ApiResponse<string>.Ok("updated"));
        });

        api.MapPut("/tickets/{id:guid}/priority", async (Guid id, [FromBody] ApiPriorityRequest request, TicketService tickets, CancellationToken ct) =>
        {
            await tickets.ChangePriorityAsync(id, request.Priority, request.ExpectedRowVersion ?? 0, ct);
            return Results.Ok(ApiResponse<string>.Ok("updated"));
        });

        api.MapGet("/dashboard", async ([AsParameters] DashboardQuery query, DashboardService dashboard, CancellationToken ct) =>
            Results.Ok(ApiResponse<DashboardData>.Ok(await dashboard.GetAsync(query.ToFilter(), ct))));

        api.MapGet("/reports/{key}", async (string key, [AsParameters] ReportQuery query, ReportService reports, CancellationToken ct) =>
        {
            if (!ReportService.AvailableReports.Any(r => r.Key == key))
            {
                return Results.NotFound(ApiResponse<object>.Fail($"Unknown report '{key}'."));
            }

            return Results.Ok(ApiResponse<ReportResult>.Ok(await reports.RunAsync(key, query.ToFilter(), ct)));
        });
    }
}

public sealed class TicketListQuery
{
    public string? View { get; set; }
    public string? Search { get; set; }
    public Guid? TeamId { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public TicketStatus? Status { get; set; }
    public TicketPriority? Priority { get; set; }
    public string? SortBy { get; set; }
    public bool? SortDescending { get; set; }
    public int? Page { get; set; }
    public int? PageSize { get; set; }

    public TicketListFilter ToFilter() => new()
    {
        View = Enum.TryParse<TicketView>(View, ignoreCase: true, out var v) ? v : TicketView.All,
        Search = Search,
        TeamId = TeamId,
        AssignedToUserId = AssignedToUserId,
        Status = Status,
        Priority = Priority,
        SortBy = SortBy ?? "LastActivity",
        SortDescending = SortDescending ?? true,
        Page = Page ?? 1,
        PageSize = PageSize ?? 25,
    };
}

public sealed class DashboardQuery
{
    public DateTimeOffset? FromUtc { get; set; }
    public DateTimeOffset? ToUtc { get; set; }
    public Guid? TeamId { get; set; }
    public Guid? ConsultantId { get; set; }
    public TicketPriority? Priority { get; set; }
    public TicketStatus? Status { get; set; }

    public DashboardFilter ToFilter() => new(FromUtc, ToUtc, TeamId, ConsultantId, Priority, Status);
}

public sealed class ReportQuery
{
    public DateTimeOffset? FromUtc { get; set; }
    public DateTimeOffset? ToUtc { get; set; }
    public Guid? TeamId { get; set; }
    public Guid? ConsultantId { get; set; }

    public ReportFilter ToFilter() => new(FromUtc, ToUtc, TeamId, ConsultantId);
}

public sealed record ApiReplyRequest(
    string HtmlBody,
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    TicketStatus? NewStatus,
    uint? ExpectedRowVersion)
{
    public IReadOnlyList<string> To { get; init; } = To ?? [];
    public IReadOnlyList<string> Cc { get; init; } = Cc ?? [];
}

public sealed record ApiNoteRequest(string HtmlBody);
public sealed record ApiStatusRequest(TicketStatus Status, string? Reason, uint? ExpectedRowVersion);
public sealed record ApiAssignmentRequest(Guid? UserId, Guid? TeamId, uint? ExpectedRowVersion);
public sealed record ApiPriorityRequest(TicketPriority Priority, uint? ExpectedRowVersion);
