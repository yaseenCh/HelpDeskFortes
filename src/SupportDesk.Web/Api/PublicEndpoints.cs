using SupportDesk.Application.Services;

namespace SupportDesk.Web.Api;

public static class PublicEndpoints
{
    /// <summary>Customer-facing secure resolve link (from emails) and authorized attachment download.</summary>
    public static void MapPublicEndpoints(this WebApplication app)
    {
        // The secure link from customer emails. Token authorizes exactly one Resolve action.
        app.MapGet("/tickets/resolve", async (string? token, TicketService tickets, CancellationToken ct) =>
        {
            var ok = token is not null && await tickets.ResolveViaTokenAsync(token, ct);
            var html = ok
                ? """
                  <html><head><title>SupportDesk</title></head>
                  <body style="font-family:sans-serif;max-width:600px;margin:60px auto;text-align:center">
                  <h1 style="color:#198754">&#10003; Thank you</h1>
                  <p>Your ticket has been marked as <b>resolved</b>.</p>
                  <p>If anything is still wrong, simply reply to our email and the ticket will be reopened.</p>
                  </body></html>
                  """
                : """
                  <html><head><title>SupportDesk</title></head>
                  <body style="font-family:sans-serif;max-width:600px;margin:60px auto;text-align:center">
                  <h1 style="color:#dc3545">Link no longer valid</h1>
                  <p>This link has expired or was already used. If your issue is solved, no action is needed.
                  Otherwise simply reply to our email.</p>
                  </body></html>
                  """;
            return Results.Content(html, "text/html; charset=utf-8");
        }).AllowAnonymous().RequireRateLimiting("public");

        // Report export (CSV / Excel). Authorized; row caps are enforced by ReportService.
        app.MapGet("/reports/{key}/export", async (
            string key,
            string? format,
            DateTimeOffset? fromUtc,
            DateTimeOffset? toUtc,
            Guid? teamId,
            Guid? consultantId,
            ReportService reports,
            IExcelExporter excel,
            CancellationToken ct) =>
        {
            if (!ReportService.AvailableReports.Any(r => r.Key == key))
            {
                return Results.NotFound();
            }

            var report = await reports.RunAsync(key, new ReportFilter(fromUtc, toUtc, teamId, consultantId), ct);
            var safeName = key.Replace('/', '-');
            return string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase)
                ? Results.File(excel.Export(report),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    $"supportdesk-{safeName}.xlsx")
                : Results.File(ReportService.ToCsv(report), "text/csv", $"supportdesk-{safeName}.csv");
        }).RequireAuthorization();

        // Attachment download (authorized; team-level access enforced by the service).
        app.MapGet("/attachments/{id:guid}", async (Guid id, TicketService tickets, CancellationToken ct) =>
        {
            var (content, fileName, contentType) = await tickets.DownloadAttachmentAsync(id, ct);
            // Force download; never render user-supplied content inline.
            return Results.Stream(content, "application/octet-stream", fileDownloadName: fileName);
        }).RequireAuthorization();
    }
}
