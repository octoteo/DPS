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

        // 物理行程与旋转范围校验（复用 Domain 统一安全包络常量）
        if (payload.X is < PalletStationCalibration.MinXYMm or > PalletStationCalibration.MaxXYMm ||
            payload.Y is < PalletStationCalibration.MinXYMm or > PalletStationCalibration.MaxXYMm ||
            payload.Z is < PalletStationCalibration.MinZMm or > PalletStationCalibration.MaxZMm)
        {
            return Deny(
                "CoordinateOutOfRange",
                $"标定坐标超出物理安全包络范围：X/Y 须在 {PalletStationCalibration.MinXYMm}~{PalletStationCalibration.MaxXYMm} mm 之间，Z 须在 {PalletStationCalibration.MinZMm}~{PalletStationCalibration.MaxZMm} mm 之间。",
                "请检查并修正超出安全包络的坐标值后重新提交。");
        }

        if (payload.R is < PalletStationCalibration.MinRDeg or > PalletStationCalibration.MaxRDeg)
        {
            return Deny(
                "RotationOutOfRange",
                $"旋转角度 R 超出安全范围（{PalletStationCalibration.MinRDeg}°~{PalletStationCalibration.MaxRDeg}°）。",
                "请将旋转角度调整至安全范围内后重试。");
        }

        // 校验目标实体与版本号
        PalletStationCalibration? current = payload.TargetType == CalibrationTargetType.PalletStation
            ? await repository.GetByStationAsync(targetId, cancellationToken).ConfigureAwait(false)
            : await repository.GetPickBaselineAsync(targetId, cancellationToken).ConfigureAwait(false);

        if (current is null)
        {
            return Deny("CalibrationTargetNotFound", $"未找到标定目标「{targetId}」。", "目标标定项不存在，请先执行基线初始化或刷新页面。");
        }

        if (request.ExpectedVersion is null)
        {
            return Deny("ExpectedVersionRequired", "提交标定保存必须携带当前数据版本号。", "标定数据属于高风险工程参数，请刷新页面获取最新数据后重新提交。");
        }

        if (current.Version != request.ExpectedVersion.Value)
        {
            return Deny("CalibrationVersionConflict",
                $"标定目标「{targetId}」的数据已被其他操作员更新。",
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
