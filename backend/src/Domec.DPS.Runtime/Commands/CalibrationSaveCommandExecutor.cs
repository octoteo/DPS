using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Calibration;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CalibrationSaveCommandExecutor(
    IPalletStationCalibrationRepository repository,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public string CommandType => CommandTypes.CalibrationSave;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<CalibrationSaveIntent>(command.PayloadJson, JsonOptions)
                ?? throw new DomainRuleException("InvalidCalibrationPayload", "Calibration payload is required.");

            var now = timeProvider.GetUtcNow();
            var targetId = payload.TargetId.Trim().ToUpperInvariant();

            PalletStationCalibration? current = payload.TargetType == CalibrationTargetType.PalletStation
                ? await repository.GetByStationAsync(targetId, cancellationToken).ConfigureAwait(false)
                : await repository.GetPickBaselineAsync(targetId, cancellationToken).ConfigureAwait(false);

            if (current is null)
            {
                throw new DomainRuleException("CalibrationTargetNotFound", $"Calibration target '{targetId}' not found.");
            }

            if (command.ExpectedVersion != current.Version)
            {
                throw new DomainRuleException(
                    "CalibrationVersionConflict",
                    $"Calibration target '{targetId}' version mismatch. Expected {command.ExpectedVersion}, got {current.Version}.");
            }

            // 更新实体坐标与审计信息（R 轴经运动学就近归一化）
            current.UpdateCoordinates(payload.X, payload.Y, payload.Z, payload.R, command.ActorUserId, now, payload.Notes);

            await repository.SaveAsync(current, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
            return CommandExecutionResult.Completed();
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidCalibrationPayload", exception.Message);
        }
        catch (DomainRuleException exception)
        {
            return CommandExecutionResult.Failed(exception.Code, exception.Message);
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
