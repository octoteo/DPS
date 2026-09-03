using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Tests;

public sealed class DeviceIoSideEffectDispatcherTests
{
    [Theory]
    [InlineData(DeviceTransportStatus.Queued, null, SideEffectOutcome.NotDispatched)]
    [InlineData(DeviceTransportStatus.Sending, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.TimedOut, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.ConnectionLost, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.Unknown, null, SideEffectOutcome.DispatchedButUnknown)]
    [InlineData(DeviceTransportStatus.ProtocolRejected, DeviceIoFaultKind.ProtocolError, SideEffectOutcome.ProtocolRejected)]
    [InlineData(DeviceTransportStatus.ProtocolRejected, DeviceIoFaultKind.RemoteRejected, SideEffectOutcome.RemoteRejected)]
    [InlineData(DeviceTransportStatus.ProtocolRejected, DeviceIoFaultKind.RemoteFailed, SideEffectOutcome.RemoteFailed)]
    public void TransportAndTypedFaultMapToExactSideEffectOutcome(
        DeviceTransportStatus transportStatus,
        DeviceIoFaultKind? faultKind,
        SideEffectOutcome expected)
    {
        Assert.Equal(
            expected,
            DeviceIoSideEffectDispatcher.MapTransportOutcome(transportStatus, faultKind));
    }

    [Fact]
    public void SuccessCannotEnterTheFailureMapper()
    {
        Assert.Throws<InvalidOperationException>(() =>
            DeviceIoSideEffectDispatcher.MapTransportOutcome(DeviceTransportStatus.ProtocolSucceeded));
    }
}
