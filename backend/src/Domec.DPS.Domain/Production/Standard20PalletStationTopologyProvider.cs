namespace Domec.DPS.Domain.Production;

/// <summary>
/// A/B 双工区 20 托盘工位标准拓扑提供器默认实现。
/// </summary>
public sealed class Standard20PalletStationTopologyProvider : IPalletStationTopologyProvider
{
    public static readonly Standard20PalletStationTopologyProvider Instance = new();

    private static readonly Dictionary<string, int> StationToIndex = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A101"] = 1,  ["A102"] = 2,  ["A103"] = 3,  ["A104"] = 4,  ["A105"] = 5,
        ["A106"] = 6,  ["A107"] = 7,  ["A108"] = 8,  ["A109"] = 9,  ["A110"] = 10,
        ["B101"] = 11, ["B102"] = 12, ["B103"] = 13, ["B104"] = 14, ["B105"] = 15,
        ["B106"] = 16, ["B107"] = 17, ["B108"] = 18, ["B109"] = 19, ["B110"] = 20,
    };

    private static readonly string[] IndexToStation =
    [
        string.Empty,
        "A101", "A102", "A103", "A104", "A105", "A106", "A107", "A108", "A109", "A110",
        "B101", "B102", "B103", "B104", "B105", "B106", "B107", "B108", "B109", "B110"
    ];

    private static readonly string[] AllStationIds =
    [
        "A101", "A102", "A103", "A104", "A105", "A106", "A107", "A108", "A109", "A110",
        "B101", "B102", "B103", "B104", "B105", "B106", "B107", "B108", "B109", "B110"
    ];

    public IReadOnlyList<string> GetAllStationIds() => AllStationIds;

    public bool TryGetIndex(string? stationId, out int index)
    {
        if (string.IsNullOrWhiteSpace(stationId))
        {
            index = 0;
            return false;
        }

        return StationToIndex.TryGetValue(stationId.Trim(), out index);
    }

    public int GetIndex(string? stationId)
    {
        if (TryGetIndex(stationId, out var index))
        {
            return index;
        }

        throw new ArgumentOutOfRangeException(
            nameof(stationId),
            $"非法托盘工位编号 '{stationId}'。必须为 A101~A110 或 B101~B110。");
    }

    public string GetStationId(int index)
    {
        if (IsValidIndex(index))
        {
            return IndexToStation[index];
        }

        throw new ArgumentOutOfRangeException(
            nameof(index),
            $"工位下标 {index} 超出有效范围 (1..20)。");
    }

    public bool IsValidIndex(int index) => index is >= 1 and <= 20;
}
