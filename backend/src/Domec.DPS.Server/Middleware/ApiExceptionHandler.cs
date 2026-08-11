using Domec.DPS.Application.Common;
using Domec.DPS.Domain.Common;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Domec.DPS.Server.Middleware;

internal sealed class ApiExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, code, title) = exception switch
        {
            AntiforgeryValidationException =>
                (StatusCodes.Status400BadRequest, "AntiForgeryValidationFailed", "Anti-forgery validation failed"),
            CommandConflictException =>
                (StatusCodes.Status409Conflict, "CommandIdPayloadMismatch", "Command identifier conflict"),
            CommandNotFoundException =>
                (StatusCodes.Status404NotFound, "CommandNotFound", "Command not found"),
            QueueCapacityExceededException =>
                (StatusCodes.Status503ServiceUnavailable, "QueueCapacityExceeded", "Production queue is full"),
            UnsupportedCommandException =>
                (StatusCodes.Status400BadRequest, "UnsupportedCommandType", "Unsupported command type"),
            DomainRuleException domain =>
                (StatusCodes.Status409Conflict, domain.Code, "Domain rule violation"),
            BadHttpRequestException =>
                (StatusCodes.Status400BadRequest, "InvalidRequest", "Invalid request"),
            _ =>
                (StatusCodes.Status500InternalServerError, "InternalServerError", "An unexpected error occurred"),
        };

        if (status >= 500)
        {
            ServerLog.UnhandledApiException(logger, httpContext.TraceIdentifier, exception);
        }
        else
        {
            ServerLog.ApiRequestRejected(logger, code, httpContext.TraceIdentifier, exception);
        }

        httpContext.Response.StatusCode = status;
        var details = new ProblemDetails
        {
            Type = $"https://domec.local/problems/{code}",
            Title = title,
            Status = status,
            Detail = status >= 500 ? "Use the correlationId to inspect server diagnostics." : exception.Message,
        };
        details.Extensions["code"] = code;
        details.Extensions["correlationId"] = httpContext.TraceIdentifier;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = details,
            Exception = exception,
        }).ConfigureAwait(false);
    }
}
