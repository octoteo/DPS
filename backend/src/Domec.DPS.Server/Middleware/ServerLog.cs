using Microsoft.Extensions.Logging;

namespace Domec.DPS.Server.Middleware;

internal static partial class ServerLog
{
    [LoggerMessage(2001, LogLevel.Error, "Unhandled API exception. CorrelationId={correlationId}")]
    public static partial void UnhandledApiException(
        ILogger logger,
        string correlationId,
        Exception exception);

    [LoggerMessage(2002, LogLevel.Warning, "API request rejected with {code}. CorrelationId={correlationId}")]
    public static partial void ApiRequestRejected(
        ILogger logger,
        string code,
        string correlationId,
        Exception exception);
}
