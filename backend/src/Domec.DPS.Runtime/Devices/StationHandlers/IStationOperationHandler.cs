using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Runtime.Devices;

namespace Domec.DPS.Runtime.Devices.StationHandlers;

/// <summary>
/// 输送线工位复合操作处理器（策略模式，消除上帝方法，支持多工位横向解耦）。
/// </summary>
internal interface IStationOperationHandler
{
    /// <summary>当前处理器所负责的 DeviceOperation Key。</summary>
    string OperationKey { get; }

    /// <summary>
    /// 执行工位特定的数据与标志位写入序列。
    /// </summary>
    ValueTask<SideEffectDispatchResult> HandleAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        IDeviceIo deviceIo,
        CancellationToken cancellationToken);
}
