using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa.Tests;

/// <summary>
/// OpcUaDriver.Compile 单测（无网络，文档 #16/#17）：NodeId 预解析、非法 NodeId 拒绝、
/// 操作绑定（Method / 写策略）、类型矩阵预绑定。
/// </summary>
public sealed class OpcUaDriverCompileTests
{
    private static readonly DeviceProfileDescriptor Profile = new(
        "TestDevice.V1",
        "V1",
        [
            new DevicePointDefinition("Status.Ready", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Request.Seq", DeviceAccess.ReadWrite, typeof(uint)),
            new DevicePointDefinition("Position.X", DeviceAccess.ReadObserve, typeof(double)),
        ],
        [
            new DeviceOperationDefinition("Command.Reset", typeof(Unit), typeof(Unit)),
        ]);

    private readonly OpcUaDriver _driver = new(
        Microsoft.Extensions.Options.Options.Create(new OpcUaDriverOptions()),
        NullLoggerFactory);

    private static Microsoft.Extensions.Logging.ILoggerFactory NullLoggerFactory =>
        Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;

    [Fact]
    public void Compile_OverridesBuiltInType_WhenConfiguredDataTypeProvided()
    {
        var binding = new BindingProfile(
            "TestDevice.V1.OpcUa",
            "OpcUa",
            new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
            {
                ["Request.Seq"] = new(PointBindingEntry.PointKind, "ns=2;s=Device.Seq", null, null, "Int16", null, null),
            },
            new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal));

        var compiled = _driver.Compile(binding, Profile);
        var tag = Assert.IsType<OpcUaPointTag>(compiled.Points["Request.Seq"].Tag);
        Assert.Equal(BuiltInType.Int16, tag.ExpectedBuiltInType);
    }

    [Fact]
    public void DriverDeclaresProtocolIdAndCapabilities()
    {
        Assert.Equal("OpcUa", _driver.ProtocolId);
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.Read));
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.Write));
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.Observe));
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.Invoke));
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.SourceTimestamp));
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.Quality));
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.NativeSubscription));
        Assert.True(_driver.Capabilities.HasFlag(ProtocolCapabilities.NativeMethod));
    }

    [Fact]
    public void CompileParsesNodeIdsAndPrebindsBuiltInTypes()
    {
        var compiled = _driver.Compile(ValidProfile(), Profile);

        Assert.Equal("OpcUa", compiled.ProtocolId);
        Assert.Equal("TestDevice.V1", compiled.DeviceProfileId);

        var ready = Assert.IsType<OpcUaPointTag>(compiled.Points["Status.Ready"].Tag);
        Assert.Equal(2u, ready.NodeId.NamespaceIndex);
        Assert.Equal("Device.Status.Ready", Assert.IsType<string>(ready.NodeId.Identifier));
        Assert.Equal(BuiltInType.Boolean, ready.ExpectedBuiltInType);

        var seq = Assert.IsType<OpcUaPointTag>(compiled.Points["Request.Seq"].Tag);
        Assert.Equal(BuiltInType.UInt32, seq.ExpectedBuiltInType);
        Assert.Equal(3001u, Assert.IsType<uint>(seq.NodeId.Identifier));

        var position = Assert.IsType<OpcUaPointTag>(compiled.Points["Position.X"].Tag);
        Assert.Equal(BuiltInType.Double, position.ExpectedBuiltInType);
    }

    [Fact]
    public void CompileParsesMethodOperationAndWriteStrategy()
    {
        var compiled = _driver.Compile(ValidProfile(), Profile);

        var reset = Assert.IsType<OpcUaOperationTag>(compiled.Operations["Command.Reset"].Tag);
        Assert.True(reset.IsMethodCall);
        Assert.NotNull(reset.MethodNodeId);

        var strategyProfile = ValidProfile() with
        {
            Operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
            {
                ["Command.Reset"] = OperationBindingEntry.OpcUaWriteStrategy("ns=2;s=Device.Request.Seq,ns=2;s=Device.Request.Seq2"),
            },
        };
        var strategyCompiled = _driver.Compile(strategyProfile, Profile);
        var strategy = Assert.IsType<OpcUaOperationTag>(strategyCompiled.Operations["Command.Reset"].Tag);
        Assert.False(strategy.IsMethodCall);
        Assert.Equal(2, strategy.WriteStrategyNodeIds.Count);
        Assert.All(strategy.WriteStrategyNodeIds, nodeId => Assert.Equal(2u, nodeId.NamespaceIndex));
    }

    [Theory]
    [InlineData("ns=abc;s=Device.Status.Ready")] // 命名空间索引非数字
    [InlineData("ns=2;i=not-a-number")] // 数字标识符非法
    [InlineData("ns=2;g=not-a-guid")] // GUID 标识符非法
    [InlineData("ns=2;b=@@not-base64@@")] // ByteString 标识符非法
    [InlineData("")] // 空 NodeId
    public void CompileRejectsIllegalNodeIds(string nodeId)
    {
        var profile = ValidProfile() with
        {
            Points = new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
            {
                ["Status.Ready"] = PointBindingEntry.OpcUa(nodeId),
                ["Request.Seq"] = PointBindingEntry.OpcUa("ns=2;s=Device.Request.Seq"),
                ["Position.X"] = PointBindingEntry.OpcUa("ns=2;s=Device.Position.X"),
            },
        };

        var exception = Assert.Throws<DeviceIoException>(() => _driver.Compile(profile, Profile));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    [Fact]
    public void CompileRejectsUnsupportedPointClrType()
    {
        var profileWithDecimal = new BindingProfile(
            "TestDevice.V1.OpcUa",
            "OpcUa",
            new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
            {
                ["Status.Ready"] = PointBindingEntry.OpcUa("ns=2;s=Device.Status.Ready"),
                ["Request.Seq"] = PointBindingEntry.OpcUa("ns=2;s=Device.Request.Seq"),
                ["Position.X"] = PointBindingEntry.OpcUa("ns=2;s=Device.Position.X"),
            },
            new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
            {
                ["Command.Reset"] = OperationBindingEntry.OpcUaMethod("ns=2;s=Device.Reset"),
            });
        var decimalProfile = new DeviceProfileDescriptor(
            "TestDevice.V1", "V1",
            [
                new DevicePointDefinition("Status.Ready", DeviceAccess.ReadObserve, typeof(bool)),
                new DevicePointDefinition("Request.Seq", DeviceAccess.ReadWrite, typeof(uint)),
                new DevicePointDefinition("Position.X", DeviceAccess.ReadObserve, typeof(decimal)),
            ],
            [new DeviceOperationDefinition("Command.Reset", typeof(Unit), typeof(Unit))]);

        var exception = Assert.Throws<DeviceIoException>(() => _driver.Compile(profileWithDecimal, decimalProfile));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
        Assert.Contains("Position.X", exception.Message);
    }

    [Fact]
    public void CompileRejectsOperationWithoutMethodOrWriteStrategy()
    {
        var profile = ValidProfile() with
        {
            Operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
            {
                ["Command.Reset"] = new OperationBindingEntry(OperationBindingEntry.OperationKind, null, null, null, null),
            },
        };

        var exception = Assert.Throws<DeviceIoException>(() => _driver.Compile(profile, Profile));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    [Fact]
    public void CompileRejectsIllegalWriteStrategyNodeList()
    {
        var profile = ValidProfile() with
        {
            Operations = new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
            {
                ["Command.Reset"] = OperationBindingEntry.OpcUaWriteStrategy("ns=2;s=OK,ns=bad;s=Broken"),
            },
        };

        var exception = Assert.Throws<DeviceIoException>(() => _driver.Compile(profile, Profile));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, exception.FaultKind);
    }

    private static BindingProfile ValidProfile() => new(
        "TestDevice.V1.OpcUa",
        "OpcUa",
        new Dictionary<string, PointBindingEntry>(StringComparer.Ordinal)
        {
            ["Status.Ready"] = PointBindingEntry.OpcUa("ns=2;s=Device.Status.Ready"),
            ["Request.Seq"] = PointBindingEntry.OpcUa("ns=2;i=3001"),
            ["Position.X"] = PointBindingEntry.OpcUa("ns=2;s=Device.Position.X"),
        },
        new Dictionary<string, OperationBindingEntry>(StringComparer.Ordinal)
        {
            ["Command.Reset"] = OperationBindingEntry.OpcUaMethod("ns=2;s=Device.Reset"),
        });
}
