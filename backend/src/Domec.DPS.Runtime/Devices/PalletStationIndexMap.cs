using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// A/B 双工区 20 托盘工位与 PLC 1-based 下标 (1..20) 双向映射及物理点位绑定器。
/// 权威契约：A101~A110 映射下标 1~10，B101~B110 映射下标 11~20；下标 0 保留不对应物理工位。
/// </summary>
public static class PalletStationIndexMap
{
    private static readonly Dictionary<string, int> StationToIndex = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A101"] = 1,  ["A102"] = 2,  ["A103"] = 3,  ["A104"] = 4,  ["A105"] = 5,
        ["A106"] = 6,  ["A107"] = 7,  ["A108"] = 8,  ["A109"] = 9,  ["A110"] = 10,
        ["B101"] = 11, ["B102"] = 12, ["B103"] = 13, ["B104"] = 14, ["B105"] = 15,
        ["B106"] = 16, ["B107"] = 17, ["B108"] = 18, ["B109"] = 19, ["B110"] = 20,
    };

    private static readonly string[] IndexToStation =
    [
        string.Empty, // 下标 0 保留
        "A101", "A102", "A103", "A104", "A105", "A106", "A107", "A108", "A109", "A110",
        "B101", "B102", "B103", "B104", "B105", "B106", "B107", "B108", "B109", "B110"
    ];

    public static readonly IReadOnlyList<string> AllStationIds =
    [
        "A101", "A102", "A103", "A104", "A105", "A106", "A107", "A108", "A109", "A110",
        "B101", "B102", "B103", "B104", "B105", "B106", "B107", "B108", "B109", "B110"
    ];

    public static bool TryGetIndex(string? stationId, out int index)
    {
        if (string.IsNullOrWhiteSpace(stationId))
        {
            index = 0;
            return false;
        }

        return StationToIndex.TryGetValue(stationId.Trim(), out index);
    }

    public static int GetIndex(string? stationId)
    {
        if (TryGetIndex(stationId, out var index))
        {
            return index;
        }

        throw new ArgumentOutOfRangeException(
            nameof(stationId),
            $"非法托盘工位编号 '{stationId}'。必须为 A101~A110 或 B101~B110。");
    }

    public static string GetStationId(int index)
    {
        if (IsValidIndex(index))
        {
            return IndexToStation[index];
        }

        throw new ArgumentOutOfRangeException(
            nameof(index),
            $"工位下标 {index} 超出有效范围 (1..20)。");
    }

    public static bool IsValidIndex(int index) => index is >= 1 and <= 20;

    /// <summary>
    /// 获取工位对应的叉车允许进入指示灯（按钮绿灯）点位。
    /// </summary>
    public static DevicePoint<bool> GetButtonGreenLightPoint(string stationId)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        return norm switch
        {
            "A101" => PalletizerRobotProfile.IOAOutput.A101ButtonGreenLight,
            "A102" => PalletizerRobotProfile.IOAOutput.A102ButtonGreenLight,
            "A103" => PalletizerRobotProfile.IOAOutput.A103ButtonGreenLight,
            "A104" => PalletizerRobotProfile.IOAOutput.A104ButtonGreenLight,
            "A105" => PalletizerRobotProfile.IOAOutput.A105ButtonGreenLight,
            "A106" => PalletizerRobotProfile.IOAOutput.A106ButtonGreenLight,
            "A107" => PalletizerRobotProfile.IOAOutput.A107ButtonGreenLight,
            "A108" => PalletizerRobotProfile.IOAOutput.A108ButtonGreenLight,
            "A109" => PalletizerRobotProfile.IOAOutput.A109ButtonGreenLight,
            "A110" => PalletizerRobotProfile.IOAOutput.A110ButtonGreenLight,
            "B101" => PalletizerRobotProfile.IOBOutput.B101ButtonGreenLight,
            "B102" => PalletizerRobotProfile.IOBOutput.B102ButtonGreenLight,
            "B103" => PalletizerRobotProfile.IOBOutput.B103ButtonGreenLight,
            "B104" => PalletizerRobotProfile.IOBOutput.B104ButtonGreenLight,
            "B105" => PalletizerRobotProfile.IOBOutput.B105ButtonGreenLight,
            "B106" => PalletizerRobotProfile.IOBOutput.B106ButtonGreenLight,
            "B107" => PalletizerRobotProfile.IOBOutput.B107ButtonGreenLight,
            "B108" => PalletizerRobotProfile.IOBOutput.B108ButtonGreenLight,
            "B109" => PalletizerRobotProfile.IOBOutput.B109ButtonGreenLight,
            "B110" => PalletizerRobotProfile.IOBOutput.B110ButtonGreenLight,
            _ => throw new ArgumentOutOfRangeException(nameof(stationId), $"未知工位 '{stationId}'。")
        };
    }

    /// <summary>
    /// 获取工位对应的托盘在位感应点位。
    /// </summary>
    public static DevicePoint<bool> GetPalletPresentPoint(string stationId)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        return norm switch
        {
            "A101" => PalletizerRobotProfile.IOAInput.A101PalletPresent,
            "A102" => PalletizerRobotProfile.IOAInput.A102PalletPresent,
            "A103" => PalletizerRobotProfile.IOAInput.A103PalletPresent,
            "A104" => PalletizerRobotProfile.IOAInput.A104PalletPresent,
            "A105" => PalletizerRobotProfile.IOAInput.A105PalletPresent,
            "A106" => PalletizerRobotProfile.IOAInput.A106PalletPresent,
            "A107" => PalletizerRobotProfile.IOAInput.A107PalletPresent,
            "A108" => PalletizerRobotProfile.IOAInput.A108PalletPresent,
            "A109" => PalletizerRobotProfile.IOAInput.A109PalletPresent,
            "A110" => PalletizerRobotProfile.IOAInput.A110PalletPresent,
            "B101" => PalletizerRobotProfile.IOBInput.B101PalletPresent,
            "B102" => PalletizerRobotProfile.IOBInput.B102PalletPresent,
            "B103" => PalletizerRobotProfile.IOBInput.B103PalletPresent,
            "B104" => PalletizerRobotProfile.IOBInput.B104PalletPresent,
            "B105" => PalletizerRobotProfile.IOBInput.B105PalletPresent,
            "B106" => PalletizerRobotProfile.IOBInput.B106PalletPresent,
            "B107" => PalletizerRobotProfile.IOBInput.B107PalletPresent,
            "B108" => PalletizerRobotProfile.IOBInput.B108PalletPresent,
            "B109" => PalletizerRobotProfile.IOBInput.B109PalletPresent,
            "B110" => PalletizerRobotProfile.IOBInput.B110PalletPresent,
            _ => throw new ArgumentOutOfRangeException(nameof(stationId), $"未知工位 '{stationId}'。")
        };
    }

    /// <summary>
    /// 获取工位对应的现场确认按钮点位。
    /// </summary>
    public static DevicePoint<bool> GetConfirmButtonPoint(string stationId)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        return norm switch
        {
            "A101" => PalletizerRobotProfile.IOAInput.A101Confirm,
            "A102" => PalletizerRobotProfile.IOAInput.A102Confirm,
            "A103" => PalletizerRobotProfile.IOAInput.A103Confirm,
            "A104" => PalletizerRobotProfile.IOAInput.A104Confirm,
            "A105" => PalletizerRobotProfile.IOAInput.A105Confirm,
            "A106" => PalletizerRobotProfile.IOAInput.A106Confirm,
            "A107" => PalletizerRobotProfile.IOAInput.A107Confirm,
            "A108" => PalletizerRobotProfile.IOAInput.A108Confirm,
            "A109" => PalletizerRobotProfile.IOAInput.A109Confirm,
            "A110" => PalletizerRobotProfile.IOAInput.A110Confirm,
            "B101" => PalletizerRobotProfile.IOBInput.B101Confirm,
            "B102" => PalletizerRobotProfile.IOBInput.B102Confirm,
            "B103" => PalletizerRobotProfile.IOBInput.B103Confirm,
            "B104" => PalletizerRobotProfile.IOBInput.B104Confirm,
            "B105" => PalletizerRobotProfile.IOBInput.B105Confirm,
            "B106" => PalletizerRobotProfile.IOBInput.B106Confirm,
            "B107" => PalletizerRobotProfile.IOBInput.B107Confirm,
            "B108" => PalletizerRobotProfile.IOBInput.B108Confirm,
            "B109" => PalletizerRobotProfile.IOBInput.B109Confirm,
            "B110" => PalletizerRobotProfile.IOBInput.B110Confirm,
            _ => throw new ArgumentOutOfRangeException(nameof(stationId), $"未知工位 '{stationId}'。")
        };
    }

    /// <summary>
    /// 获取工位对应的清托申请按钮点位。
    /// </summary>
    public static DevicePoint<bool> GetClearPalletPoint(string stationId)
    {
        var norm = stationId.Trim().ToUpperInvariant();
        return norm switch
        {
            "A101" => PalletizerRobotProfile.IOAInput.A101ClearPallet,
            "A102" => PalletizerRobotProfile.IOAInput.A102ClearPallet,
            "A103" => PalletizerRobotProfile.IOAInput.A103ClearPallet,
            "A104" => PalletizerRobotProfile.IOAInput.A104ClearPallet,
            "A105" => PalletizerRobotProfile.IOAInput.A105ClearPallet,
            "A106" => PalletizerRobotProfile.IOAInput.A106ClearPallet,
            "A107" => PalletizerRobotProfile.IOAInput.A107ClearPallet,
            "A108" => PalletizerRobotProfile.IOAInput.A108ClearPallet,
            "A109" => PalletizerRobotProfile.IOAInput.A109ClearPallet,
            "A110" => PalletizerRobotProfile.IOAInput.A110ClearPallet,
            "B101" => PalletizerRobotProfile.IOBInput.B101ClearPallet,
            "B102" => PalletizerRobotProfile.IOBInput.B102ClearPallet,
            "B103" => PalletizerRobotProfile.IOBInput.B103ClearPallet,
            "B104" => PalletizerRobotProfile.IOBInput.B104ClearPallet,
            "B105" => PalletizerRobotProfile.IOBInput.B105ClearPallet,
            "B106" => PalletizerRobotProfile.IOBInput.B106ClearPallet,
            "B107" => PalletizerRobotProfile.IOBInput.B107ClearPallet,
            "B108" => PalletizerRobotProfile.IOBInput.B108ClearPallet,
            "B109" => PalletizerRobotProfile.IOBInput.B109ClearPallet,
            "B110" => PalletizerRobotProfile.IOBInput.B110ClearPallet,
            _ => throw new ArgumentOutOfRangeException(nameof(stationId), $"未知工位 '{stationId}'。")
        };
    }
}
