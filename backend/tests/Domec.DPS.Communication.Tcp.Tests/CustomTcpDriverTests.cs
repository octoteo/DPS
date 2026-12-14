using System.Buffers;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Protocols;
using Domec.DPS.Communication.Tcp;
using Domec.DPS.Communication.Tcp.Codecs;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Communication.Tcp.Tests;

/// <summary>CustomTcpDriver：能力声明 / Compile 预绑定 / 连接配置解析 / DI。</summary>
public sealed class CustomTcpDriverTests
{
    [Fact]
    public void 协议标识与能力声明()
    {
        var driver = TcpTestKit.CreateDriver();

        Assert.Equal("CustomTcp", driver.ProtocolId);
        Assert.Equal(
            ProtocolCapabilities.Read | ProtocolCapabilities.Write |
            ProtocolCapabilities.Observe | ProtocolCapabilities.Invoke |
            ProtocolCapabilities.Quality,
            driver.Capabilities);
        // 显式不支持：原生订阅 / 原生方法 / 设备源时间戳。
        Assert.False(driver.Capabilities.HasFlag(ProtocolCapabilities.NativeSubscription));
        Assert.False(driver.Capabilities.HasFlag(ProtocolCapabilities.NativeMethod));
        Assert.False(driver.Capabilities.HasFlag(ProtocolCapabilities.SourceTimestamp));
    }

    [Fact]
    public void Compile_点位Source与操作Command预绑定到Tag()
    {
        var bindings = TcpTestKit.CompileBindings();

        Assert.Equal("CustomTcp", bindings.ProtocolId);
        Assert.Equal("Conveyor.V1", bindings.DeviceProfileId);
        var speed = bindings.Points["Speed"];
        Assert.Equal("speed", speed.Tag);
        Assert.Equal("speed", speed.Entry.Source);
        var start = bindings.Operations["Command.Start"];
        Assert.Equal("do.start", start.Tag);
        Assert.Equal("do.start", start.Entry.Command);
    }

    [Fact]
    public void Compile_点位缺Source_ConfigurationError()
    {
        var profile = TcpTestKit.CustomTcpBinding(mutate: (points, _) => points["Speed"] = PointBindingEntry.CustomTcp(""));
        var driver = TcpTestKit.CreateDriver();

        var ex = Assert.Throws<DeviceIoException>(() => driver.Compile(profile, TcpTestKit.ConveyorProfile()));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
        Assert.Contains("Speed", ex.Message);
        Assert.Contains("Source", ex.Message);
    }

    [Fact]
    public void Compile_操作缺Command_ConfigurationError()
    {
        var profile = TcpTestKit.CustomTcpBinding(mutate: (_, operations) =>
            operations["Command.Start"] = OperationBindingEntry.CustomTcpCommand(""));
        var driver = TcpTestKit.CreateDriver();

        var ex = Assert.Throws<DeviceIoException>(() => driver.Compile(profile, TcpTestKit.ConveyorProfile()));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
        Assert.Contains("Command.Start", ex.Message);
    }

    [Fact]
    public void Compile_缺少Profile要求的点位_ConfigurationError()
    {
        var profile = TcpTestKit.CustomTcpBinding(mutate: (points, _) => points.Remove("Speed"));
        var driver = TcpTestKit.CreateDriver();

        var ex = Assert.Throws<DeviceIoException>(() => driver.Compile(profile, TcpTestKit.ConveyorProfile()));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
        Assert.Contains("Speed", ex.Message);
    }

    [Fact]
    public async Task Connect_未注册CodecId_ConfigurationError()
    {
        var driver = TcpTestKit.CreateDriver();
        var options = TcpTestKit.ConnectionOptions(port: 1, codecId: "Cognex.Dmcc");

        var ex = await Assert.ThrowsAsync<DeviceIoException>(
            () => driver.ConnectAsync(options, CancellationToken.None).AsTask());
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
        Assert.Contains("Cognex.Dmcc", ex.Message);
    }

    [Fact]
    public async Task Connect_不支持的分帧方式_ConfigurationError()
    {
        var driver = TcpTestKit.CreateDriver();
        var options = TcpTestKit.ConnectionOptions(
            port: 1,
            extraOptions: new Dictionary<string, string?> { ["framing"] = "length-prefix" });

        var ex = await Assert.ThrowsAsync<DeviceIoException>(
            () => driver.ConnectAsync(options, CancellationToken.None).AsTask());
        Assert.Equal(DeviceIoFaultKind.ConfigurationError, ex.FaultKind);
        Assert.Contains("length-prefix", ex.Message);
    }

    [Fact]
    public async Task Connect_服务器拒绝_ConnectionFailed()
    {
        // 为何不能「探测空闲端口后关闭」：关闭后端口立即重回内核可用池，
        // Full 验证并行跑其他测试套件时可能被重新占用，连接就会成功，
        // 导致本用例偶发失败（实测已发生）。
        //
        // 改用确定性手法：保持 socket 绑定端口但不调用 Listen，
        // 内核收到连接请求时直接回 RST，稳定得到「连接被拒」。
        using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        // 重新绑定占位（SO_REUSEADDR 关闭时 Stop 后可立即绑定）。
        using var occupied = new System.Net.Sockets.Socket(
            System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Stream,
            System.Net.Sockets.ProtocolType.Tcp);
        occupied.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));

        var driver = TcpTestKit.CreateDriver();
        var options = TcpTestKit.ConnectionOptions(port);

        var ex = await Assert.ThrowsAsync<DeviceIoException>(
            () => driver.ConnectAsync(options, CancellationToken.None).AsTask());
        Assert.Equal(DeviceIoFaultKind.ConnectionFailed, ex.FaultKind);
    }

    [Fact]
    public async Task Connect_成功_默认codec与host端口解析()
    {
        await using var server = await TestTcpDeviceServer.StartAsync();
        server.FrameHandler = (frame, ct) => frame.Session.ReplyValueAsync(frame, "1", ct);

        var driver = TcpTestKit.CreateDriver();
        var options = TcpTestKit.ConnectionOptions(server.Port);
        await using var connection = await driver.ConnectAsync(options, CancellationToken.None);

        Assert.Equal(ProtocolConnectionState.Connected, connection.State);
        Assert.Equal(1, connection.CurrentEpoch);
        var result = await connection.ReadPointAsync(TcpTestKit.CompileBindings().Points["Speed"], CancellationToken.None);
        Assert.Equal(DeviceTransportStatus.ProtocolSucceeded, result.TransportStatus);
    }

    [Fact]
    public void CodecRegistry_重复注册抛异常_解析失败ConfigurationError()
    {
        var registry = new CodecRegistry();
        registry.Register(new LineDelimitedJsonCodec());

        Assert.Throws<ArgumentException>(() => registry.Register(new LineDelimitedJsonCodec()));
        Assert.Equal(DeviceIoFaultKind.ConfigurationError,
            Assert.Throws<DeviceIoException>(() => registry.Resolve("missing.codec")).FaultKind);
        Assert.True(registry.TryResolve(LineDelimitedJsonCodec.CodecIdValue, out var codec));
        Assert.Equal(LineDelimitedJsonCodec.CodecIdValue, codec.CodecId);
    }

    /// <summary>测试用哑 Codec（验证厂商 Codec 扩展点注册）。</summary>
    private sealed class StubVendorCodec : ICustomTcpCodec
    {
        public string CodecId => "VendorX.CodeReader.V1";

        public EncodedFrame EncodeOperation(CompiledOperationBinding binding, long correlationId, object? request) =>
            throw new System.NotImplementedException();

        public EncodedFrame EncodePointRead(CompiledPointBinding binding, long correlationId) =>
            throw new System.NotImplementedException();

        public EncodedFrame EncodePointWrite(CompiledPointBinding binding, long correlationId, object? value) =>
            throw new System.NotImplementedException();

        public DecodeResult Decode(ReadOnlySequence<byte> frame) => throw new System.NotImplementedException();

        public object? ExtractReadValue(System.Text.Json.JsonElement? payload) => null;
    }

    [Fact]
    public void DI_注册CustomTcpDriver与CodecRegistry()
    {
        var services = new ServiceCollection();
        services.AddDpsCustomTcpDriver(registry => registry.Register(new StubVendorCodec()));
        var provider = services.BuildServiceProvider();

        var driver = provider.GetRequiredService<IProtocolDriver>();
        Assert.Equal("CustomTcp", driver.ProtocolId);
        var registry = provider.GetRequiredService<CodecRegistry>();
        Assert.Contains("LineDelimitedJson", registry.RegisteredCodecIds);
        Assert.Contains("VendorX.CodeReader.V1", registry.RegisteredCodecIds);
    }
}
