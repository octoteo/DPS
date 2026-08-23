---
documentId: ADR-0008
title: 设备通讯技术选择
version: 1.0.0
status: Accepted
canonical: true
documentType: architecture-decision
---

# ADR-0008：设备通讯技术选择

## 决策摘要图

```mermaid
flowchart LR
    Runtime[统一 Device Runtime] --> OPC[OPC UA<br/>官方 SDK]
    Runtime --> Modbus[Modbus TCP<br/>自实现 MBAP]
    Runtime --> TCP[Custom TCP<br/>Transport + Codec]
    OPC --> PLC[PLC]
    Modbus --> Industrial[工业设备]
    TCP --> Camera[相机 / 称重]
```

| 中文概念 | Code / API 映射 | 技术选择 |
|---|---|---|
| OPC UA 驱动 | `OpcUaConnection` | OPC Foundation 官方 SDK |
| Modbus TCP 驱动 | `ModbusValueCodec` / `ModbusReadPlanner` | 自实现 MBAP |
| 自定义 TCP 驱动 | `TcpSession` / `ICustomTcpCodec` | 自建 Transport、Framing 与 Codec |
| 协议能力 | `ProtocolCapabilities` | 限制 Binding 与 Runtime 行为 |

## 决策背景

三类 Driver 必须统一满足 Timeout/Unknown、Connection Epoch、受控重连、故障隔离与协议替换不修改上层。现场厂商命令未冻结时不得猜测。

## 技术选择

| 协议 | 选择 | 理由与边界 |
|---|---|---|
| OPC UA | `OPCFoundation.NetStandard.Opc.Ua` `1.5.378.156` | 官方 SDK 处理 Session、证书、Reconnect 与 Subscription；禁止自动信任未知证书 |
| Modbus TCP | 自实现 MBAP | 协议面小，需要完整控制 TransactionId、Timeout、异常码、字序与故障注入 |
| Custom TCP | `TcpSession` + `FrameBuffer` + Versioned Codec | 处理粘包、半包、超长帧、相关序列、迟到与重复响应 |

Modbus 支持 Function Code `01/02/03/04/05/06/0F/10`。Value Codec 覆盖 Bool、整数与浮点类型及字序，Read Planner 合并连续地址轮询。

Custom TCP 首期内置 `LineDelimitedJsonCodec`。厂商专用 Codec 保持 `TODO_SITE_CONFIRMATION`，在现场协议 Contract 提供前不实现命令语义。

## 后果

| 方面 | 结果 |
|---|---|
| 上层隔离 | Application 只看到 `DeviceInvokeResult` / `DeviceWriteResult`，不包含协议字段 |
| 扩展 | 新协议只增加 `IProtocolDriver` 与 Binding Schema |
| OPC UA | SDK 升级必须回归 certificate、subscription 与 reconnect |
| 自实现协议 | 帧编解码、异常帧、迟到响应与超时必须有单元及集成测试 |
| Production | HIL 与目标硬件仍由 TBC/Evidence 门禁决定 |

详细统一语义见 [设备通讯架构](../architecture/device-communication.md)。
