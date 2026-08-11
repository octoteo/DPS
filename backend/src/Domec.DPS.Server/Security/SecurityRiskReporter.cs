using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Server.Security;

internal sealed partial class SecurityRiskReporter(
    IOptions<SecurityTransportOptions> options,
    ILogger<SecurityRiskReporter> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.TransportMode == TransportMode.HttpLan)
        {
            LogLanHttpDeviation(logger);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        2101,
        LogLevel.Warning,
        "SEC-RISK-001 active: LAN HTTP exposes credentials, cookies, and commands to on-path interception. HTTPS security P0 is not satisfied.")]
    private static partial void LogLanHttpDeviation(ILogger logger);
}
