using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Abstractions.Tests;

public sealed class DeviceProfileTests
{
    [Fact]
    public void DeviceIdRequiresNonBlankValue()
    {
        Assert.Throws<ArgumentNullException>(() => new DeviceId(null!));
        Assert.Throws<ArgumentException>(() => new DeviceId(string.Empty));
        Assert.Throws<ArgumentException>(() => new DeviceId("   "));

        var id = new DeviceId("ROBOT-01");
        Assert.Equal("ROBOT-01", id.Value);
        Assert.Equal("ROBOT-01", id.ToString());
    }

    [Fact]
    public void DeviceIdAndPointKeyHaveValueEquality()
    {
        Assert.Equal(new DeviceId("ROBOT-01"), new DeviceId("ROBOT-01"));
        Assert.NotEqual(new DeviceId("ROBOT-01"), new DeviceId("ROBOT-02"));

        var left = new DevicePointKey(GantryRobotProfile.ProfileId, "Status.Ready");
        var right = new DevicePointKey("GantryRobot.V1", "Status.Ready");
        Assert.Equal(left, right);
        Assert.NotEqual(left, new DevicePointKey(GantryRobotProfile.ProfileId, "Status.Fault"));
    }

    [Fact]
    public void GantryRobotProfileExposesDocumentedPointsAndOperations()
    {
        Assert.Equal("GantryRobot.V1", GantryRobotProfile.ProfileId);

        Assert.Equal(new DevicePointKey("GantryRobot.V1", "Status.Ready"), GantryRobotProfile.Status.Ready.Key);
        Assert.Equal(DeviceAccess.ReadObserve, GantryRobotProfile.Status.Ready.Access);
        Assert.Equal(DeviceAccess.ReadObserve, GantryRobotProfile.Status.AutoMode.Access);

        Assert.Equal(DeviceAccess.ReadWrite, GantryRobotProfile.Request.Seq.Access);
        Assert.Equal(DeviceAccess.ReadObserve, GantryRobotProfile.Response.AcceptedSeq.Access);
        Assert.Equal(DeviceAccess.ReadObserve, GantryRobotProfile.Response.RejectedSeq.Access);
        Assert.Equal(DeviceAccess.ReadObserve, GantryRobotProfile.Execution.DoneSeq.Access);
        Assert.Equal(DeviceAccess.ReadObserve, GantryRobotProfile.Position.X.Access);
        Assert.Equal("Position.R", GantryRobotProfile.Position.R.Key.Key);
        Assert.Equal("Command.Reset", GantryRobotProfile.Command.Reset.Key);
    }

    [Fact]
    public void BuiltInProfilesExposeDocumentedMembers()
    {
        Assert.Equal("Conveyor.V1", ConveyorProfile.ProfileId);
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Watchdog.LocalHeartbeat.Access);
        Assert.Equal("Watchdog.RemoteHeartbeat", ConveyorProfile.Watchdog.RemoteHeartbeat.Key.Key);
        Assert.Equal(DeviceAccess.WriteOnly, ConveyorProfile.Recipe.BoxLength.Access);

        Assert.Equal("CodeReader.V1", CodeReaderProfile.ProfileId);
        Assert.Equal("Data.LastCode", CodeReaderProfile.Data.LastCode.Key.Key);
        Assert.Equal("Operation.ChangeJob", CodeReaderProfile.Operation.ChangeJob.Key);

        Assert.Equal("Scale.V1", ScaleProfile.ProfileId);
        Assert.Equal("Status.Stable", ScaleProfile.Status.Stable.Key.Key);
        Assert.Equal("Data.Weight", ScaleProfile.Data.Weight.Key.Key);
        Assert.Equal("Operation.ReadStable", ScaleProfile.Operation.ReadStable.Key);
    }

    [Fact]
    public void RegistryResolvesAllBuiltInProfiles()
    {
        var registered = DeviceProfileRegistry.GetAll().Select(descriptor => descriptor.ProfileId).ToArray();
        Assert.Contains(GantryRobotProfile.ProfileId, registered);
        Assert.Contains(ConveyorProfile.ProfileId, registered);
        Assert.Contains(CodeReaderProfile.ProfileId, registered);
        Assert.Contains(ScaleProfile.ProfileId, registered);
        Assert.Contains(PalletizerRobotProfile.ProfileId, registered);

        var robot = DeviceProfileRegistry.Resolve(GantryRobotProfile.ProfileId);
        Assert.Equal("GantryRobot.V1", robot.ProfileId);
        Assert.Equal("V1", robot.Version);
        Assert.Equal(12, robot.Points.Count);
        Assert.Single(robot.Operations);
        Assert.Contains(robot.Points, point => point.Key == "Request.Seq" && point.Access == DeviceAccess.ReadWrite);

        Assert.True(DeviceProfileRegistry.TryResolve(ScaleProfile.ProfileId, out var scale));
        Assert.Equal(5, scale.Points.Count);
        Assert.Equal(5, scale.Operations.Count);
    }

    [Fact]
    public void RegistryRejectsUnknownProfile()
    {
        Assert.False(DeviceProfileRegistry.TryResolve("Unknown.V1", out _));
        Assert.Throws<KeyNotFoundException>(() => DeviceProfileRegistry.Resolve("Unknown.V1"));
    }

    [Fact]
    public void RegistryRegisterAddsDescriptorInMemory()
    {
        var custom = new DeviceProfileDescriptor("Test.Custom.V1", "V1", [], []);
        DeviceProfileRegistry.Register(custom);

        Assert.True(DeviceProfileRegistry.TryResolve("Test.Custom.V1", out var resolved));
        Assert.Equal("Test.Custom.V1", resolved.ProfileId);
        Assert.Empty(resolved.Points);
        Assert.Empty(resolved.Operations);
    }

    [Fact]
    public void PalletizerRobotProfileExposesDocumentedPointsAndNodeIds()
    {
        Assert.Equal("PalletizerRobot.V1", PalletizerRobotProfile.ProfileId);

        var descriptor = PalletizerRobotProfile.Descriptor;
        Assert.Equal("PalletizerRobot.V1", descriptor.ProfileId);
        Assert.Equal("V1", descriptor.Version);
        Assert.Equal(524, descriptor.Points.Count);

        // 验证 Task A 发送与回复点位权限与类型
        Assert.Equal(DeviceAccess.WriteOnly, PalletizerRobotProfile.TaskA.Request.Access);
        Assert.Equal(DeviceAccess.WriteOnly, PalletizerRobotProfile.TaskA.CommandId.Access);
        Assert.Equal(DeviceAccess.WriteOnly, PalletizerRobotProfile.TaskA.PickCoordX.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.TaskA.ReplyRequest.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.TaskA.TaskStatus.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.TaskA.ErrorCode.Access);

        // 验证 Task B 对称性
        Assert.Equal(DeviceAccess.WriteOnly, PalletizerRobotProfile.TaskB.Request.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.TaskB.TaskStatus.Access);

        // 验证上位机心跳与配方数组
        Assert.Equal(DeviceAccess.WriteOnly, PalletizerRobotProfile.Host.Heartbeat.Access);
        Assert.Equal(DeviceAccess.WriteOnly, PalletizerRobotProfile.Host.PalletCodes.Access);

        // 验证 PLC 状态与报警
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.Status.AOnline.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.Status.BOnline.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.Status.AActualX.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.Status.BActualX.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.Status.AActualZ.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.Status.BActualZ.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.Status.AStopAlarms.Access);
        Assert.Equal(DeviceAccess.ReadWrite, PalletizerRobotProfile.Status.AConfirmBtn.Access);
        Assert.Equal(20, PalletizerRobotProfile.HostPalletStatus.Elements.Count);
        Assert.All(PalletizerRobotProfile.HostPalletStatus.Elements,
            point => Assert.Equal(DeviceAccess.ReadObserve, point.Access));

        // 验证 Sheet 4 HMI 读写表扩展点位（输入IO、输出IO、运动轴参数、手动控制）
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.IOAInput.Start.Access);
        Assert.Equal(DeviceAccess.ReadObserve, PalletizerRobotProfile.IOAInput.A101Confirm.Access);
        Assert.Equal(DeviceAccess.ReadWrite, PalletizerRobotProfile.IOAOutput.GreenLight.Access);
        Assert.Equal(DeviceAccess.ReadWrite, PalletizerRobotProfile.IOAOutput.RobotVacuum1.Access);
        Assert.Equal(DeviceAccess.ReadWrite, PalletizerRobotProfile.MotionParams.X1FastSpeed.Access);
        Assert.Equal(DeviceAccess.ReadWrite, PalletizerRobotProfile.ManualControl.X1Forward.Access);
        Assert.Equal(DeviceAccess.ReadWrite, PalletizerRobotProfile.ManualControl.RobotAVacuum1.Access);

        // 验证默认 OPC UA 节点映射与点位字典一致性
        Assert.Equal(524, PalletizerRobotProfile.DefaultOpcUaNodeIds.Count);
        foreach (var point in descriptor.Points)
        {
            Assert.True(
                PalletizerRobotProfile.DefaultOpcUaNodeIds.ContainsKey(point.Key),
                $"DefaultOpcUaNodeIds 缺少点位映射：{point.Key}");
        }

        Assert.Equal("ns=3;s=\"任务交互\".\"A区命令发送\".\"PC发送命令请求\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Task.A.Request"]);
        Assert.Equal("ns=3;s=\"任务交互\".\"A区命令回复\".\"PLC回复任务状态\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Task.A.TaskStatus"]);
        Assert.Equal("ns=3;s=\"上位机读写变量\".\"上位机在线状态\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Watchdog.Heartbeat"]);
        Assert.Equal("ns=3;s=\"上位机读写变量\".\"垛状态\"[1]", PalletizerRobotProfile.DefaultOpcUaNodeIds["Host.PalletStatus.01"]);
        Assert.Equal("ns=3;s=\"上位机读写变量\".\"垛状态\"[20]", PalletizerRobotProfile.DefaultOpcUaNodeIds["Host.PalletStatus.20"]);
        Assert.DoesNotContain("PalletStation.Statuses", PalletizerRobotProfile.DefaultOpcUaNodeIds.Keys);
        Assert.Equal("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"X轴当前坐标\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Position.A.ActualX"]);
        Assert.Equal("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"X轴当前坐标\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Position.B.ActualX"]);
        Assert.Equal("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"Z轴当前坐标\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Position.A.ActualZ"]);
        Assert.Equal("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"Z轴当前坐标\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Position.B.ActualZ"]);
        Assert.Equal("ns=3;s=\"PLC状态变量\".\"A区停机报警\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Alarm.A.StopAlarms"]);
        Assert.Equal("ns=3;s=\"A区启动按钮\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["IO.A.Input.Start"]);
        Assert.Equal("ns=3;s=\"A区绿灯\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["IO.A.Output.GreenLight"]);
        Assert.Equal("ns=3;s=\"X1轴定位快速\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Param.X1.FastSpeed"]);
        Assert.Equal("ns=3;s=\"X1轴正转\"", PalletizerRobotProfile.DefaultOpcUaNodeIds["Manual.X1.Forward"]);
    }
}
