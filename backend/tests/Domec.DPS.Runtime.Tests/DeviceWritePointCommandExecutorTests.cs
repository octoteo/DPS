using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Tests;

public sealed class DeviceWritePointCommandExecutorTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task WritePoint_WithPointKeyAndBoolean_Succeeds()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceWritePointCommandExecutor(channel);

        // 前端发出的格式：pointKey + boolean value
        var json = "{\"deviceId\":\"Robot1\",\"pointKey\":\"Manual.A.Vacuum1\",\"value\":true,\"reason\":\"手动测试真空1开启\"}";

        var command = CreateCommand(CommandTypes.DeviceWritePoint, json);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        var point = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.RobotAVacuum1);
        Assert.True(point.Value);
    }

    [Fact]
    public async Task WritePoint_WithLogicalKeyAndDouble_Succeeds()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceWritePointCommandExecutor(channel);

        // 兼容格式：logicalKey + valueText
        var json = "{\"deviceId\":\"Robot1\",\"logicalKey\":\"Manual.A.TargetCoordX\",\"valueText\":\"1250.5\",\"reason\":\"修改A区目标X坐标\"}";

        var command = CreateCommand(CommandTypes.DeviceWritePoint, json);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Completed, result.FinalState);
        var point = await channel.ReadPointAsync("Robot1", PalletizerRobotProfile.ManualControl.ATargetCoordX);
        Assert.Equal(1250.5, point.Value);
    }

    [Fact]
    public async Task WritePoint_ReadOnlyPoint_ReturnsPointReadOnly()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceWritePointCommandExecutor(channel);

        // 只读点位写入拦截测试
        var json = "{\"deviceId\":\"Robot1\",\"pointKey\":\"Status.A.Online\",\"value\":true}";

        var command = CreateCommand(CommandTypes.DeviceWritePoint, json);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PointReadOnly", result.FailureCode);
    }

    [Fact]
    public async Task WritePoint_InvalidPayload_ReturnsInvalidPayload()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceWritePointCommandExecutor(channel);

        var json = "{\"deviceId\":\"\",\"pointKey\":\"\"}";

        var command = CreateCommand(CommandTypes.DeviceWritePoint, json);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("InvalidPayload", result.FailureCode);
    }

    [Fact]
    public async Task WritePoint_PointNotFound_ReturnsPointNotFound()
    {
        var channel = new DeviceWriteChannel();
        var executor = new DeviceWritePointCommandExecutor(channel);

        var json = "{\"deviceId\":\"Robot1\",\"pointKey\":\"NonExistent.Point.Key\",\"value\":123}";

        var command = CreateCommand(CommandTypes.DeviceWritePoint, json);
        var result = await executor.ExecuteAsync(command, CancellationToken.None);

        Assert.Equal(ProductionCommandStatus.Failed, result.FinalState);
        Assert.Equal("PointNotFound", result.FailureCode);
    }

    private static ProductionCommand CreateCommand(string commandType, string payloadJson, long? expectedVersion = null)
    {
        var cmd = ProductionCommand.Create(
            Guid.NewGuid(),
            commandType,
            payloadJson,
            payloadHash: "dummy-hash",
            actorUserId: "test-operator",
            correlationId: Guid.NewGuid().ToString("N"),
            reason: "Unit Test",
            expectedVersion: expectedVersion,
            now: Now);
        cmd.TransitionTo(ProductionCommandStatus.Validating, Now);
        cmd.TransitionTo(ProductionCommandStatus.Accepted, Now);
        cmd.TransitionTo(ProductionCommandStatus.Executing, Now);
        return cmd;
    }
}
