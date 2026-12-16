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
                ?? throw new DomainRuleException(
                    "InvalidCalibrationPayload",
                    "标定提交数据格式无效或缺失，请检查输入参数后重新提交。");

            var now = timeProvider.GetUtcNow();
            var targetId = payload.TargetId.Trim().ToUpperInvariant();

            PalletStationCalibration? current = payload.TargetType == CalibrationTargetType.PalletStation
                ? await repository.GetByStationAsync(targetId, cancellationToken).ConfigureAwait(false)
                : await repository.GetPickBaselineAsync(targetId, cancellationToken).ConfigureAwait(false);

            if (current is null)
            {
                throw new DomainRuleException(
                    "CalibrationTargetNotFound",
                    $"未找到标定目标「{targetId}」，请确认系统已完成基础数据初始化或刷新页面后重试。");
            }

            if (command.ExpectedVersion != current.Version)
            {
                throw new DomainRuleException(
                    "CalibrationVersionConflict",
                    $"标定目标「{targetId}」的数据已被其他操作员或后台任务更新，请刷新标定台获取最新坐标后重新提交。");
            }

            // 更新实体坐标与审计信息（R 轴经运动学就近归一化）
            if (payload.TargetType == CalibrationTargetType.PickBaseline &&
                payload.FrameKind is PickFrameKind.LocatingFaces)
            {
                // 抓取位按定位面语义确认：写入三面交点、箱内方向与入口姿态
                current.ConfirmLocatingFaces(
                    new PickBaseline(
                        payload.X,
                        payload.Y,
                        payload.Z,
                        payload.R,
                        payload.FrameKind!.Value,
                        payload.InwardUDeg,
                        payload.InwardVDeg,
                        payload.ApproachRDeg,
                        payload.EntrySwapLengthWidth ?? false),
                    command.ActorUserId,
                    now,
                    payload.Notes);
            }
            else
            {
                current.UpdateCoordinates(payload.X, payload.Y, payload.Z, payload.R, command.ActorUserId, now, payload.Notes);
            }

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
