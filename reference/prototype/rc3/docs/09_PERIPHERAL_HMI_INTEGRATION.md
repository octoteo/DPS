# 09 · 二维码相机与称重设备 HMI 集成规格

## 1. 产品定位

二维码相机和称重设备属于 DPS 的外围设备。DPS 提供通信、状态监视、结果查看和工程调试，不承担上游质量业务决策。

## 2. 设备模型

### QR-CAM-01 / QR-CAM-02

核心展示字段：

- `DeviceCode`
- `ConnectionState`
- `Quality`
- `Latency`
- `Encoding = UTF-8`
- `RawPayload`
- `Barcode`
- `QrGrossWeight`
- `QrNetWeight`
- `ReadAt`
- `ReceivedAt`
- `ReceiveCount`
- `ErrorCount`

样例原始载荷：

```text
条码:RF2666612381289
毛重:6.6
净重:5.6
```

### SCALE-01

核心展示字段：

- `DeviceCode`
- `ConnectionState`
- `Quality`
- `Latency`
- `Weight`
- `Stable`
- `Unit`
- `ReadAt`
- `ReceivedAt`
- `ReceiveCount`
- `ErrorCount`

## 3. 统一 HMI 页签

外围设备采用：

- 总览；
- 实时数据；
- 工程调试；
- 原始通信；
- 事件日志。

## 4. 权限与调试会话

- 正常实时数据读取：页面可访问角色可查看；
- 主动测试、单次触发/读取、连续采集、重连：工程师/管理员；
- 主动调试前必须开启设备级工程调试会话；
- 调试会话开启/关闭、主动命令和重连均记录审计；
- 置零/去皮等可能影响设备测量状态的命令在实际协议和现场安全要求确认前不得启用。

## 5. WPF 映射建议

```text
PeripheralDeviceHmiView
└─ PeripheralDeviceHmiViewModel
   ├─ IPeripheralDeviceReader
   ├─ IPeripheralDebugSessionService
   ├─ ICameraDiagnosticAdapter
   ├─ IScaleDiagnosticAdapter
   ├─ IRawFrameBuffer
   └─ IAuditService
```

建议使用统一适配器接口：

```text
Connect / Disconnect / Reconnect
ReadSnapshot
StartMonitor / StopMonitor
ExecuteDiagnosticCommand
GetCapabilities
GetRawFrames
```

相机和称重设备的具体厂商命令由 Infrastructure / Communication 适配器实现，Presentation 不直接依赖 SDK、Socket、串口或 Modbus 实现。

## 6. 明确排除

DPS 不实现：

- 二维码打印；
- 重量比较规则；
- OK / NG 判定；
- NG 出口控制；
- 前序设备工艺状态机。

即使未来上游把 `OK/NG` 结果传给 DPS，也只作为外部状态查看或记录，不应在 DPS 中重复计算。

## 7. 现场待确认

- 两台相机的品牌、型号、IP、端口；
- 相机输出协议和触发命令；
- 是否提供厂家 SDK；
- 相机连续读取/单次触发的正式命令语义；
- 称重设备品牌、型号、接口；
- 称重稳定标志的数据语义；
- 称重设备是否允许远程置零/去皮；
- 真实原始协议帧；
- 超时、重连、心跳和异常码。
