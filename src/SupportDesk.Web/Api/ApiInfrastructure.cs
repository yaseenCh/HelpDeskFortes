using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using SupportDesk.Application.Common;
using SupportDesk.Domain.Common;

namespace SupportDesk.Web.Api;

public sealed record ApiError(string? Field, string Message);

public sealed record ApiResponse<T>(bool Success, T? Data, IReadOnlyList<ApiError> Errors, string? TraceId)
{
    public static ApiResponse<T> Ok(T data) => new(true, data, [], Activity.Current?.TraceId.ToString());

    public static ApiResponse<T> Fail(string message, string? field = null)
        => new(false, default, [new ApiError(field, message)], Activity.Current?.TraceId.ToString());
}

/// <summary>Maps application/domain exceptions to consistent HTTP responses for /api routes,
/// and to the error page elsewhere. Stack traces are never exposed.</summary>
public static class ErrorHandling
{
    public static void UseSupportDeskExceptionHandling(this WebApplication app)
    {
        app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
        {
            var feature = context.Features.Get<IExceptionHandlerFeature>();
            var exception = feature?.Error;
            var traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

            var (status, message) = exception switch
            {
                NotFoundException nf => (StatusCodes.Status404NotFound, nf.Message),
                ForbiddenException fb => (StatusCodes.Status403Forbidden, fb.Message),
                ConcurrencyConflictException cc => (StatusCodes.Status409Conflict, cc.Message),
                InvalidStatusTransitionException st => (StatusCodes.Status422UnprocessableEntity, st.Message),
                DomainException de => (StatusCodes.Status422UnprocessableEntity, de.Message),
                BadHttpRequestException br => (StatusCodes.Status400BadRequest, br.Message),
                _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred."),
            };

            context.Response.StatusCode = status;
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                await context.Response.WriteAsJsonAsync(new ApiResponse<object>(
                    false, null, [new ApiError(null, message)], traceId));
            }
            else
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync(
                    $"<html><body style=\"font-family:sans-serif\"><h1>Error {status}</h1><p>{System.Net.WebUtility.HtmlEncode(message)}</p><p>Trace: {traceId}</p><a href=\"/\">Back to SupportDesk</a></body></html>");
            }
        }));
    }
}
