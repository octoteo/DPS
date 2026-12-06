using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// A/B 双工区 20 托盘工位与 PLC 1-based 下标 (1..20) 双向映射及物理点位绑定器。
/// 权威契约：A101~A110 映射下标 1~10，B101~B110 映射下标 11~20；下标 0 保留不对应物理工位。
/// </summary>
public static class PalletStationIndexMap
{
    private sealed record PhysicalStation(string Id, DevicePoint<bool> GreenLight, DevicePoint<bool> Presence,
        DevicePoint<bool> ConfirmButton, DevicePoint<bool> ClearButton);

    private static readonly PhysicalStation[] Stations =
    [
        new("A101", PalletizerRobotProfile.IOAOutput.A101ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A101PalletPresent, PalletizerRobotProfile.IOAInput.A101Confirm, PalletizerRobotProfile.IOAInput.A101ClearPallet),
        new("A102", PalletizerRobotProfile.IOAOutput.A102ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A102PalletPresent, PalletizerRobotProfile.IOAInput.A102Confirm, PalletizerRobotProfile.IOAInput.A102ClearPallet),
        new("A103", PalletizerRobotProfile.IOAOutput.A103ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A103PalletPresent, PalletizerRobotProfile.IOAInput.A103Confirm, PalletizerRobotProfile.IOAInput.A103ClearPallet),
        new("A104", PalletizerRobotProfile.IOAOutput.A104ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A104PalletPresent, PalletizerRobotProfile.IOAInput.A104Confirm, PalletizerRobotProfile.IOAInput.A104ClearPallet),
        new("A105", PalletizerRobotProfile.IOAOutput.A105ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A105PalletPresent, PalletizerRobotProfile.IOAInput.A105Confirm, PalletizerRobotProfile.IOAInput.A105ClearPallet),
        new("A106", PalletizerRobotProfile.IOAOutput.A106ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A106PalletPresent, PalletizerRobotProfile.IOAInput.A106Confirm, PalletizerRobotProfile.IOAInput.A106ClearPallet),
        new("A107", PalletizerRobotProfile.IOAOutput.A107ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A107PalletPresent, PalletizerRobotProfile.IOAInput.A107Confirm, PalletizerRobotProfile.IOAInput.A107ClearPallet),
        new("A108", PalletizerRobotProfile.IOAOutput.A108ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A108PalletPresent, PalletizerRobotProfile.IOAInput.A108Confirm, PalletizerRobotProfile.IOAInput.A108ClearPallet),
        new("A109", PalletizerRobotProfile.IOAOutput.A109ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A109PalletPresent, PalletizerRobotProfile.IOAInput.A109Confirm, PalletizerRobotProfile.IOAInput.A109ClearPallet),
        new("A110", PalletizerRobotProfile.IOAOutput.A110ButtonGreenLight,
            PalletizerRobotProfile.IOAInput.A110PalletPresent, PalletizerRobotProfile.IOAInput.A110Confirm, PalletizerRobotProfile.IOAInput.A110ClearPallet),
        new("B101", PalletizerRobotProfile.IOBOutput.B101ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B101PalletPresent, PalletizerRobotProfile.IOBInput.B101Confirm, PalletizerRobotProfile.IOBInput.B101ClearPallet),
        new("B102", PalletizerRobotProfile.IOBOutput.B102ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B102PalletPresent, PalletizerRobotProfile.IOBInput.B102Confirm, PalletizerRobotProfile.IOBInput.B102ClearPallet),
        new("B103", PalletizerRobotProfile.IOBOutput.B103ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B103PalletPresent, PalletizerRobotProfile.IOBInput.B103Confirm, PalletizerRobotProfile.IOBInput.B103ClearPallet),
        new("B104", PalletizerRobotProfile.IOBOutput.B104ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B104PalletPresent, PalletizerRobotProfile.IOBInput.B104Confirm, PalletizerRobotProfile.IOBInput.B104ClearPallet),
        new("B105", PalletizerRobotProfile.IOBOutput.B105ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B105PalletPresent, PalletizerRobotProfile.IOBInput.B105Confirm, PalletizerRobotProfile.IOBInput.B105ClearPallet),
        new("B106", PalletizerRobotProfile.IOBOutput.B106ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B106PalletPresent, PalletizerRobotProfile.IOBInput.B106Confirm, PalletizerRobotProfile.IOBInput.B106ClearPallet),
        new("B107", PalletizerRobotProfile.IOBOutput.B107ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B107PalletPresent, PalletizerRobotProfile.IOBInput.B107Confirm, PalletizerRobotProfile.IOBInput.B107ClearPallet),
        new("B108", PalletizerRobotProfile.IOBOutput.B108ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B108PalletPresent, PalletizerRobotProfile.IOBInput.B108Confirm, PalletizerRobotProfile.IOBInput.B108ClearPallet),
        new("B109", PalletizerRobotProfile.IOBOutput.B109ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B109PalletPresent, PalletizerRobotProfile.IOBInput.B109Confirm, PalletizerRobotProfile.IOBInput.B109ClearPallet),
        new("B110", PalletizerRobotProfile.IOBOutput.B110ButtonGreenLight,
            PalletizerRobotProfile.IOBInput.B110PalletPresent, PalletizerRobotProfile.IOBInput.B110Confirm, PalletizerRobotProfile.IOBInput.B110ClearPallet),
    ];

    public static readonly IReadOnlyList<string> AllStationIds = Stations.Select(station => station.Id).ToArray();

    private static readonly Dictionary<string, int> StationToIndex = AllStationIds
        .Select((id, offset) => (id, Index: offset + 1))
        .ToDictionary(station => station.id, station => station.Index, StringComparer.OrdinalIgnoreCase);

    public static int MatrixLength => Stations.Length + 1;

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
            return Stations[index - 1].Id;
        }

        throw new ArgumentOutOfRangeException(
            nameof(index),
            $"工位下标 {index} 超出有效范围 (1..20)。");
    }

    public static bool IsValidIndex(int index) => index > 0 && index < MatrixLength;

    /// <summary>
    /// 获取工位对应的叉车允许进入指示灯（按钮绿灯）点位。
    /// </summary>
    public static DevicePoint<bool> GetButtonGreenLightPoint(string stationId) =>
        Stations[GetIndex(stationId) - 1].GreenLight;

    /// <summary>
    /// 获取工位对应的托盘在位感应点位。
    /// </summary>
    public static DevicePoint<bool> GetPalletPresentPoint(string stationId) =>
        Stations[GetIndex(stationId) - 1].Presence;

    /// <summary>
    /// 获取工位对应的现场确认按钮点位。
    /// </summary>
    public static DevicePoint<bool> GetConfirmButtonPoint(string stationId) =>
        Stations[GetIndex(stationId) - 1].ConfirmButton;

    /// <summary>
    /// 获取工位对应的清托申请按钮点位。
    /// </summary>
    public static DevicePoint<bool> GetClearPalletPoint(string stationId) =>
        Stations[GetIndex(stationId) - 1].ClearButton;
}
