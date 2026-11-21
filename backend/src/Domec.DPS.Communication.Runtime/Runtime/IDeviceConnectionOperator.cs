namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// 设备连接操作端口：支持从外部控制平面显式唤醒重连。
/// </summary>
public interface IDeviceConnectionOperator
{
    /// <summary>
    /// 请求指定设备立即执行重连（从 Faulted 状态唤醒或强制发起重新建连）。
    /// </summary>
    /// <param name="deviceId">目标设备标识。</param>
    /// <returns>若设备存在且成功派发重试信号返回 true，若设备未注册返回 false。</returns>
    bool RequestReconnect(string deviceId);
}
