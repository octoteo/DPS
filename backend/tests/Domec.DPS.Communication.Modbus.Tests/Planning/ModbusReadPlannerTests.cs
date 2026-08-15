using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Modbus.Planning;
using Domec.DPS.Communication.Runtime.Protocols;

namespace Domec.DPS.Communication.Modbus.Tests.Planning;

public sealed class ModbusReadPlannerTests
{
    private const byte UnitId = 17;

    [Fact]
    public void BuildPlan_ContiguousRegisters_MergeIntoSingleGroup()
    {
        var bindings = new[]
        {
            TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16"),
            TestKit.CompilePoint("Torque", ModbusArea.HoldingRegister, 101, "UInt16"),
            TestKit.CompilePoint("Current", ModbusArea.HoldingRegister, 102, "UInt16"),
            TestKit.CompilePoint("Voltage", ModbusArea.HoldingRegister, 103, "UInt16"),
        };

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        var group = Assert.Single(plan);
        Assert.Equal(UnitId, group.UnitId);
        Assert.Equal(ModbusArea.HoldingRegister, group.Area);
        Assert.Equal((ushort)100, group.StartAddress);
        Assert.Equal((ushort)4, group.Quantity);
        Assert.Equal(4, group.Points.Count);
    }

    [Fact]
    public void BuildPlan_GapWithinThreshold_Merges()
    {
        // 第一个区间 end=101，下一地址 105：gap = 4 ≤ 默认阈值 4 → 合并为 100..105（qty 6）
        var bindings = new[]
        {
            TestKit.CompilePoint("A", ModbusArea.HoldingRegister, 100, "UInt16"),
            TestKit.CompilePoint("B", ModbusArea.HoldingRegister, 105, "UInt16"),
        };

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        var group = Assert.Single(plan);
        Assert.Equal((ushort)100, group.StartAddress);
        Assert.Equal((ushort)6, group.Quantity);
    }

    [Fact]
    public void BuildPlan_GapBeyondThreshold_Splits()
    {
        // gap = 105 - 101 = 4 合并；gap = 5（102 → 107 相对 end=106）拆分：
        // A@100（end 101）、B@105（end 106）、C@111（gap 5 > 4）→ 两组
        var bindings = new[]
        {
            TestKit.CompilePoint("A", ModbusArea.HoldingRegister, 100, "UInt16"),
            TestKit.CompilePoint("B", ModbusArea.HoldingRegister, 105, "UInt16"),
            TestKit.CompilePoint("C", ModbusArea.HoldingRegister, 111, "UInt16"),
        };

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        Assert.Equal(2, plan.Count);
        Assert.Equal((ushort)100, plan[0].StartAddress);
        Assert.Equal((ushort)6, plan[0].Quantity);
        Assert.Equal((ushort)111, plan[1].StartAddress);
        Assert.Equal((ushort)1, plan[1].Quantity);
    }

    [Fact]
    public void BuildPlan_MultiRegisterSpansExtendGroupEnd()
    {
        // UInt32@100（占 100~101）、UInt16@102（gap 0）→ 一组 qty 3
        var bindings = new[]
        {
            TestKit.CompilePoint("Seq", ModbusArea.HoldingRegister, 100, "UInt32"),
            TestKit.CompilePoint("Mode", ModbusArea.HoldingRegister, 102, "UInt16"),
        };

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        var group = Assert.Single(plan);
        Assert.Equal((ushort)100, group.StartAddress);
        Assert.Equal((ushort)3, group.Quantity);
    }

    [Fact]
    public void BuildPlan_MixedAreas_SeparateGroupsInDeterministicOrder()
    {
        var bindings = new[]
        {
            TestKit.CompilePoint("Speed", ModbusArea.HoldingRegister, 100, "UInt16"),
            TestKit.CompilePoint("Ready", ModbusArea.DiscreteInput, 200),
            TestKit.CompilePoint("Run", ModbusArea.Coil, 300),
            TestKit.CompilePoint("Analog", ModbusArea.InputRegister, 400, "UInt16"),
        };

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        Assert.Equal(4, plan.Count);
        Assert.Equal(ModbusArea.Coil, plan[0].Area);
        Assert.Equal(ModbusArea.DiscreteInput, plan[1].Area);
        Assert.Equal(ModbusArea.HoldingRegister, plan[2].Area);
        Assert.Equal(ModbusArea.InputRegister, plan[3].Area);
    }

    [Fact]
    public void BuildPlan_BitAreas_QuantityCountsBits()
    {
        var bindings = new[]
        {
            TestKit.CompilePoint("B0", ModbusArea.Coil, 10),
            TestKit.CompilePoint("B1", ModbusArea.Coil, 11),
            TestKit.CompilePoint("B2", ModbusArea.Coil, 12),
        };

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        var group = Assert.Single(plan);
        Assert.Equal((ushort)10, group.StartAddress);
        Assert.Equal((ushort)3, group.Quantity);
    }

    [Fact]
    public void BuildPlan_RegisterCap125_SplitsOversizedMergedRange()
    {
        // 126 个连续 UInt16 点（0..125）：单组封顶 125 寄存器 → 第一组 0..124，第二组 125
        var bindings = Enumerable.Range(0, 126)
            .Select(address => TestKit.CompilePoint($"P{address}", ModbusArea.HoldingRegister, (ushort)address, "UInt16"))
            .ToArray();

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        Assert.Equal(2, plan.Count);
        Assert.Equal((ushort)0, plan[0].StartAddress);
        Assert.Equal((ushort)125, plan[0].Quantity);
        Assert.Equal((ushort)125, plan[1].StartAddress);
        Assert.Equal((ushort)1, plan[1].Quantity);
    }

    [Fact]
    public void BuildPlan_OverlappingPoints_ShareOneGroup()
    {
        var bindings = new[]
        {
            TestKit.CompilePoint("Raw", ModbusArea.HoldingRegister, 100, "UInt16"),
            TestKit.CompilePoint("Raw2", ModbusArea.HoldingRegister, 100, "UInt16"),
        };

        var plan = ModbusReadPlanner.BuildPlan(bindings, UnitId);

        var group = Assert.Single(plan);
        Assert.Equal((ushort)1, group.Quantity);
        Assert.Equal(2, group.Points.Count);
    }

    [Fact]
    public void BuildPlan_EmptyInput_ReturnsEmptyPlan()
    {
        Assert.Empty(ModbusReadPlanner.BuildPlan([], UnitId));
    }

    [Fact]
    public void BuildPlan_NonModbusTag_ThrowsConfigurationError()
    {
        var binding = new CompiledPointBinding(
            "Foreign",
            new DevicePointDefinition("Foreign", DeviceAccess.ReadObserve, typeof(ushort)),
            new PointBindingEntry(PointBindingEntry.PointKind, null, null, null, null, null, "source"),
            Tag: null);

        var exception = Assert.Throws<DeviceIoException>(
            () => ModbusReadPlanner.BuildPlan([binding], UnitId));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("Foreign", exception.Message);
    }
}
