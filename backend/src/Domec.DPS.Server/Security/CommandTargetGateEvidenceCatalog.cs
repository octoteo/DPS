using Domec.DPS.Application.Commands;

namespace Domec.DPS.Server.Security;

internal sealed partial class CommandTargetGateEvidenceCatalog : ICommandTargetGateEvidenceCatalog
{
    private readonly Dictionary<string, ICommandTargetGateEvidenceProvider> _providers;
    private readonly ILogger<CommandTargetGateEvidenceCatalog> _logger;

    public CommandTargetGateEvidenceCatalog(
        IEnumerable<ICommandTargetGateEvidenceProvider> providers,
        ILogger<CommandTargetGateEvidenceCatalog> logger)
    {
        var materialized = providers.ToArray();
        var duplicate = materialized
            .GroupBy(provider => provider.CommandType, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException(
                $"Multiple target gate evidence providers are registered for '{duplicate.Key}'.");
        }

        _providers = materialized.ToDictionary(
            provider => provider.CommandType,
            StringComparer.Ordinal);
        _logger = logger;
    }

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandGatePolicy policy,
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!policy.RequiresGoodFreshDeviceEvidence && !policy.RequiresTargetStateEvidence)
        {
            return CommandTargetGateEvidence.NotRequired;
        }

        if (!_providers.TryGetValue(policy.CommandType, out var provider))
        {
            MissingEvidenceProvider(_logger, policy.CommandType);
            return CommandTargetGateEvidence.Missing;
        }

        try
        {
            return await provider.EvaluateAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            EvidenceProviderFailed(_logger, exception, policy.CommandType);
            return CommandTargetGateEvidence.Missing;
        }
    }

    [LoggerMessage(
        2301,
        LogLevel.Warning,
        "Command {commandType} requires target gate evidence but no provider is registered; request is fail-closed.")]
    private static partial void MissingEvidenceProvider(ILogger logger, string commandType);

    [LoggerMessage(
        2302,
        LogLevel.Error,
        "Target gate evidence provider failed for Command {commandType}; request is fail-closed.")]
    private static partial void EvidenceProviderFailed(
        ILogger logger,
        Exception exception,
        string commandType);
}
