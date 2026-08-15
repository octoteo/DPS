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
        Assert.Equal(DeviceAccess.ReadObserve, ConveyorProfile.Status.Running.Access);
        Assert.Equal("Speed", ConveyorProfile.Speed.Key.Key);
        Assert.Equal("Command.Start", ConveyorProfile.Command.Start.Key);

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
}
