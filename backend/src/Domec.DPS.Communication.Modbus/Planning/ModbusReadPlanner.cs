using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Modbus.Mbap;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Modbus.Planning;

/// <summary>
/// 扫描组：一次多寄存器/多线圈读请求覆盖的连续区间（文档 #25.1）。
/// Quantity 对寄存器区为寄存器数，对位区为位数。
/// </summary>
internal sealed record ModbusScanGroup(
    byte UnitId,
    ModbusArea Area,
    ushort StartAddress,
    ushort Quantity,
    IReadOnlyList<CompiledPointBinding> Points);

/// <summary>
/// Modbus 读计划器（文档 #25.1，Driver 内部优化，Application 不感知）：
/// 将 Observe 点集按 UnitId + Area 分组、地址排序后，把连续或间隙 ≤ 阈值的点合并为
/// 一条多寄存器/多线圈读请求；单请求数量不超过协议上限（125 寄存器 / 2000 位）。
/// </summary>
internal static class ModbusReadPlanner
{
    /// <summary>合并间隙阈值默认值（相邻区间间隔 ≤ 该寄存器/位数量则合并）。</summary>
    public const int DefaultMergeGap = 4;

    /// <summary>
    /// 构建扫描计划。输入应为 Observe=true 的绑定集合（由 Runtime 按 DeviceAccess.ReadObserve 过滤）。
    /// 非 Modbus Tag 视为装配错误，抛 <see cref="DeviceIoException"/>（ConfigurationError）。
    /// </summary>
    public static IReadOnlyList<ModbusScanGroup> BuildPlan(
        IReadOnlyCollection<CompiledPointBinding> bindings,
        byte unitId,
        int mergeGap = DefaultMergeGap)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        if (mergeGap < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mergeGap), $"合并间隙阈值不能为负：{mergeGap}");
        }

        var groups = new List<ModbusScanGroup>();
        foreach (var areaGroup in bindings
                     .Select(static binding => (Binding: binding, Tag: ResolveTag(binding)))
                     .OrderBy(static item => item.Tag.Area, ModbusAreaComparer.Instance)
                     .GroupBy(static item => item.Tag.Area))
        {
            var maxQuantity = GetMaxQuantity(areaGroup.Key);
            GroupBuilder? builder = null;
            foreach (var item in areaGroup.OrderBy(static item => item.Tag.Address))
            {
                var spanEnd = (ushort)(item.Tag.Address + item.SpanLength());
                if (builder is not null &&
                    item.Tag.Address <= builder.End + mergeGap &&
                    spanEnd - builder.Start <= maxQuantity)
                {
                    builder.Add(item.Binding, spanEnd);
                }
                else
                {
                    builder?.Finish(groups);
                    builder = new GroupBuilder(unitId, areaGroup.Key, item.Binding, item.Tag.Address, spanEnd);
                }
            }

            builder?.Finish(groups);
        }

        return groups;
    }

    private static int SpanLength(this in (CompiledPointBinding Binding, ModbusPointTag Tag) item) =>
        item.Tag.IsBitArea ? 1 : item.Tag.RegisterCount;

    private static ushort GetMaxQuantity(ModbusArea area) =>
        area is ModbusArea.Coil or ModbusArea.DiscreteInput
            ? ModbusFunctionCode.MaxReadBitCount
            : ModbusFunctionCode.MaxReadRegisterCount;

    private static ModbusPointTag ResolveTag(CompiledPointBinding binding)
    {
        if (binding.Tag is not ModbusPointTag tag)
        {
            throw new DeviceIoException(
                DeviceIoFaultKind.ConfigurationError,
                $"点位 {binding.PointKey} 的编译 Tag 不是 ModbusPointTag（实际 {binding.Tag?.GetType().Name ?? "null"}），无法进入 Modbus 扫描计划");
        }

        return tag;
    }

    private sealed class GroupBuilder(
        byte unitId,
        ModbusArea area,
        CompiledPointBinding first,
        ushort start,
        ushort firstSpanEnd)
    {
        private readonly List<CompiledPointBinding> _points = [first];

        public ushort Start { get; } = start;

        public ushort End { get; private set; } = firstSpanEnd;

        public void Add(CompiledPointBinding binding, ushort spanEnd)
        {
            if (spanEnd > End)
            {
                End = spanEnd;
            }

            _points.Add(binding);
        }

        public void Finish(List<ModbusScanGroup> groups) =>
            groups.Add(new ModbusScanGroup(
                unitId,
                area,
                Start,
                (ushort)(End - Start),
                _points.ToArray()));
    }

    /// <summary>确定性的区域排序（与 ModbusArea 枚举值一致：Coil/DiscreteInput/HoldingRegister/InputRegister）。</summary>
    private sealed class ModbusAreaComparer : IComparer<ModbusArea>
    {
        public static readonly ModbusAreaComparer Instance = new();

        public int Compare(ModbusArea x, ModbusArea y) => ((int)x).CompareTo((int)y);
    }
}
