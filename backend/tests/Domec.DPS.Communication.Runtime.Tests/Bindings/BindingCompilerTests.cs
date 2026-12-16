using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Bindings;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Runtime.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Domec.DPS.Communication.Runtime.Tests.Bindings;

public sealed class BindingCompilerTests
{
    private static BindingCompiler CreateCompiler(params IProtocolDriver[] drivers) =>
        new(new ProtocolDriverRegistry(drivers));

    // ---- a 类：Profile 点位/操作缺 Binding（各 2 例） ----

    [Fact]
    public void CompileRejectsMissingPointBinding()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());
        var binding = TestKit.ConveyorFakeBinding(mutate: static (points, _) => points.Remove("Watchdog.LocalHeartbeat"));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("缺少绑定", exception.Message);
        Assert.Contains("Watchdog.LocalHeartbeat", exception.Message);
    }

    [Fact]
    public void CompileRejectsMissingOperationBinding()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());
        var binding = TestKit.RobotFakeBinding(mutate: static (_, operations) => operations.Remove("Command.Reset"));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.RobotId, deviceProfile: GantryRobotProfile.ProfileId), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("缺少绑定", exception.Message);
        Assert.Contains("Command.Reset", exception.Message);
    }

    // ---- b 类：类型不兼容（4 例：Modbus 寄存器数/位区域、OpcUa NodeId、CustomTcp Source） ----

    [Fact]
    public void CompileRejectsModbusRegisterCountMismatchForUInt32Point()
    {
        // 文档 #17 示例：UInt32 点位但 DataType 只占 1 寄存器（UInt16）。
        var compiler = CreateCompiler(new ScriptedDriver("ModbusTcp", ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke));
        var binding = TestKit.ConveyorModbusBinding(mutate: static (points, _) =>
            points["Recipe.BoxLength"] = PointBindingEntry.Modbus(ModbusArea.HoldingRegister, 100, "UInt16"));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId, protocol: "ModbusTcp", bindingProfileId: "Conveyor.V1.ModbusTcp"), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("类型不兼容", exception.Message);
        Assert.Contains("Recipe.BoxLength", exception.Message);
    }

    [Fact]
    public void CompileRejectsModbusBitAreaForNonBoolPoint()
    {
        var compiler = CreateCompiler(new ScriptedDriver("ModbusTcp", ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke));
        var binding = TestKit.ConveyorModbusBinding(mutate: static (points, _) =>
            points["Recipe.BoxLength"] = PointBindingEntry.Modbus(ModbusArea.Coil, 20, "Bool"));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId, protocol: "ModbusTcp", bindingProfileId: "Conveyor.V1.ModbusTcp"), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("类型不兼容", exception.Message);
    }

    [Fact]
    public void CompileRejectsOpcUaPointWithoutNodeId()
    {
        var compiler = CreateCompiler(new ScriptedDriver("OpcUa", ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke));
        var binding = TestKit.ConveyorOpcUaBinding(mutate: static (points, _) =>
            points["Recipe.BoxLength"] = new PointBindingEntry(PointBindingEntry.PointKind, null, null, null, null, null, "ignored"));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId, protocol: "OpcUa", bindingProfileId: "Conveyor.V1.OpcUa"), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("类型不兼容", exception.Message);
        Assert.Contains("NodeId", exception.Message);
    }

    [Fact]
    public void CompileRejectsCustomTcpPointWithoutSource()
    {
        var compiler = CreateCompiler(new ScriptedDriver("CustomTcp", ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke));
        var binding = TestKit.ConveyorCustomTcpBinding(mutate: static (points, _) =>
            points["Recipe.BoxLength"] = new PointBindingEntry(PointBindingEntry.PointKind, null, null, null, null, null, null));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId, protocol: "CustomTcp", bindingProfileId: "Conveyor.V1.CustomTcp"), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("类型不兼容", exception.Message);
        Assert.Contains("Source", exception.Message);
    }

    // ---- c 类：协议能力不足（2 例） ----

    [Fact]
    public void CompileRejectsObservePointWhenCapabilityMissing()
    {
        var driver = new FakeProtocolDriver
        {
            Capabilities = ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Invoke,
        };
        var compiler = CreateCompiler(driver);

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId), TestKit.ConveyorFakeBinding()));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("协议能力不足", exception.Message);
        Assert.Contains("Observe", exception.Message);
    }

    [Fact]
    public void CompileRejectsOperationsWhenInvokeCapabilityMissing()
    {
        var driver = new FakeProtocolDriver
        {
            Capabilities = ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe,
        };
        var compiler = CreateCompiler(driver);

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.RobotId, deviceProfile: GantryRobotProfile.ProfileId), TestKit.RobotFakeBinding()));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("协议能力不足", exception.Message);
        Assert.Contains("Invoke", exception.Message);
    }

    // ---- d 类：Codec 不存在（本期占位校验：Command 非空，2 例） ----

    [Fact]
    public void CompileRejectsCustomTcpOperationWithoutCommand()
    {
        var compiler = CreateCompiler(new ScriptedDriver("CustomTcp", ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke));
        var binding = TestKit.RobotCustomTcpBinding(mutate: static (_, operations) =>
            operations["Command.Reset"] = new OperationBindingEntry(OperationBindingEntry.OperationKind, null, null, null, null));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.RobotId, deviceProfile: GantryRobotProfile.ProfileId, protocol: "CustomTcp", bindingProfileId: "GantryRobot.V1.CustomTcp"), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("Codec 缺失", exception.Message);
        Assert.Contains("Command.Reset", exception.Message);
    }

    [Fact]
    public void CompileRejectsCustomTcpOperationWithWhitespaceCommand()
    {
        var compiler = CreateCompiler(new ScriptedDriver("CustomTcp", ProtocolCapabilities.Read | ProtocolCapabilities.Write | ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke));
        var binding = TestKit.RobotCustomTcpBinding(mutate: static (_, operations) =>
            operations["Command.Reset"] = OperationBindingEntry.CustomTcpCommand("   "));

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.RobotId, deviceProfile: GantryRobotProfile.ProfileId, protocol: "CustomTcp", bindingProfileId: "GantryRobot.V1.CustomTcp"), binding));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("Codec 缺失", exception.Message);
    }

    // ---- 额外引用一致性 ----

    [Fact]
    public void CompileRejectsUnknownProtocolDriver()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());

        var exception = Assert.Throws<DeviceIoException>(
            () => compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId, protocol: "NoSuchProtocol"), TestKit.ConveyorFakeBinding()));

        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    // ---- 编译成功 + 缓存命中 ----

    [Fact]
    public void CompileSucceedsAndFillsDeviceIdFromLedger()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());

        var compiled = compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId), TestKit.ConveyorFakeBinding());

        Assert.Equal(TestKit.ConveyorId, compiled.DeviceId);
        Assert.Equal(FakeProtocolDriver.DriverProtocolId, compiled.ProtocolId);
        Assert.Equal(ConveyorProfile.ProfileId, compiled.DeviceProfileId);
        Assert.Equal(ConveyorProfile.Descriptor.Points.Count, compiled.Points.Count);
        Assert.Equal(ConveyorProfile.Descriptor.Operations.Count, compiled.Operations.Count);
    }

    [Fact]
    public void CompileCachesPerProfileBindingAndRevision()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());

        var first = compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId), TestKit.ConveyorFakeBinding());
        var second = compiler.Compile(TestKit.LedgerEntry(TestKit.ConveyorId), TestKit.ConveyorFakeBinding());

        Assert.Same(first, second);

        // 不同 Revision 视为不同资产版本（文档 #44），重新编译。
        var newer = compiler.Compile(
            TestKit.LedgerEntry(TestKit.ConveyorId, revision: 2),
            TestKit.ConveyorFakeBinding());
        Assert.NotSame(first, newer);
    }

    // ---- 批量编译隔离 ----

    [Fact]
    public void CompileAllowsAreaAExclusiveRobotBinding()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());
        var robotEntry = TestKit.LedgerEntry(
            new DeviceId("ROBOT-01"),
            deviceProfile: PalletizerRobotProfile.ProfileId,
            bindingProfileId: "PalletizerRobot.V1.Fake");

        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in PalletizerRobotProfile.Descriptor.Points)
        {
            if (p.Key.Contains(".B.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.X2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.Y2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.Z2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.R2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.X2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.Y2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.Z2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.R2.", StringComparison.Ordinal))
            {
                continue;
            }

            points[p.Key] = new PointBindingEntry("Fake", null, null, null, null, null, "ns=3;s=" + p.Key);
        }

        var binding = new BindingProfile(
            "PalletizerRobot.V1.Fake",
            "Fake",
            points,
            new Dictionary<string, OperationBindingEntry>());

        var compiled = compiler.Compile(robotEntry, binding);
        Assert.NotNull(compiled);
        Assert.Equal(275, compiled.Points.Count);
        Assert.Equal(new DeviceId("ROBOT-01"), compiled.DeviceId);
    }

    [Fact]
    public void CompileRejectsMissingPointInExclusiveArea()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());
        var robotEntry = TestKit.LedgerEntry(
            new DeviceId("ROBOT-01"),
            deviceProfile: PalletizerRobotProfile.ProfileId,
            bindingProfileId: "PalletizerRobot.V1.Fake");

        var points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal);
        foreach (var p in PalletizerRobotProfile.Descriptor.Points)
        {
            if (p.Key.Contains(".B.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.X2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.Y2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.Z2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Param.R2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.X2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.Y2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.Z2.", StringComparison.Ordinal) ||
                p.Key.StartsWith("Manual.R2.", StringComparison.Ordinal))
            {
                continue;
            }

            // 故意漏掉 A 区的关键点位 Task.A.Request
            if (p.Key == "Task.A.Request")
            {
                continue;
            }

            points[p.Key] = new PointBindingEntry("Fake", null, null, null, null, null, "ns=3;s=" + p.Key);
        }

        var binding = new BindingProfile(
            "PalletizerRobot.V1.Fake",
            "Fake",
            points,
            new Dictionary<string, OperationBindingEntry>());

        var exception = Assert.Throws<DeviceIoException>(() => compiler.Compile(robotEntry, binding));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("缺少绑定", exception.Message);
        Assert.Contains("Task.A.Request", exception.Message);
    }

    [Fact]
    public void CompileBatchIsolatesPerDeviceFailures()
    {
        var compiler = CreateCompiler(new FakeProtocolDriver());
        var goodEntry = TestKit.LedgerEntry(TestKit.ConveyorId);
        var badEntry = TestKit.LedgerEntry(TestKit.SecondConveyorId, bindingProfileId: "Conveyor.V1.Broken");

        var results = compiler.CompileBatch(
        [
            (goodEntry, TestKit.ConveyorFakeBinding()),
            (badEntry, TestKit.ConveyorFakeBinding(mutate: static (points, _) => points.Remove("Recipe.BoxLength")) with { ProfileId = "Conveyor.V1.Broken" }),
        ]);

        Assert.Equal(2, results.Count);
        var good = Assert.Single(results, result => result.DeviceId.Equals(TestKit.ConveyorId));
        Assert.True(good.Success);
        var bad = Assert.Single(results, result => result.DeviceId.Equals(TestKit.SecondConveyorId));
        Assert.False(bad.Success);
        Assert.Contains(bad.Errors, error => error.Contains("缺少绑定"));
    }

    private sealed class ScriptedDriver(string protocolId, ProtocolCapabilities capabilities) : IProtocolDriver
    {
        public string ProtocolId { get; } = protocolId;

        public ProtocolCapabilities Capabilities { get; } = capabilities;

        public CompiledDeviceBindings Compile(BindingProfile profile, DeviceProfileDescriptor deviceProfile) =>
            new FakeProtocolDriver().Compile(profile, deviceProfile) with { ProtocolId = ProtocolId };

        public ValueTask<IProtocolConnection> ConnectAsync(
            ProtocolConnectionOptions options,
            CancellationToken cancellationToken) => throw new NotSupportedException("ScriptedDriver 仅用于编译校验测试");
    }
}
