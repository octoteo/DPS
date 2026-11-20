using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Devices;

namespace Domec.DPS.Server.Security;

internal abstract class DeviceControlGateEvidenceProviderBase : ICommandTargetGateEvidenceProvider
{
    protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public abstract string CommandType { get; }

    public abstract ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken);

    protected static CommandTargetGateEvidence Deny(string code, string reason, string? hint = null) => new(
        GoodFreshDeviceEvidence: false,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: hint ?? "检查设备状态与操作参数后重试。");

    protected static T? Parse<T>(string payloadJson, out CommandTargetGateEvidence? failure)
    {
        try
        {
            failure = null;
            return JsonSerializer.Deserialize<T>(payloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            failure = Deny("InvalidDevicePayload", exception.Message);
            return default;
        }
    }
}

internal sealed class DeviceStartJogGateEvidenceProvider : DeviceControlGateEvidenceProviderBase
{
    private static readonly HashSet<string> ValidAxes = new(StringComparer.OrdinalIgnoreCase)
    {
        "X1", "Y1", "Z1", "R1", "X2", "Y2", "Z2", "R2",
        "X", "Y", "Z", "R",
        "X+", "X-", "X−", "Y+", "Y-", "Y−", "Z+", "Z-", "Z−", "R+", "R-", "R−"
    };

    public override string CommandType => CommandTypes.DeviceStartJog;

    public override ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<DeviceStartJogPayload>(request.PayloadJson, out var failure);
        if (failure is not null) return ValueTask.FromResult(failure);
        if (payload is null)
        {
            return ValueTask.FromResult(Deny("InvalidDevicePayload", "点动参数不能为空。"));
        }

        if (!string.IsNullOrWhiteSpace(payload.Axis) && !ValidAxes.Contains(payload.Axis.Trim()))
        {
            return ValueTask.FromResult(Deny("InvalidAxis", $"轴名称 '{payload.Axis}' 无效。"));
        }

        if (payload.SpeedPercent is < 1m or > 100m)
        {
            return ValueTask.FromResult(Deny("InvalidSpeedPercent", "点动速度百分比必须在 1..100 之间。"));
        }

        if (payload.IsStepJog && payload.StepDistanceMm is < 0m or > 500m)
        {
            return ValueTask.FromResult(Deny("InvalidStepDistance", "寸动步进距离超出安全范围 (0..500mm)。"));
        }

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}

internal sealed class DeviceHomeGateEvidenceProvider : DeviceControlGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.DeviceHome;

    public override ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<DeviceHomePayload>(request.PayloadJson, out var failure);
        if (failure is not null) return ValueTask.FromResult(failure);
        if (payload is null)
        {
            return ValueTask.FromResult(Deny("InvalidDevicePayload", "回原点参数不能为空。"));
        }

        if (payload.SafeHeightZ is < 0m or > 5000m)
        {
            return ValueTask.FromResult(Deny("InvalidSafeHeight", "安全提升高度必须在 0..5000mm 之间。"));
        }

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}

internal sealed class DeviceParkGateEvidenceProvider : DeviceControlGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.DevicePark;

    public override ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<DeviceParkPayload>(request.PayloadJson, out var failure);
        if (failure is not null) return ValueTask.FromResult(failure);
        if (payload is null)
        {
            return ValueTask.FromResult(Deny("InvalidDevicePayload", "回待料位参数不能为空。"));
        }

        if (payload.SafeHeightZ is < 0m or > 5000m)
        {
            return ValueTask.FromResult(Deny("InvalidSafeHeight", "安全提升高度必须在 0..5000mm 之间。"));
        }

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}

internal sealed class DeviceSetSuctionGateEvidenceProvider : DeviceControlGateEvidenceProviderBase
{
    private static readonly HashSet<string> ValidActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Vacuum", "Blow", "Release", "Off"
    };

    public override string CommandType => CommandTypes.DeviceSetSuction;

    public override ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<DeviceSetSuctionPayload>(request.PayloadJson, out var failure);
        if (failure is not null) return ValueTask.FromResult(failure);
        if (payload is null)
        {
            return ValueTask.FromResult(Deny("InvalidDevicePayload", "吸盘控制参数不能为空。"));
        }

        if (payload.SuctionCups is < 1 or > 7)
        {
            return ValueTask.FromResult(Deny("InvalidSuctionCups", "吸盘编号或组态掩码必须在 1..7 之间。"));
        }

        if (!ValidActions.Contains(payload.Action.Trim()))
        {
            return ValueTask.FromResult(Deny("InvalidSuctionAction", $"吸盘动作 '{payload.Action}' 无效，必须为 Vacuum、Blow、Release 或 Off。"));
        }

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}

internal sealed class DeviceManualPositionGateEvidenceProvider : DeviceControlGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.DeviceManualPosition;

    public override ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<DeviceManualPositionPayload>(request.PayloadJson, out var failure);
        if (failure is not null) return ValueTask.FromResult(failure);
        if (payload is null)
        {
            return ValueTask.FromResult(Deny("InvalidDevicePayload", "手动绝对定位参数不能为空。"));
        }

        if (payload.TargetX is < -10000m or > 10000m ||
            payload.TargetY is < -10000m or > 10000m ||
            payload.TargetZ is < 0m or > 10000m)
        {
            return ValueTask.FromResult(Deny("CoordinateOutOfRange", "目标位置 X/Y 必须在 -10000..10000mm，Z 必须在 0..10000mm。"));
        }

        if (payload.TargetR is < -360m or > 360m)
        {
            return ValueTask.FromResult(Deny("RotationOutOfRange", "目标旋转角度 R 必须在 -360..360° 之间。"));
        }

        if (payload.SpeedPercent is < 1m or > 100m)
        {
            return ValueTask.FromResult(Deny("InvalidSpeedPercent", "定位速度百分比必须在 1..100 之间。"));
        }

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}

internal sealed class DeviceCalibrateGateEvidenceProvider : DeviceControlGateEvidenceProviderBase
{
    private static readonly HashSet<string> ValidStations =
        Enumerable.Range(1, 10).Select(i => $"A1{i:D2}")
            .Concat(Enumerable.Range(1, 10).Select(i => $"B1{i:D2}"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public override string CommandType => CommandTypes.DeviceCalibrate;

    public override ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<DeviceCalibratePayload>(request.PayloadJson, out var failure);
        if (failure is not null) return ValueTask.FromResult(failure);
        if (payload is null)
        {
            return ValueTask.FromResult(Deny("InvalidDevicePayload", "标定示教参数不能为空。"));
        }

        if (!string.IsNullOrWhiteSpace(payload.TargetStationId) && !ValidStations.Contains(payload.TargetStationId.Trim()))
        {
            return ValueTask.FromResult(Deny("InvalidStationId", $"工位编号 '{payload.TargetStationId}' 无效。"));
        }

        if (payload.TaughtX is not null && (payload.TaughtX < -10000m || payload.TaughtX > 10000m))
        {
            return ValueTask.FromResult(Deny("CoordinateOutOfRange", "示教 X 坐标超出安全范围。"));
        }

        if (payload.TaughtY is not null && (payload.TaughtY < -10000m || payload.TaughtY > 10000m))
        {
            return ValueTask.FromResult(Deny("CoordinateOutOfRange", "示教 Y 坐标超出安全范围。"));
        }

        if (payload.TaughtZ is not null && (payload.TaughtZ < 0m || payload.TaughtZ > 10000m))
        {
            return ValueTask.FromResult(Deny("CoordinateOutOfRange", "示教 Z 坐标超出安全范围。"));
        }

        if (payload.TaughtR is not null && (payload.TaughtR < -360m || payload.TaughtR > 360m))
        {
            return ValueTask.FromResult(Deny("RotationOutOfRange", "示教 R 旋转角度超出安全范围。"));
        }

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}

internal sealed class DeviceWritePointGateEvidenceProvider : DeviceControlGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.DeviceWritePoint;

    public override ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<DeviceWritePointPayload>(request.PayloadJson, out var failure);
        if (failure is not null) return ValueTask.FromResult(failure);
        if (payload is null)
        {
            return ValueTask.FromResult(Deny("InvalidDevicePayload", "单点写入参数不能为空。"));
        }

        if (string.IsNullOrWhiteSpace(payload.DeviceId))
        {
            return ValueTask.FromResult(Deny("InvalidDeviceId", "设备编号不能为空。"));
        }

        if (string.IsNullOrWhiteSpace(payload.EffectiveKey))
        {
            return ValueTask.FromResult(Deny("InvalidPointKey", "点位标识不能为空。"));
        }

        return ValueTask.FromResult(CommandTargetGateEvidence.NotRequired);
    }
}
