using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Calibration;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Server.Security;

internal sealed class CalibrationSaveGateEvidenceProvider(
    IPalletStationCalibrationRepository repository) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private static readonly HashSet<string> ValidStations =
        Enumerable.Range(1, 10).Select(i => $"A1{i:D2}")
            .Concat(Enumerable.Range(1, 10).Select(i => $"B1{i:D2}"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public string CommandType => CommandTypes.CalibrationSave;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        CalibrationSaveIntent? payload;
        try
        {
            payload = JsonSerializer.Deserialize<CalibrationSaveIntent>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidCalibrationPayload", exception.Message, "请修正标定数据字段后重新提交。");
        }

        if (payload is null)
        {
            return Deny("InvalidCalibrationPayload", "Calibration payload is required.", "请提供完整的标定内容。");
        }

        var targetId = payload.TargetId?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(targetId))
        {
            return Deny("InvalidTargetId", "TargetId is required.", "请指定标定目标标识。");
        }

        if (payload.TargetType == CalibrationTargetType.PalletStation)
        {
            if (!ValidStations.Contains(targetId))
            {
                return Deny("InvalidStationId", $"StationId '{targetId}' must be A101~A110 or B101~B110.", "请选择有效的托盘工位。");
            }
        }
        else if (payload.TargetType == CalibrationTargetType.PickBaseline)
        {
            if (targetId is not ("A" or "B" or "UPPER" or "LOWER" or "PICK_A" or "PICK_B"))
            {
                return Deny("InvalidPickArea", $"PickPoint Area '{targetId}' must be 'A' or 'B'.", "抓取点区域必须为 A 或 B。");
            }
        }
        else
        {
            return Deny("InvalidTargetType", $"TargetType '{payload.TargetType}' is unsupported.", "标定目标类型不正确。");
        }

        // 物理行程与旋转范围校验
        if (payload.X is < -10000m or > 10000m ||
            payload.Y is < -10000m or > 10000m ||
            payload.Z is < 0m or > 10000m)
        {
            return Deny("CoordinateOutOfRange", "Coordinates X/Y must be within -10000..+10000 mm, Z must be within 0..10000 mm.", "坐标数值超出物理安全包络范围。");
        }

        if (payload.R is < -360m or > 360m)
        {
            return Deny("RotationOutOfRange", "Rotation R must be within -360..+360 deg.", "旋转角度超出安全范围。");
        }

        // 校验目标实体与版本号
        PalletStationCalibration? current = payload.TargetType == CalibrationTargetType.PalletStation
            ? await repository.GetByStationAsync(targetId, cancellationToken).ConfigureAwait(false)
            : await repository.GetPickBaselineAsync(targetId, cancellationToken).ConfigureAwait(false);

        if (current is null)
        {
            return Deny("CalibrationTargetNotFound", $"Calibration target '{targetId}' does not exist.", "目标标定项不存在，请先执行基线初始化。");
        }

        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "expectedVersion is required for Calibration.Save.", "标定数据属于高风险工程参数，提交时必须携带当前版本号。");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny("CalibrationVersionConflict",
                $"Calibration target '{targetId}' expected version {request.ExpectedVersion}, but current is {current.Version}.",
                "标定数据已被其他操作员修改，请刷新界面获取最新值后重试。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason, string hint) =>
        new(true, false, code, reason, hint);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
