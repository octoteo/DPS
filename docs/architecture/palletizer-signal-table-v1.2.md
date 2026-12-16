# 四轴双区码垛机械手信号交互与点位映射权威字典 (V1.3 现场西门子同态版)

> **文档状态**：Canonical 权威工程事实源  
> **依据输入**：现场真实西门子 SIMATIC S7-1500 PLC 物理拓扑、`backend/src/Domec.DPS.Communication.Abstractions/Devices/PalletizerRobotProfile.cs` 与数据库迁移 `0031`  
> **工程说明**：
> 1. **西门子命名空间同态权威基准**：全量点位统一采用现场真实西门子 S7-1500 PLC 的 `ns=3;s="..."` 命名空间契约（包含 DB 块分层与符号名转义），彻底废弃早期设计遗留的 `ns=2` 临时映射。  
> 2. **运行时零耗时**：系统在生产/调试运行时**绝不动态解析 Excel 表格**。本表所列点位均已在编译期固化在 C# 强类型静态契约（`PalletizerRobotProfile`）与前端元数据中，内存寻址为 $O(1)$ 常数时间，耗时为 0 毫秒。
> 3. **审查与现场联调基准**：供架构审查、现场物理 PLC 联调及 EdgeLink 工业仿真器（端口 4840）对齐核对。
> 4. **单物理 PLC 双机械手点位正交划分基准**：现场 1 号码垛机械手 (`ROBOT-01`，二层 A 区) 与 2 号码垛机械手 (`ROBOT-02`，一层 B 区) 物理上共用 1 台西门子 S7-1500 PLC 主控（IP `192.168.105.20:4840`，本地仿真为 `127.0.0.1:4840`），共享底层的单 OPC UA 会话与连接故障域。软件层划分为三大集合：A区专属（238点，仅绑定 ROBOT-01）、B区专属（238点，仅绑定 ROBOT-02）及公共共享（18点，垛台矩阵与看门狗，两台设备均绑定，总计各 256 点）；看门狗脉冲由 `ROBOT-01` 维持 1Hz 写入，`ROBOT-02` 被动订阅同步（详见 [ADR-0010](../adr/0010-single-plc-dual-robot-partitioning.md) 与 [AGENTS.md 不变量第14条](../../AGENTS.md)）。

---

## 目录导航
- [1. 工作表一：任务交互表 (Task Interaction)](#1-工作表一任务交互表)
  - [1.1 A区任务下发与回读校验 (Task.A.*)](#11-a区任务交互)
  - [1.2 B区任务下发与回读校验 (Task.B.*)](#12-b区任务交互)
- [2. 工作表二：上位机读写表 (Host Read/Write)](#2-工作表二上位机读写表)
  - [2.1 上位机在线看门狗 (Watchdog)](#21-在线看门狗心跳)
  - [2.2 抓取位（3028 / 3032）到位握手](#22-抓取位3028--3032到位握手)
  - [2.3 1~20 号垛台状态矩阵 (PalletStation)](#22-120-号垛台状态矩阵)
- [3. 工作表三：PLC状态变量表 (PLC Status & Alarms)](#3-工作表三plc状态变量表)
  - [3.1 A/B区机械手状态与实时四轴物理坐标 (Status & Position)](#31-机械手状态与实时物理坐标)
  - [3.2 A/B区停机与警告报警位数组 (Alarm Bits)](#32-报警位数组)
  - [3.3 PLC 模态报警弹窗双向闭环 (Dialog)](#33-plc-模态报警弹窗闭环)
- [4. 工作表四：HMI读写表 (HMI Read/Write & Manual Control)](#4-工作表四hmi读写表)
  - [4.1 A/B区物理数字量输入 IO (IO.*.Input.*)](#41-物理数字量输入-io)
  - [4.2 A/B区物理数字量输出 IO (IO.*.Output.*)](#42-物理数字量输出-io)
  - [4.3 8 轴运动控制定位参数 (Motion.*)](#43-运动控制定位参数)
  - [4.4 手动调试与示教变量 (Manual.*)](#44-手动调试与示教变量)

---

## 1. 工作表一：任务交互表
> 对应机械手 A/B 双工位任务调度握手：PC发送任务请求(Cmd=5取料/15放料)及三组四轴空间坐标；PLC回复握手、镜像回读坐标防呆校验、汇报任务执行状态(10:取料完成, 20:放料完成, 30:取料失败)与15种底层错误码。

### 1.1 A区任务交互

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Task.A.Request` | `ns=3;s="任务交互"."A区命令发送"."PC发送命令请求"` | Boolean | WriteOnly (HMI/PC->PLC) | ROBOT-01 (二层A区) | 上位机触发任务下发请求脉冲 |
| 2 | `Task.A.CommandId` | `ns=3;s="任务交互"."A区命令发送"."PC发送命令号"` | Int32 | WriteOnly | ROBOT-01 (二层A区) | 任务命令号 (5: 取料, 15: 放料) |
| 3 | `Task.A.PickCoordX` | `ns=3;s="任务交互"."A区命令发送"."发送X轴取料位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 取料点 X 轴空间物理坐标 (mm) |
| 4 | `Task.A.PickCoordY` | `ns=3;s="任务交互"."A区命令发送"."发送Y轴取料位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 取料点 Y 轴空间物理坐标 (mm) |
| 5 | `Task.A.PickCoordZ` | `ns=3;s="任务交互"."A区命令发送"."发送Z轴取料位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 取料点 Z 轴空间物理坐标 (mm) |
| 6 | `Task.A.PickCoordR` | `ns=3;s="任务交互"."A区命令发送"."发送R轴取料位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 取料点 R 轴旋转角度 (°) |
| 7 | `Task.A.PrePlaceCoordX` | `ns=3;s="任务交互"."A区命令发送"."发送X轴预放位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 预放点 X 轴过渡坐标 (mm) |
| 8 | `Task.A.PrePlaceCoordY` | `ns=3;s="任务交互"."A区命令发送"."发送Y轴预放位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 预放点 Y 轴过渡坐标 (mm) |
| 9 | `Task.A.PrePlaceCoordZ` | `ns=3;s="任务交互"."A区命令发送"."发送Z轴预放位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 预放点 Z 轴过渡坐标 (mm) |
| 10 | `Task.A.PrePlaceCoordR` | `ns=3;s="任务交互"."A区命令发送"."发送R轴预放位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 预放点 R 轴过渡角度 (°) |
| 11 | `Task.A.TargetCoordX` | `ns=3;s="任务交互"."A区命令发送"."发送X轴目标位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 放料目标点 X 轴终点坐标 (mm) |
| 12 | `Task.A.TargetCoordY` | `ns=3;s="任务交互"."A区命令发送"."发送Y轴目标位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 放料目标点 Y 轴终点坐标 (mm) |
| 13 | `Task.A.TargetCoordZ` | `ns=3;s="任务交互"."A区命令发送"."发送Z轴目标位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 放料目标点 Z 轴终点坐标 (mm) |
| 14 | `Task.A.TargetCoordR` | `ns=3;s="任务交互"."A区命令发送"."发送R轴目标位坐标"` | Double | WriteOnly | ROBOT-01 (二层A区) | 放料目标点 R 轴旋转角度 (°) |
| 15 | `Task.A.BoxCode` | `ns=3;s="任务交互"."A区命令发送"."发送箱号"` | String | WriteOnly | ROBOT-01 (二层A区) | 当前抓取纸箱条码 (STRING[40]) |
| 16 | `Task.A.PalletCode` | `ns=3;s="任务交互"."A区命令发送"."发送垛编号"` | String | WriteOnly | ROBOT-01 (二层A区) | 目标托盘编号 (STRING[10]) |
| 17 | `Task.A.TargetLayer` | `ns=3;s="任务交互"."A区命令发送"."发送目标层数"` | Int32 | WriteOnly | ROBOT-01 (二层A区) | 当前放置的目标层数序号 |
| 18 | `Task.A.TargetBox` | `ns=3;s="任务交互"."A区命令发送"."发送目标箱数"` | Int32 | WriteOnly | ROBOT-01 (二层A区) | 当前层内的箱数序号 |
| 19 | `Task.A.TotalLayers` | `ns=3;s="任务交互"."A区命令发送"."发送目标总层数"` | Int32 | WriteOnly | ROBOT-01 (二层A区) | 该托垛配方设计总层数 |
| 20 | `Task.A.TotalBoxes` | `ns=3;s="任务交互"."A区命令发送"."发送目标总箱数"` | Int32 | WriteOnly | ROBOT-01 (二层A区) | 该托垛配方设计总箱数 |
| 21 | `Task.A.SuctionCups` | `ns=3;s="任务交互"."A区命令发送"."发送吸盘数量"` | Int32 | WriteOnly | ROBOT-01 (二层A区) | 动作吸盘掩码 (1: 吸盘1, 2: 吸盘1+2, 3: 全开) |
| 22 | `Task.A.ReplyRequest` | `ns=3;s="任务交互"."A区命令回复"."PLC回复命令请求"` | Boolean | ReadOnly (PLC->HMI/PC) | ROBOT-01 (二层A区) | PLC 接收到下发后的握手响应脉冲 |
| 23 | `Task.A.ReplyCommandId` | `ns=3;s="任务交互"."A区命令回复"."PLC回复命令号"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读命令号，供上位机校验防呆 |
| 24 | `Task.A.EchoPickCoordX` | `ns=3;s="任务交互"."A区命令回复"."接收X轴取料位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读取料 X 坐标 |
| 25 | `Task.A.EchoPickCoordY` | `ns=3;s="任务交互"."A区命令回复"."接收Y轴取料位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读取料 Y 坐标 |
| 26 | `Task.A.EchoPickCoordZ` | `ns=3;s="任务交互"."A区命令回复"."接收Z轴取料位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读取料 Z 坐标 |
| 27 | `Task.A.EchoPickCoordR` | `ns=3;s="任务交互"."A区命令回复"."接收R轴取料位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读取料 R 坐标 |
| 28 | `Task.A.EchoPrePlaceCoordX` | `ns=3;s="任务交互"."A区命令回复"."接收X轴预放位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读预放 X 坐标 |
| 29 | `Task.A.EchoPrePlaceCoordY` | `ns=3;s="任务交互"."A区命令回复"."接收Y轴预放位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读预放 Y 坐标 |
| 30 | `Task.A.EchoPrePlaceCoordZ` | `ns=3;s="任务交互"."A区命令回复"."接收Z轴预放位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读预放 Z 坐标 |
| 31 | `Task.A.EchoPrePlaceCoordR` | `ns=3;s="任务交互"."A区命令回复"."接收R轴预放位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读预放 R 坐标 |
| 32 | `Task.A.EchoTargetCoordX` | `ns=3;s="任务交互"."A区命令回复"."接收X轴目标位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读放料 X 坐标 |
| 33 | `Task.A.EchoTargetCoordY` | `ns=3;s="任务交互"."A区命令回复"."接收Y轴目标位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读放料 Y 坐标 |
| 34 | `Task.A.EchoTargetCoordZ` | `ns=3;s="任务交互"."A区命令回复"."接收Z轴目标位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读放料 Z 坐标 |
| 35 | `Task.A.EchoTargetCoordR` | `ns=3;s="任务交互"."A区命令回复"."接收R轴目标位坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读放料 R 坐标 |
| 36 | `Task.A.EchoBoxCode` | `ns=3;s="任务交互"."A区命令回复"."接收箱号"` | String | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读箱号防呆 |
| 37 | `Task.A.EchoPalletCode` | `ns=3;s="任务交互"."A区命令回复"."接收垛编号"` | String | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读垛号防呆 |
| 38 | `Task.A.EchoTargetLayer` | `ns=3;s="任务交互"."A区命令回复"."接收目标层数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读目标层数 |
| 39 | `Task.A.EchoTargetBox` | `ns=3;s="任务交互"."A区命令回复"."接收目标箱数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读目标箱数 |
| 40 | `Task.A.EchoTotalLayers` | `ns=3;s="任务交互"."A区命令回复"."接收目标总层数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读总层数 |
| 41 | `Task.A.EchoTotalBoxes` | `ns=3;s="任务交互"."A区命令回复"."接收目标总箱数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读总箱数 |
| 42 | `Task.A.EchoSuctionCups` | `ns=3;s="任务交互"."A区命令回复"."接收吸盘数量"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | PLC 镜像回读吸盘数 |
| 43 | `Task.A.TaskStatus` | `ns=3;s="任务交互"."A区命令回复"."PLC回复任务状态"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | 机械手动作状态: 10:取料完成, 20:放料完成, 30:取料失败 |
| 44 | `Task.A.ErrorCode` | `ns=3;s="任务交互"."A区命令回复"."PLC反馈错误"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | PLC 原始底层错误代码 (0: 无错误; 1~15 对应现场各轴与真空故障) |

### 1.2 B区任务交互

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Task.B.Request` | `ns=3;s="任务交互"."B区命令发送"."PC发送命令请求"` | Boolean | WriteOnly (HMI/PC->PLC) | ROBOT-02 (一层B区) | 上位机触发任务下发请求脉冲 |
| 2 | `Task.B.CommandId` | `ns=3;s="任务交互"."B区命令发送"."PC发送命令号"` | Int32 | WriteOnly | ROBOT-02 (一层B区) | 任务命令号 (5: 取料, 15: 放料) |
| 3 | `Task.B.PickCoordX` | `ns=3;s="任务交互"."B区命令发送"."发送X轴取料位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 取料点 X 轴空间物理坐标 (mm) |
| 4 | `Task.B.PickCoordY` | `ns=3;s="任务交互"."B区命令发送"."发送Y轴取料位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 取料点 Y 轴空间物理坐标 (mm) |
| 5 | `Task.B.PickCoordZ` | `ns=3;s="任务交互"."B区命令发送"."发送Z轴取料位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 取料点 Z 轴空间物理坐标 (mm) |
| 6 | `Task.B.PickCoordR` | `ns=3;s="任务交互"."B区命令发送"."发送R轴取料位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 取料点 R 轴旋转角度 (°) |
| 7 | `Task.B.PrePlaceCoordX` | `ns=3;s="任务交互"."B区命令发送"."发送X轴预放位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 预放点 X 轴过渡坐标 (mm) |
| 8 | `Task.B.PrePlaceCoordY` | `ns=3;s="任务交互"."B区命令发送"."发送Y轴预放位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 预放点 Y 轴过渡坐标 (mm) |
| 9 | `Task.B.PrePlaceCoordZ` | `ns=3;s="任务交互"."B区命令发送"."发送Z轴预放位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 预放点 Z 轴过渡坐标 (mm) |
| 10 | `Task.B.PrePlaceCoordR` | `ns=3;s="任务交互"."B区命令发送"."发送R轴预放位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 预放点 R 轴过渡角度 (°) |
| 11 | `Task.B.TargetCoordX` | `ns=3;s="任务交互"."B区命令发送"."发送X轴目标位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 放料目标点 X 轴终点坐标 (mm) |
| 12 | `Task.B.TargetCoordY` | `ns=3;s="任务交互"."B区命令发送"."发送Y轴目标位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 放料目标点 Y 轴终点坐标 (mm) |
| 13 | `Task.B.TargetCoordZ` | `ns=3;s="任务交互"."B区命令发送"."发送Z轴目标位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 放料目标点 Z 轴终点坐标 (mm) |
| 14 | `Task.B.TargetCoordR` | `ns=3;s="任务交互"."B区命令发送"."发送R轴目标位坐标"` | Double | WriteOnly | ROBOT-02 (一层B区) | 放料目标点 R 轴旋转角度 (°) |
| 15 | `Task.B.BoxCode` | `ns=3;s="任务交互"."B区命令发送"."发送箱号"` | String | WriteOnly | ROBOT-02 (一层B区) | 当前抓取纸箱条码 (STRING[40]) |
| 16 | `Task.B.PalletCode` | `ns=3;s="任务交互"."B区命令发送"."发送垛编号"` | String | WriteOnly | ROBOT-02 (一层B区) | 目标托盘编号 (STRING[10]) |
| 17 | `Task.B.TargetLayer` | `ns=3;s="任务交互"."B区命令发送"."发送目标层数"` | Int32 | WriteOnly | ROBOT-02 (一层B区) | 当前放置的目标层数序号 |
| 18 | `Task.B.TargetBox` | `ns=3;s="任务交互"."B区命令发送"."发送目标箱数"` | Int32 | WriteOnly | ROBOT-02 (一层B区) | 当前层内的箱数序号 |
| 19 | `Task.B.TotalLayers` | `ns=3;s="任务交互"."B区命令发送"."发送目标总层数"` | Int32 | WriteOnly | ROBOT-02 (一层B区) | 该托垛配方设计总层数 |
| 20 | `Task.B.TotalBoxes` | `ns=3;s="任务交互"."B区命令发送"."发送目标总箱数"` | Int32 | WriteOnly | ROBOT-02 (一层B区) | 该托垛配方设计总箱数 |
| 21 | `Task.B.SuctionCups` | `ns=3;s="任务交互"."B区命令发送"."发送吸盘数量"` | Int32 | WriteOnly | ROBOT-02 (一层B区) | 动作吸盘掩码 (1: 吸盘1, 2: 吸盘1+2, 3: 全开) |
| 22 | `Task.B.ReplyRequest` | `ns=3;s="任务交互"."B区命令回复"."PLC回复命令请求"` | Boolean | ReadOnly (PLC->HMI/PC) | ROBOT-02 (一层B区) | PLC 接收到下发后的握手响应脉冲 |
| 23 | `Task.B.ReplyCommandId` | `ns=3;s="任务交互"."B区命令回复"."PLC回复命令号"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读命令号，供上位机校验防呆 |
| 24 | `Task.B.EchoPickCoordX` | `ns=3;s="任务交互"."B区命令回复"."接收X轴取料位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读取料 X 坐标 |
| 25 | `Task.B.EchoPickCoordY` | `ns=3;s="任务交互"."B区命令回复"."接收Y轴取料位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读取料 Y 坐标 |
| 26 | `Task.B.EchoPickCoordZ` | `ns=3;s="任务交互"."B区命令回复"."接收Z轴取料位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读取料 Z 坐标 |
| 27 | `Task.B.EchoPickCoordR` | `ns=3;s="任务交互"."B区命令回复"."接收R轴取料位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读取料 R 坐标 |
| 28 | `Task.B.EchoPrePlaceCoordX` | `ns=3;s="任务交互"."B区命令回复"."接收X轴预放位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读预放 X 坐标 |
| 29 | `Task.B.EchoPrePlaceCoordY` | `ns=3;s="任务交互"."B区命令回复"."接收Y轴预放位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读预放 Y 坐标 |
| 30 | `Task.B.EchoPrePlaceCoordZ` | `ns=3;s="任务交互"."B区命令回复"."接收Z轴预放位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读预放 Z 坐标 |
| 31 | `Task.B.EchoPrePlaceCoordR` | `ns=3;s="任务交互"."B区命令回复"."接收R轴预放位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读预放 R 坐标 |
| 32 | `Task.B.EchoTargetCoordX` | `ns=3;s="任务交互"."B区命令回复"."接收X轴目标位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读放料 X 坐标 |
| 33 | `Task.B.EchoTargetCoordY` | `ns=3;s="任务交互"."B区命令回复"."接收Y轴目标位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读放料 Y 坐标 |
| 34 | `Task.B.EchoTargetCoordZ` | `ns=3;s="任务交互"."B区命令回复"."接收Z轴目标位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读放料 Z 坐标 |
| 35 | `Task.B.EchoTargetCoordR` | `ns=3;s="任务交互"."B区命令回复"."接收R轴目标位坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读放料 R 坐标 |
| 36 | `Task.B.EchoBoxCode` | `ns=3;s="任务交互"."B区命令回复"."接收箱号"` | String | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读箱号防呆 |
| 37 | `Task.B.EchoPalletCode` | `ns=3;s="任务交互"."B区命令回复"."接收垛编号"` | String | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读垛号防呆 |
| 38 | `Task.B.EchoTargetLayer` | `ns=3;s="任务交互"."B区命令回复"."接收目标层数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读目标层数 |
| 39 | `Task.B.EchoTargetBox` | `ns=3;s="任务交互"."B区命令回复"."接收目标箱数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读目标箱数 |
| 40 | `Task.B.EchoTotalLayers` | `ns=3;s="任务交互"."B区命令回复"."接收目标总层数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读总层数 |
| 41 | `Task.B.EchoTotalBoxes` | `ns=3;s="任务交互"."B区命令回复"."接收目标总箱数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读总箱数 |
| 42 | `Task.B.EchoSuctionCups` | `ns=3;s="任务交互"."B区命令回复"."接收吸盘数量"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | PLC 镜像回读吸盘数 |
| 43 | `Task.B.TaskStatus` | `ns=3;s="任务交互"."B区命令回复"."PLC回复任务状态"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | 机械手动作状态: 10:取料完成, 20:放料完成, 30:取料失败 |
| 44 | `Task.B.ErrorCode` | `ns=3;s="任务交互"."B区命令回复"."PLC反馈错误"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | PLC 原始底层错误代码 (0: 无错误; 1~15 对应现场各轴与真空故障) |

## 2. 工作表二：上位机读写表
> 包含上位机在线看门狗（Watchdog）与 1~20 号垛台状态矩阵（A101~A110 为 1~10，B101~B110 为 11~20）。其中“垛状态”由 PLC 按物理托盘在位维护，DPS 只读，不再覆盖写入；其余五组数组仍由 DPS 输出。原始“托盘感应”点位仅作工程诊断，不参与业务判断。

### 2.1 上位机看门狗与 20 工位垛台状态矩阵

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Watchdog.Heartbeat` | `ns=3;s="上位机读写变量"."上位机在线状态"` | Int16 | WriteOnly | 公共共享 (ROBOT-01/02) | 上位机以 1Hz 频率写入心跳常数 1，证明上位机在线；PLC 毫秒级清零 |
| 2 | `PalletStation.1.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[1]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A101 当前垛编号 (STRING[10]) |
| 3 | `PalletStation.Statuses[1]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 1（工位 A101）；上位机只读整组后按索引取值 |
| 4 | `PalletStation.1.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[1]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A101 垛配方总层数 |
| 5 | `PalletStation.1.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[1]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A101 垛配方总箱数 |
| 6 | `PalletStation.1.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[1]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A101 实际已码层数 |
| 7 | `PalletStation.1.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[1]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A101 实际已码箱数 |
| 8 | `PalletStation.2.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[2]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A102 当前垛编号 (STRING[10]) |
| 9 | `PalletStation.Statuses[2]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 2（工位 A102）；上位机只读整组后按索引取值 |
| 10 | `PalletStation.2.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[2]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A102 垛配方总层数 |
| 11 | `PalletStation.2.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[2]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A102 垛配方总箱数 |
| 12 | `PalletStation.2.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[2]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A102 实际已码层数 |
| 13 | `PalletStation.2.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[2]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A102 实际已码箱数 |
| 14 | `PalletStation.3.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[3]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A103 当前垛编号 (STRING[10]) |
| 15 | `PalletStation.Statuses[3]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 3（工位 A103）；上位机只读整组后按索引取值 |
| 16 | `PalletStation.3.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[3]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A103 垛配方总层数 |
| 17 | `PalletStation.3.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[3]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A103 垛配方总箱数 |
| 18 | `PalletStation.3.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[3]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A103 实际已码层数 |
| 19 | `PalletStation.3.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[3]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A103 实际已码箱数 |
| 20 | `PalletStation.4.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[4]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A104 当前垛编号 (STRING[10]) |
| 21 | `PalletStation.Statuses[4]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 4（工位 A104）；上位机只读整组后按索引取值 |
| 22 | `PalletStation.4.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[4]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A104 垛配方总层数 |
| 23 | `PalletStation.4.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[4]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A104 垛配方总箱数 |
| 24 | `PalletStation.4.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[4]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A104 实际已码层数 |
| 25 | `PalletStation.4.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[4]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A104 实际已码箱数 |
| 26 | `PalletStation.5.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[5]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A105 当前垛编号 (STRING[10]) |
| 27 | `PalletStation.Statuses[5]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 5（工位 A105）；上位机只读整组后按索引取值 |
| 28 | `PalletStation.5.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[5]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A105 垛配方总层数 |
| 29 | `PalletStation.5.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[5]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A105 垛配方总箱数 |
| 30 | `PalletStation.5.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[5]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A105 实际已码层数 |
| 31 | `PalletStation.5.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[5]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A105 实际已码箱数 |
| 32 | `PalletStation.6.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[6]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A106 当前垛编号 (STRING[10]) |
| 33 | `PalletStation.Statuses[6]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 6（工位 A106）；上位机只读整组后按索引取值 |
| 34 | `PalletStation.6.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[6]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A106 垛配方总层数 |
| 35 | `PalletStation.6.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[6]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A106 垛配方总箱数 |
| 36 | `PalletStation.6.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[6]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A106 实际已码层数 |
| 37 | `PalletStation.6.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[6]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A106 实际已码箱数 |
| 38 | `PalletStation.7.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[7]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A107 当前垛编号 (STRING[10]) |
| 39 | `PalletStation.Statuses[7]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 7（工位 A107）；上位机只读整组后按索引取值 |
| 40 | `PalletStation.7.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[7]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A107 垛配方总层数 |
| 41 | `PalletStation.7.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[7]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A107 垛配方总箱数 |
| 42 | `PalletStation.7.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[7]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A107 实际已码层数 |
| 43 | `PalletStation.7.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[7]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A107 实际已码箱数 |
| 44 | `PalletStation.8.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[8]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A108 当前垛编号 (STRING[10]) |
| 45 | `PalletStation.Statuses[8]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 8（工位 A108）；上位机只读整组后按索引取值 |
| 46 | `PalletStation.8.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[8]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A108 垛配方总层数 |
| 47 | `PalletStation.8.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[8]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A108 垛配方总箱数 |
| 48 | `PalletStation.8.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[8]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A108 实际已码层数 |
| 49 | `PalletStation.8.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[8]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A108 实际已码箱数 |
| 50 | `PalletStation.9.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[9]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A109 当前垛编号 (STRING[10]) |
| 51 | `PalletStation.Statuses[9]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 9（工位 A109）；上位机只读整组后按索引取值 |
| 52 | `PalletStation.9.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[9]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A109 垛配方总层数 |
| 53 | `PalletStation.9.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[9]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A109 垛配方总箱数 |
| 54 | `PalletStation.9.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[9]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A109 实际已码层数 |
| 55 | `PalletStation.9.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[9]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A109 实际已码箱数 |
| 56 | `PalletStation.10.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[10]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A110 当前垛编号 (STRING[10]) |
| 57 | `PalletStation.Statuses[10]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 10（工位 A110）；上位机只读整组后按索引取值 |
| 58 | `PalletStation.10.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[10]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A110 垛配方总层数 |
| 59 | `PalletStation.10.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[10]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A110 垛配方总箱数 |
| 60 | `PalletStation.10.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[10]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A110 实际已码层数 |
| 61 | `PalletStation.10.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[10]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 A110 实际已码箱数 |
| 62 | `PalletStation.11.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[11]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B101 当前垛编号 (STRING[10]) |
| 63 | `PalletStation.Statuses[11]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 11（工位 B101）；上位机只读整组后按索引取值 |
| 64 | `PalletStation.11.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[11]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B101 垛配方总层数 |
| 65 | `PalletStation.11.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[11]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B101 垛配方总箱数 |
| 66 | `PalletStation.11.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[11]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B101 实际已码层数 |
| 67 | `PalletStation.11.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[11]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B101 实际已码箱数 |
| 68 | `PalletStation.12.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[12]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B102 当前垛编号 (STRING[10]) |
| 69 | `PalletStation.Statuses[12]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 12（工位 B102）；上位机只读整组后按索引取值 |
| 70 | `PalletStation.12.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[12]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B102 垛配方总层数 |
| 71 | `PalletStation.12.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[12]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B102 垛配方总箱数 |
| 72 | `PalletStation.12.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[12]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B102 实际已码层数 |
| 73 | `PalletStation.12.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[12]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B102 实际已码箱数 |
| 74 | `PalletStation.13.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[13]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B103 当前垛编号 (STRING[10]) |
| 75 | `PalletStation.Statuses[13]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 13（工位 B103）；上位机只读整组后按索引取值 |
| 76 | `PalletStation.13.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[13]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B103 垛配方总层数 |
| 77 | `PalletStation.13.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[13]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B103 垛配方总箱数 |
| 78 | `PalletStation.13.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[13]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B103 实际已码层数 |
| 79 | `PalletStation.13.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[13]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B103 实际已码箱数 |
| 80 | `PalletStation.14.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[14]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B104 当前垛编号 (STRING[10]) |
| 81 | `PalletStation.Statuses[14]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 14（工位 B104）；上位机只读整组后按索引取值 |
| 82 | `PalletStation.14.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[14]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B104 垛配方总层数 |
| 83 | `PalletStation.14.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[14]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B104 垛配方总箱数 |
| 84 | `PalletStation.14.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[14]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B104 实际已码层数 |
| 85 | `PalletStation.14.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[14]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B104 实际已码箱数 |
| 86 | `PalletStation.15.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[15]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B105 当前垛编号 (STRING[10]) |
| 87 | `PalletStation.Statuses[15]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 15（工位 B105）；上位机只读整组后按索引取值 |
| 88 | `PalletStation.15.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[15]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B105 垛配方总层数 |
| 89 | `PalletStation.15.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[15]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B105 垛配方总箱数 |
| 90 | `PalletStation.15.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[15]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B105 实际已码层数 |
| 91 | `PalletStation.15.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[15]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B105 实际已码箱数 |
| 92 | `PalletStation.16.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[16]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B106 当前垛编号 (STRING[10]) |
| 93 | `PalletStation.Statuses[16]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 16（工位 B106）；上位机只读整组后按索引取值 |
| 94 | `PalletStation.16.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[16]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B106 垛配方总层数 |
| 95 | `PalletStation.16.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[16]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B106 垛配方总箱数 |
| 96 | `PalletStation.16.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[16]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B106 实际已码层数 |
| 97 | `PalletStation.16.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[16]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B106 实际已码箱数 |
| 98 | `PalletStation.17.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[17]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B107 当前垛编号 (STRING[10]) |
| 99 | `PalletStation.Statuses[17]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 17（工位 B107）；上位机只读整组后按索引取值 |
| 100 | `PalletStation.17.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[17]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B107 垛配方总层数 |
| 101 | `PalletStation.17.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[17]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B107 垛配方总箱数 |
| 102 | `PalletStation.17.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[17]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B107 实际已码层数 |
| 103 | `PalletStation.17.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[17]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B107 实际已码箱数 |
| 104 | `PalletStation.18.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[18]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B108 当前垛编号 (STRING[10]) |
| 105 | `PalletStation.Statuses[18]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 18（工位 B108）；上位机只读整组后按索引取值 |
| 106 | `PalletStation.18.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[18]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B108 垛配方总层数 |
| 107 | `PalletStation.18.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[18]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B108 垛配方总箱数 |
| 108 | `PalletStation.18.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[18]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B108 实际已码层数 |
| 109 | `PalletStation.18.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[18]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B108 实际已码箱数 |
| 110 | `PalletStation.19.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[19]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B109 当前垛编号 (STRING[10]) |
| 111 | `PalletStation.Statuses[19]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 19（工位 B109）；上位机只读整组后按索引取值 |
| 112 | `PalletStation.19.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[19]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B109 垛配方总层数 |
| 113 | `PalletStation.19.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[19]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B109 垛配方总箱数 |
| 114 | `PalletStation.19.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[19]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B109 实际已码层数 |
| 115 | `PalletStation.19.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[19]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B109 实际已码箱数 |
| 116 | `PalletStation.20.PalletCode` | `ns=3;s="上位机读写变量"."垛编号"[20]` | String | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B110 当前垛编号 (STRING[10]) |
| 117 | `PalletStation.Statuses[20]` | `ns=3;s="上位机读写变量"."垛状态"` | Boolean[] | ReadOnly | 公共共享 (ROBOT-01/02) | 整组垛状态数组下标 20（工位 B110）；上位机只读整组后按索引取值 |
| 118 | `PalletStation.20.TotalLayers` | `ns=3;s="上位机读写变量"."垛总层数"[20]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B110 垛配方总层数 |
| 119 | `PalletStation.20.TotalBoxes` | `ns=3;s="上位机读写变量"."垛总箱数"[20]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B110 垛配方总箱数 |
| 120 | `PalletStation.20.CurrentLayer` | `ns=3;s="上位机读写变量"."垛当前层数"[20]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B110 实际已码层数 |
| 121 | `PalletStation.20.CurrentBox` | `ns=3;s="上位机读写变量"."垛当前箱数"[20]` | Int32 | WriteOnly | 公共共享 (ROBOT-01/02) | 工位 B110 实际已码箱数 |

## 2.2 抓取位（3028 / 3032）到位握手

> 抓取位是**输送线点位**，不是托盘工位号：`3028` 属 A 区（上层，机械手 A），`3032` 属 B 区（下层，机械手 B）。
> 两者的 `DataReady` 与 `PickRequest` 必须按**同工位、同到位周期**汇合，才允许启动该箱的机械手循环。

| 语义 | 3028（A 区） | 3032（B 区） | 方向 | DPS 处置 |
| --- | --- | --- | --- | --- |
| 本轮数据可读 | `Station3028.DataReady` | `Station3032.DataReady` | PLC→DPS | 读取箱号、尺寸、重量及本站已定义质量字段，落库本轮数据 |
| 数据接收确认 | `Station3028.DataAck` | `Station3032.DataAck` | DPS→PLC | 数据落库成功后才置位；与本轮周期绑定 |
| 取料请求 | `Station3028.PickRequest` | `Station3032.PickRequest` | PLC→DPS | 与本轮数据汇合后建单；数据未就绪、箱号不符或周期不符则停在派发前 |
| 取料完成 | `Station3028.PickDone` | `Station3032.PickDone` | DPS→PLC | **只在机械手持箱事实提交之后**置位，避免机器人夹稳前放行 |
| 品质标识 | `Station3028.QualityFlag` | `Station3032.WriteQualityFlag` | DPS→PLC | 先写品质，再写 `PickDone` 提交标志 |
| 握手复位 | 同上两点位清零 | 同上两点位清零 | DPS→PLC | 按 `DataReady` / `PickRequest` 分别收尾，详见下方约束 5 |

**执行约束**

1. 同一轮 `DataReady`/`PickRequest` 的重复高电平、重复通知与重订阅只产生**一个**取料任务。
2. 上一轮的到位数据不得被下一箱复用；新箱必须关联新的到位周期。
3. 持箱事实提交后，正常回写和恢复补写都要核对活动周期、原箱号、新鲜实物条码和当前请求。归属一致才向输送线回写 `PickDone`，再撤销本区机械手的 `Request`。只有新鲜且质量良好的 `ReplyRequest=false` 回读才能确认通道可复用。复位超时保留持箱事实并提供恢复入口。重启前仍在队列中的取放料和抓取位握手指令必须重新准入。
4. `TaskStatus 30` 按取料失败处理；镜像不符、错误码、断线或超时时记录最后可证明的阶段。
5. **两路信号共用同一工位级到位周期**：`DataReady` 与 `PickRequest` 是同一工位的不同信号点位，必须归一为同一个到位周期标识；任一先到都等待另一项，任一路下降沿只收尾自己的握手。输送线确认接收后会撤销 `DataReady`，此时只解除 `DataAck`，不得结案整个周期，否则取料请求会读到已关闭的周期。
6. **本轮请求在取料任务落库后才算消费**：机械手忙碌被拒时本轮请求保持待取，重放可继续；只有任务确实提交成功才推进为已派发。
7. **放料前复核**。机械手状态 `10` 只携带任务与区域，取料任务保存本轮到位点位与周期。通道复位确认后，DPS 再核对托盘周期、箱位、工位联锁和标定。原目标失效时在同区重新选择；没有可用目标时保留持箱并提示恢复。
8. **续派信号必须绑定具体任务**：续派只带区域会让同区第二箱命中第一箱的幂等命令记录；信号须携带取料任务、到位周期与纸箱号，执行时核对任务已完成、放料任务属于同一纸箱才下发。
9. **PLC 保持高电平期间需要主动重试**：`DataReady` 与 `PickRequest` 之间、以及机械手忙碌被拒后都不会再有边沿通知；订阅侧按工位读取未结案周期并周期重试，重试信号携带递增序号以区别于首次身份。重启时除高电平检查点外，还要从库中恢复该工位未关闭的到位周期。
10. **机械手占用按执行域整体判定**：取/放料任务的未终结状态与本区持箱事实（`HeldByRobot`、`Placing` 以及放料失败未确认释放）任一成立即视为占用。取料任务完成到放料任务提交之间纸箱仍在机械手上，仅凭任务状态会误判为空闲；占用必须能从持久化事实恢复，重启后不得放行第二条命令 `5`。
11. **恢复放料复用同一通道准入**：恢复路径不得直接构造命令 `15`。必须先关联原箱号、执行区、取料任务与到位周期，按第 3 条补写/核对输送线回写并确认机械手请求撤销与 `ReplyRequest=false`；缺执行区时阻断，不默认回退 A 区。原放料任务已派发但结果未知时先对账，禁止直接重发。

---

## 3. 工作表三：PLC状态变量表
> 包含机械手在线状态、运行状态、四轴实时物理坐标、当前码垛进度、A/B区各 100 位停机/警告报警位数组及模态弹窗。
> **正交分区原则**：西门子 S7-1500 PLC 在物理数据块上严格分立为【读取A区变量】与【读取B区变量】，二层 A 区与一层 B 区物理升降标高及机械手状态完全独立自治，严禁归为 Common 公共共享。点位标准 Key 显式赋予 `.A.` / `.B.` 正交标识；设备私有上下文保留无区属别名兼容已有运行时通道。
>
> **现场 PLC 实态与设计规范说明**：在现场西门子 PLC 早期抓取脚本（如 `0030` 迁移记录）中，曾因现场西门子 PLC 工程在调试初期仅编译了 B 区结构体，导致物理节点空间只暴露了 `读取B区变量`。系统设计与点位规范严格遵循设计真实意图：A 区专属状态在 PLC 侧必然对应 `"PLC状态变量"."读取A区变量"`，B 区专属状态对应 `"PLC状态变量"."读取B区变量"`。DPS 运行时与设备仿真器同时具备中间结构体别名自动解析与降级容错能力，既确保架构 100% 物理真实，又具备工控级防御性鲁棒机制。

### 3.1 A区 PLC 状态变量、实时坐标与报警

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Status.A.Online` | `ns=3;s="PLC状态变量"."读取A区变量"."机械手在线状态"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区机械手在线状态 (0: 离线, 1: 在线) |
| 2 | `Status.A.RunState` | `ns=3;s="PLC状态变量"."读取A区变量"."机械手运行状态"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | A区机械手运行状态机编码 (待机/作业中/故障) |
| 3 | `Position.A.ActualX` | `ns=3;s="PLC状态变量"."读取A区变量"."X轴当前坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | A区机械手 X 轴实时物理反馈坐标 (mm) |
| 4 | `Position.A.ActualY` | `ns=3;s="PLC状态变量"."读取A区变量"."Y轴当前坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | A区机械手 Y 轴实时物理反馈坐标 (mm) |
| 5 | `Position.A.ActualZ` | `ns=3;s="PLC状态变量"."读取A区变量"."Z轴当前坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | A区机械手 Z 轴实时物理反馈坐标 (mm) |
| 6 | `Position.A.ActualR` | `ns=3;s="PLC状态变量"."读取A区变量"."R轴当前坐标"` | Double | ReadOnly | ROBOT-01 (二层A区) | A区机械手 R 轴实时物理反馈旋转角 (°) |
| 7 | `Pallet.A.CurrentCode` | `ns=3;s="PLC状态变量"."读取A区变量"."当前码垛编号"` | String | ReadOnly | ROBOT-01 (二层A区) | A区当前作业托盘垛编号 |
| 8 | `Pallet.A.CurrentTotalLayers` | `ns=3;s="PLC状态变量"."读取A区变量"."当前垛总层数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | A区当前垛总层数 |
| 9 | `Pallet.A.CurrentTotalBoxes` | `ns=3;s="PLC状态变量"."读取A区变量"."当前垛总箱数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | A区当前垛总箱数 |
| 10 | `Pallet.A.CurrentLayer` | `ns=3;s="PLC状态变量"."读取A区变量"."当前码层数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | A区当前实时已码层数 |
| 11 | `Pallet.A.CurrentBox` | `ns=3;s="PLC状态变量"."读取A区变量"."当前码箱数"` | Int32 | ReadOnly | ROBOT-01 (二层A区) | A区当前实时已码箱数 |
| 12 | `Status.A.CurrentBoxCode` | `ns=3;s="PLC状态变量"."A区机械手当前箱号"` | String | ReadOnly | ROBOT-01 (二层A区) | A区夹爪当前抓取的箱号 (STRING[40]) |
| 13 | `Alarm.A.StopAlarms` | `ns=3;s="PLC状态变量"."A区停机报警"` | Array[0..100] of Bool | ReadOnly | ROBOT-01 (二层A区) | A区 100 位严重停机故障报警位数组 |
| 14 | `Alarm.A.WarningAlarms` | `ns=3;s="PLC状态变量"."A区警告报警"` | Array[0..100] of Bool | ReadOnly | ROBOT-01 (二层A区) | A区 100 位次要提醒警告报警位数组 |
| 15 | `Alarm.A.Dialog` | `ns=3;s="PLC状态变量"."A区报警弹窗"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | PLC 触发不可遮挡模态弹窗请求 |
| 16 | `Alarm.A.ConfirmBtn` | `ns=3;s="PLC状态变量"."A区报警弹窗是按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | 操作员在弹窗点击【是/确认】回传脉冲 |
| 17 | `Alarm.A.CancelBtn` | `ns=3;s="PLC状态变量"."A区报警弹窗否按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | 操作员在弹窗点击【否/取消】回传脉冲 |

### 3.2 B区 PLC 状态变量、实时坐标与报警

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Status.B.Online` | `ns=3;s="PLC状态变量"."读取B区变量"."机械手在线状态"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区机械手在线状态 (0: 离线, 1: 在线) |
| 2 | `Status.B.RunState` | `ns=3;s="PLC状态变量"."读取B区变量"."机械手运行状态"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | B区机械手运行状态机编码 (待机/作业中/故障) |
| 3 | `Position.B.ActualX` | `ns=3;s="PLC状态变量"."读取B区变量"."X轴当前坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | B区机械手 X 轴实时物理反馈坐标 (mm) |
| 4 | `Position.B.ActualY` | `ns=3;s="PLC状态变量"."读取B区变量"."Y轴当前坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | B区机械手 Y 轴实时物理反馈坐标 (mm) |
| 5 | `Position.B.ActualZ` | `ns=3;s="PLC状态变量"."读取B区变量"."Z轴当前坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | B区机械手 Z 轴实时物理反馈坐标 (mm) |
| 6 | `Position.B.ActualR` | `ns=3;s="PLC状态变量"."读取B区变量"."R轴当前坐标"` | Double | ReadOnly | ROBOT-02 (一层B区) | B区机械手 R 轴实时物理反馈旋转角 (°) |
| 7 | `Pallet.B.CurrentCode` | `ns=3;s="PLC状态变量"."读取B区变量"."当前码垛编号"` | String | ReadOnly | ROBOT-02 (一层B区) | B区当前作业托盘垛编号 |
| 8 | `Pallet.B.CurrentTotalLayers` | `ns=3;s="PLC状态变量"."读取B区变量"."当前垛总层数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | B区当前垛总层数 |
| 9 | `Pallet.B.CurrentTotalBoxes` | `ns=3;s="PLC状态变量"."读取B区变量"."当前垛总箱数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | B区当前垛总箱数 |
| 10 | `Pallet.B.CurrentLayer` | `ns=3;s="PLC状态变量"."读取B区变量"."当前码层数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | B区当前实时已码层数 |
| 11 | `Pallet.B.CurrentBox` | `ns=3;s="PLC状态变量"."读取B区变量"."当前码箱数"` | Int32 | ReadOnly | ROBOT-02 (一层B区) | B区当前实时已码箱数 |
| 12 | `Status.B.CurrentBoxCode` | `ns=3;s="PLC状态变量"."B区机械手当前箱号"` | String | ReadOnly | ROBOT-02 (一层B区) | B区夹爪当前抓取的箱号 (STRING[40]) |
| 13 | `Alarm.B.StopAlarms` | `ns=3;s="PLC状态变量"."B区停机报警"` | Array[0..100] of Bool | ReadOnly | ROBOT-02 (一层B区) | B区 100 位严重停机故障报警位数组 |
| 14 | `Alarm.B.WarningAlarms` | `ns=3;s="PLC状态变量"."B区警告报警"` | Array[0..100] of Bool | ReadOnly | ROBOT-02 (一层B区) | B区 100 位次要提醒警告报警位数组 |
| 15 | `Alarm.B.Dialog` | `ns=3;s="PLC状态变量"."B区报警弹窗"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | PLC 触发不可遮挡模态弹窗请求 |
| 16 | `Alarm.B.ConfirmBtn` | `ns=3;s="PLC状态变量"."B区报警弹窗是按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | 操作员在弹窗点击【是/确认】回传脉冲 |
| 17 | `Alarm.B.CancelBtn` | `ns=3;s="PLC状态变量"."B区报警弹窗否按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | 操作员在弹窗点击【否/取消】回传脉冲 |

## 4. 工作表四：HMI读写表
> 包含 A/B 区现场物理数字量输入 (%I) 与输出 (%Q)、8 轴运动控制定位参数、以及手动调试寸动/连续点动、吸盘控制、流程复位与轴使能。

### 4.1 A区物理数字量输入 (IO.A.Input.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.A.Input.Start` | %I0.0 | `ns=3;s="A区启动按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区控制柜现场启动按钮 |
| 2 | `IO.A.Input.Stop` | %I0.1 | `ns=3;s="A区停止按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区控制柜现场停止按钮 |
| 3 | `IO.A.Input.EmergencyStop` | %I0.2 | `ns=3;s="A区急停按钮1"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区现场物理急停按钮 (0: 断开停机, 1: 正常闭合) |
| 4 | `IO.A.Input.AlarmReset` | %I0.3 | `ns=3;s="A区报警复位"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区控制柜现场报警复位按钮 |
| 5 | `IO.A.Input.Interlock` | %I0.4 | `ns=3;s="A区连锁输入"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区安全围栏安全门开关连锁 (1: 门闭合, 0: 门开阻断) |
| 6 | `IO.A.Input.CameraAlarm` | %I0.5 | `ns=3;s="A区相机检测报警"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区扫码相机异常报警输入 |
| 7 | `IO.A.Input.Spare1` | %I0.6 | `ns=3;s="A区急停按钮2"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | 备用输入 1 |
| 8 | `IO.A.Input.Spare2` | %I0.7 | `ns=3;s="A区输入备用2"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | 备用输入 2 |
| 9 | `IO.A.Input.Spare3` | %I1.0 | `ns=3;s="A区输入备用3"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | 备用输入 3 |
| 10 | `IO.A.Input.MaterialPresent` | %I1.1 | `ns=3;s="A区取料感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区取料输送线工件在位光电检测 |
| 11 | `IO.A.Input.MaterialPress1` | %I1.2 | `ns=3;s="A区取料下压感应1"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区取料下压防碰撞行程开关 1 |
| 12 | `IO.A.Input.MaterialPress2` | %I1.3 | `ns=3;s="A区取料下压感应2"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A区取料下压防碰撞行程开关 2 |
| 13 | `IO.A.Input.A101.Confirm` | %I1.4~%I4.1 | `ns=3;s="A101确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A101 工位现场人工确认按钮 |
| 14 | `IO.A.Input.A101.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A101清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A101 工位现场人工清托按钮 |
| 15 | `IO.A.Input.A101.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A101托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A101 工位物理托盘在位光电检测 |
| 16 | `IO.A.Input.A102.Confirm` | %I1.4~%I4.1 | `ns=3;s="A102确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A102 工位现场人工确认按钮 |
| 17 | `IO.A.Input.A102.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A102清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A102 工位现场人工清托按钮 |
| 18 | `IO.A.Input.A102.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A102托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A102 工位物理托盘在位光电检测 |
| 19 | `IO.A.Input.A103.Confirm` | %I1.4~%I4.1 | `ns=3;s="A103确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A103 工位现场人工确认按钮 |
| 20 | `IO.A.Input.A103.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A103清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A103 工位现场人工清托按钮 |
| 21 | `IO.A.Input.A103.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A103托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A103 工位物理托盘在位光电检测 |
| 22 | `IO.A.Input.A104.Confirm` | %I1.4~%I4.1 | `ns=3;s="A104确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A104 工位现场人工确认按钮 |
| 23 | `IO.A.Input.A104.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A104清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A104 工位现场人工清托按钮 |
| 24 | `IO.A.Input.A104.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A104托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A104 工位物理托盘在位光电检测 |
| 25 | `IO.A.Input.A105.Confirm` | %I1.4~%I4.1 | `ns=3;s="A105确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A105 工位现场人工确认按钮 |
| 26 | `IO.A.Input.A105.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A105清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A105 工位现场人工清托按钮 |
| 27 | `IO.A.Input.A105.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A105托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A105 工位物理托盘在位光电检测 |
| 28 | `IO.A.Input.A106.Confirm` | %I1.4~%I4.1 | `ns=3;s="A106确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A106 工位现场人工确认按钮 |
| 29 | `IO.A.Input.A106.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A106清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A106 工位现场人工清托按钮 |
| 30 | `IO.A.Input.A106.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A106托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A106 工位物理托盘在位光电检测 |
| 31 | `IO.A.Input.A107.Confirm` | %I1.4~%I4.1 | `ns=3;s="A107确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A107 工位现场人工确认按钮 |
| 32 | `IO.A.Input.A107.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A107清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A107 工位现场人工清托按钮 |
| 33 | `IO.A.Input.A107.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A107托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A107 工位物理托盘在位光电检测 |
| 34 | `IO.A.Input.A108.Confirm` | %I1.4~%I4.1 | `ns=3;s="A108确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A108 工位现场人工确认按钮 |
| 35 | `IO.A.Input.A108.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A108清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A108 工位现场人工清托按钮 |
| 36 | `IO.A.Input.A108.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A108托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A108 工位物理托盘在位光电检测 |
| 37 | `IO.A.Input.A109.Confirm` | %I1.4~%I4.1 | `ns=3;s="A109确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A109 工位现场人工确认按钮 |
| 38 | `IO.A.Input.A109.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A109清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A109 工位现场人工清托按钮 |
| 39 | `IO.A.Input.A109.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A109托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A109 工位物理托盘在位光电检测 |
| 40 | `IO.A.Input.A110.Confirm` | %I1.4~%I4.1 | `ns=3;s="A110确认按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A110 工位现场人工确认按钮 |
| 41 | `IO.A.Input.A110.ClearPallet` | %I1.5~%I4.2 | `ns=3;s="A110清托按钮"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A110 工位现场人工清托按钮 |
| 42 | `IO.A.Input.A110.PalletPresent` | %I1.6~%I4.3 | `ns=3;s="A110托盘感应"` | Boolean | ReadOnly | ROBOT-01 (二层A区) | A110 工位物理托盘在位光电检测 |

### 4.2 B区物理数字量输入 (IO.B.Input.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.B.Input.Start` | %I10.0 | `ns=3;s="B区启动按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区控制柜现场启动按钮 |
| 2 | `IO.B.Input.Stop` | %I10.1 | `ns=3;s="B区停止按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区控制柜现场停止按钮 |
| 3 | `IO.B.Input.EmergencyStop` | %I10.2 | `ns=3;s="B区急停按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区现场物理急停按钮 (0: 断开停机, 1: 正常闭合) |
| 4 | `IO.B.Input.AlarmReset` | %I10.3 | `ns=3;s="B区报警复位"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区控制柜现场报警复位按钮 |
| 5 | `IO.B.Input.Interlock` | %I10.4 | `ns=3;s="B区连锁输入"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区安全围栏安全门开关连锁 (1: 门闭合, 0: 门开阻断) |
| 6 | `IO.B.Input.CameraAlarm` | %I10.5 | `ns=3;s="B区相机检测报警"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区扫码相机异常报警输入 |
| 7 | `IO.B.Input.Spare1` | %I10.6 | `ns=3;s="B区输入备用1"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | 备用输入 1 |
| 8 | `IO.B.Input.Spare2` | %I10.7 | `ns=3;s="B区输入备用2"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | 备用输入 2 |
| 9 | `IO.B.Input.Spare3` | %I11.0 | `ns=3;s="B区输入备用3"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | 备用输入 3 |
| 10 | `IO.B.Input.MaterialPresent` | %I11.1 | `ns=3;s="B区取料感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区取料输送线工件在位光电检测 |
| 11 | `IO.B.Input.MaterialPress1` | %I11.2 | `ns=3;s="B区取料下压感应1"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区取料下压防碰撞行程开关 1 |
| 12 | `IO.B.Input.MaterialPress2` | %I11.3 | `ns=3;s="B区取料下压感应2"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B区取料下压防碰撞行程开关 2 |
| 13 | `IO.B.Input.B101.Confirm` | %I11.4~%I14.1 | `ns=3;s="B101确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B101 工位现场人工确认按钮 |
| 14 | `IO.B.Input.B101.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B101清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B101 工位现场人工清托按钮 |
| 15 | `IO.B.Input.B101.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B101托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B101 工位物理托盘在位光电检测 |
| 16 | `IO.B.Input.B102.Confirm` | %I11.4~%I14.1 | `ns=3;s="B102确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B102 工位现场人工确认按钮 |
| 17 | `IO.B.Input.B102.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B102清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B102 工位现场人工清托按钮 |
| 18 | `IO.B.Input.B102.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B102托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B102 工位物理托盘在位光电检测 |
| 19 | `IO.B.Input.B103.Confirm` | %I11.4~%I14.1 | `ns=3;s="B103确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B103 工位现场人工确认按钮 |
| 20 | `IO.B.Input.B103.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B103清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B103 工位现场人工清托按钮 |
| 21 | `IO.B.Input.B103.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B103托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B103 工位物理托盘在位光电检测 |
| 22 | `IO.B.Input.B104.Confirm` | %I11.4~%I14.1 | `ns=3;s="B104确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B104 工位现场人工确认按钮 |
| 23 | `IO.B.Input.B104.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B104清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B104 工位现场人工清托按钮 |
| 24 | `IO.B.Input.B104.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B104托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B104 工位物理托盘在位光电检测 |
| 25 | `IO.B.Input.B105.Confirm` | %I11.4~%I14.1 | `ns=3;s="B105确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B105 工位现场人工确认按钮 |
| 26 | `IO.B.Input.B105.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B105清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B105 工位现场人工清托按钮 |
| 27 | `IO.B.Input.B105.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B105托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B105 工位物理托盘在位光电检测 |
| 28 | `IO.B.Input.B106.Confirm` | %I11.4~%I14.1 | `ns=3;s="B106确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B106 工位现场人工确认按钮 |
| 29 | `IO.B.Input.B106.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B106清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B106 工位现场人工清托按钮 |
| 30 | `IO.B.Input.B106.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B106托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B106 工位物理托盘在位光电检测 |
| 31 | `IO.B.Input.B107.Confirm` | %I11.4~%I14.1 | `ns=3;s="B107确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B107 工位现场人工确认按钮 |
| 32 | `IO.B.Input.B107.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B107清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B107 工位现场人工清托按钮 |
| 33 | `IO.B.Input.B107.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B107托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B107 工位物理托盘在位光电检测 |
| 34 | `IO.B.Input.B108.Confirm` | %I11.4~%I14.1 | `ns=3;s="B108确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B108 工位现场人工确认按钮 |
| 35 | `IO.B.Input.B108.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B108清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B108 工位现场人工清托按钮 |
| 36 | `IO.B.Input.B108.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B108托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B108 工位物理托盘在位光电检测 |
| 37 | `IO.B.Input.B109.Confirm` | %I11.4~%I14.1 | `ns=3;s="B109确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B109 工位现场人工确认按钮 |
| 38 | `IO.B.Input.B109.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B109清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B109 工位现场人工清托按钮 |
| 39 | `IO.B.Input.B109.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B109托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B109 工位物理托盘在位光电检测 |
| 40 | `IO.B.Input.B110.Confirm` | %I11.4~%I14.1 | `ns=3;s="B110确认按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B110 工位现场人工确认按钮 |
| 41 | `IO.B.Input.B110.ClearPallet` | %I11.5~%I14.2 | `ns=3;s="B110清托按钮"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B110 工位现场人工清托按钮 |
| 42 | `IO.B.Input.B110.PalletPresent` | %I11.6~%I14.3 | `ns=3;s="B110托盘感应"` | Boolean | ReadOnly | ROBOT-02 (一层B区) | B110 工位物理托盘在位光电检测 |

### 4.3 A区物理数字量输出 (IO.A.Output.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.A.Output.GreenLight` | %Q0.0 | `ns=3;s="A区绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机顶三色灯 · 绿灯 (运行正常) |
| 2 | `IO.A.Output.YellowLight` | %Q0.1 | `ns=3;s="A区黄灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机顶三色灯 · 黄灯 (待机/警告) |
| 3 | `IO.A.Output.RedLight` | %Q0.2 | `ns=3;s="A区红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机顶三色灯 · 红灯 (停机报警) |
| 4 | `IO.A.Output.Buzzer` | %Q0.3 | `ns=3;s="A区蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区声光报警器蜂鸣输出 |
| 5 | `IO.A.Output.Interlock` | %Q0.4 | `ns=3;s="A区连锁输出"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区安全回路外部联动继电器输出 |
| 6 | `IO.A.Output.Spare1` | %Q0.5 | `ns=3;s="A区启动按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区启动按钮背光指示灯 |
| 7 | `IO.A.Output.Robot.Vacuum1` | %Q6.0 | `ns=3;s="机械手A吸盘1真空"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机械手吸盘 1 真空发生器电磁阀 |
| 8 | `IO.A.Output.Robot.BreakVacuum1` | %Q6.1 | `ns=3;s="机械手A吸盘1破真空"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机械手吸盘 1 正压吹气破真空电磁阀 |
| 9 | `IO.A.Output.Robot.Vacuum2` | %Q6.2 | `ns=3;s="机械手A吸盘2真空"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机械手吸盘 2 真空发生器电磁阀 |
| 10 | `IO.A.Output.Robot.BreakVacuum2` | %Q6.3 | `ns=3;s="机械手A吸盘2破真空"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机械手吸盘 2 正压吹气破真空电磁阀 |
| 11 | `IO.A.Output.Robot.Vacuum3` | %Q6.4 | `ns=3;s="机械手A吸盘3真空"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机械手吸盘 3 真空发生器电磁阀 |
| 12 | `IO.A.Output.Robot.BreakVacuum3` | %Q6.5 | `ns=3;s="机械手A吸盘3破真空"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区机械手吸盘 3 正压吹气破真空电磁阀 |
| 13 | `IO.A.Output.A101.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A101绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A101 工位绿灯 (允许进料作业) |
| 14 | `IO.A.Output.A101.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A101红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A101 工位红灯 (满垛待叉取/停机) |
| 15 | `IO.A.Output.A101.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A101蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A101 工位声光报警蜂鸣器 |
| 16 | `IO.A.Output.A101.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A101按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A101 工位按钮指示背光 |
| 17 | `IO.A.Output.A102.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A102绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A102 工位绿灯 (允许进料作业) |
| 18 | `IO.A.Output.A102.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A102红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A102 工位红灯 (满垛待叉取/停机) |
| 19 | `IO.A.Output.A102.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A102蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A102 工位声光报警蜂鸣器 |
| 20 | `IO.A.Output.A102.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A102按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A102 工位按钮指示背光 |
| 21 | `IO.A.Output.A103.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A103绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A103 工位绿灯 (允许进料作业) |
| 22 | `IO.A.Output.A103.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A103红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A103 工位红灯 (满垛待叉取/停机) |
| 23 | `IO.A.Output.A103.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A103蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A103 工位声光报警蜂鸣器 |
| 24 | `IO.A.Output.A103.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A103按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A103 工位按钮指示背光 |
| 25 | `IO.A.Output.A104.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A104绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A104 工位绿灯 (允许进料作业) |
| 26 | `IO.A.Output.A104.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A104红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A104 工位红灯 (满垛待叉取/停机) |
| 27 | `IO.A.Output.A104.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A104蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A104 工位声光报警蜂鸣器 |
| 28 | `IO.A.Output.A104.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A104按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A104 工位按钮指示背光 |
| 29 | `IO.A.Output.A105.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A105绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A105 工位绿灯 (允许进料作业) |
| 30 | `IO.A.Output.A105.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A105红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A105 工位红灯 (满垛待叉取/停机) |
| 31 | `IO.A.Output.A105.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A105蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A105 工位声光报警蜂鸣器 |
| 32 | `IO.A.Output.A105.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A105按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A105 工位按钮指示背光 |
| 33 | `IO.A.Output.A106.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A106绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A106 工位绿灯 (允许进料作业) |
| 34 | `IO.A.Output.A106.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A106红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A106 工位红灯 (满垛待叉取/停机) |
| 35 | `IO.A.Output.A106.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A106蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A106 工位声光报警蜂鸣器 |
| 36 | `IO.A.Output.A106.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A106按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A106 工位按钮指示背光 |
| 37 | `IO.A.Output.A107.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A107绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A107 工位绿灯 (允许进料作业) |
| 38 | `IO.A.Output.A107.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A107红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A107 工位红灯 (满垛待叉取/停机) |
| 39 | `IO.A.Output.A107.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A107蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A107 工位声光报警蜂鸣器 |
| 40 | `IO.A.Output.A107.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A107按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A107 工位按钮指示背光 |
| 41 | `IO.A.Output.A108.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A108绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A108 工位绿灯 (允许进料作业) |
| 42 | `IO.A.Output.A108.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A108红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A108 工位红灯 (满垛待叉取/停机) |
| 43 | `IO.A.Output.A108.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A108蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A108 工位声光报警蜂鸣器 |
| 44 | `IO.A.Output.A108.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A108按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A108 工位按钮指示背光 |
| 45 | `IO.A.Output.A109.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A109绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A109 工位绿灯 (允许进料作业) |
| 46 | `IO.A.Output.A109.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A109红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A109 工位红灯 (满垛待叉取/停机) |
| 47 | `IO.A.Output.A109.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A109蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A109 工位声光报警蜂鸣器 |
| 48 | `IO.A.Output.A109.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A109按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A109 工位按钮指示背光 |
| 49 | `IO.A.Output.A110.GreenLight` | %Q1.0~%Q4.3 | `ns=3;s="A110绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A110 工位绿灯 (允许进料作业) |
| 50 | `IO.A.Output.A110.RedLight` | %Q1.1~%Q4.4 | `ns=3;s="A110红灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A110 工位红灯 (满垛待叉取/停机) |
| 51 | `IO.A.Output.A110.Buzzer` | %Q1.2~%Q4.5 | `ns=3;s="A110蜂鸣器"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A110 工位声光报警蜂鸣器 |
| 52 | `IO.A.Output.A110.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=3;s="A110按钮绿灯"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A110 工位按钮指示背光 |

### 4.4 B区物理数字量输出 (IO.B.Output.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.B.Output.GreenLight` | %Q10.0 | `ns=3;s="B区绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机顶三色灯 · 绿灯 (运行正常) |
| 2 | `IO.B.Output.YellowLight` | %Q10.1 | `ns=3;s="B区黄灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机顶三色灯 · 黄灯 (待机/警告) |
| 3 | `IO.B.Output.RedLight` | %Q10.2 | `ns=3;s="B区红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机顶三色灯 · 红灯 (停机报警) |
| 4 | `IO.B.Output.Buzzer` | %Q10.3 | `ns=3;s="B区蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区声光报警器蜂鸣输出 |
| 5 | `IO.B.Output.Interlock` | %Q10.4 | `ns=3;s="B区连锁输出"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区安全回路外部联动继电器输出 |
| 6 | `IO.B.Output.Spare1` | %Q10.5 | `ns=3;s="B区启动按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区启动按钮背光指示灯 |
| 7 | `IO.B.Output.Robot.Vacuum1` | %Q16.0 | `ns=3;s="机械手B吸盘1真空"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机械手吸盘 1 真空发生器电磁阀 |
| 8 | `IO.B.Output.Robot.BreakVacuum1` | %Q16.1 | `ns=3;s="机械手B吸盘1破真空"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机械手吸盘 1 正压吹气破真空电磁阀 |
| 9 | `IO.B.Output.Robot.Vacuum2` | %Q16.2 | `ns=3;s="机械手B吸盘2真空"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机械手吸盘 2 真空发生器电磁阀 |
| 10 | `IO.B.Output.Robot.BreakVacuum2` | %Q16.3 | `ns=3;s="机械手B吸盘2破真空"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机械手吸盘 2 正压吹气破真空电磁阀 |
| 11 | `IO.B.Output.Robot.Vacuum3` | %Q16.4 | `ns=3;s="机械手B吸盘3真空"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机械手吸盘 3 真空发生器电磁阀 |
| 12 | `IO.B.Output.Robot.BreakVacuum3` | %Q16.5 | `ns=3;s="机械手B吸盘3破真空"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区机械手吸盘 3 正压吹气破真空电磁阀 |
| 13 | `IO.B.Output.B101.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B101绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B101 工位绿灯 (允许进料作业) |
| 14 | `IO.B.Output.B101.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B101红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B101 工位红灯 (满垛待叉取/停机) |
| 15 | `IO.B.Output.B101.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B101蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B101 工位声光报警蜂鸣器 |
| 16 | `IO.B.Output.B101.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B101按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B101 工位按钮指示背光 |
| 17 | `IO.B.Output.B102.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B102绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B102 工位绿灯 (允许进料作业) |
| 18 | `IO.B.Output.B102.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B102红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B102 工位红灯 (满垛待叉取/停机) |
| 19 | `IO.B.Output.B102.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B102蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B102 工位声光报警蜂鸣器 |
| 20 | `IO.B.Output.B102.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B102按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B102 工位按钮指示背光 |
| 21 | `IO.B.Output.B103.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B103绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B103 工位绿灯 (允许进料作业) |
| 22 | `IO.B.Output.B103.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B103红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B103 工位红灯 (满垛待叉取/停机) |
| 23 | `IO.B.Output.B103.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B103蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B103 工位声光报警蜂鸣器 |
| 24 | `IO.B.Output.B103.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B103按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B103 工位按钮指示背光 |
| 25 | `IO.B.Output.B104.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B104绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B104 工位绿灯 (允许进料作业) |
| 26 | `IO.B.Output.B104.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B104红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B104 工位红灯 (满垛待叉取/停机) |
| 27 | `IO.B.Output.B104.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B104蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B104 工位声光报警蜂鸣器 |
| 28 | `IO.B.Output.B104.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B104按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B104 工位按钮指示背光 |
| 29 | `IO.B.Output.B105.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B105绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B105 工位绿灯 (允许进料作业) |
| 30 | `IO.B.Output.B105.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B105红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B105 工位红灯 (满垛待叉取/停机) |
| 31 | `IO.B.Output.B105.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B105蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B105 工位声光报警蜂鸣器 |
| 32 | `IO.B.Output.B105.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B105按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B105 工位按钮指示背光 |
| 33 | `IO.B.Output.B106.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B106绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B106 工位绿灯 (允许进料作业) |
| 34 | `IO.B.Output.B106.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B106红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B106 工位红灯 (满垛待叉取/停机) |
| 35 | `IO.B.Output.B106.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B106蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B106 工位声光报警蜂鸣器 |
| 36 | `IO.B.Output.B106.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B106按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B106 工位按钮指示背光 |
| 37 | `IO.B.Output.B107.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B107绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B107 工位绿灯 (允许进料作业) |
| 38 | `IO.B.Output.B107.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B107红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B107 工位红灯 (满垛待叉取/停机) |
| 39 | `IO.B.Output.B107.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B107蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B107 工位声光报警蜂鸣器 |
| 40 | `IO.B.Output.B107.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B107按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B107 工位按钮指示背光 |
| 41 | `IO.B.Output.B108.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B108绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B108 工位绿灯 (允许进料作业) |
| 42 | `IO.B.Output.B108.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B108红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B108 工位红灯 (满垛待叉取/停机) |
| 43 | `IO.B.Output.B108.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B108蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B108 工位声光报警蜂鸣器 |
| 44 | `IO.B.Output.B108.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B108按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B108 工位按钮指示背光 |
| 45 | `IO.B.Output.B109.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B109绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B109 工位绿灯 (允许进料作业) |
| 46 | `IO.B.Output.B109.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B109红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B109 工位红灯 (满垛待叉取/停机) |
| 47 | `IO.B.Output.B109.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B109蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B109 工位声光报警蜂鸣器 |
| 48 | `IO.B.Output.B109.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B109按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B109 工位按钮指示背光 |
| 49 | `IO.B.Output.B110.GreenLight` | %Q11.0~%Q14.3 | `ns=3;s="B110绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B110 工位绿灯 (允许进料作业) |
| 50 | `IO.B.Output.B110.RedLight` | %Q11.1~%Q14.4 | `ns=3;s="B110红灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B110 工位红灯 (满垛待叉取/停机) |
| 51 | `IO.B.Output.B110.Buzzer` | %Q11.2~%Q14.5 | `ns=3;s="B110蜂鸣器"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B110 工位声光报警蜂鸣器 |
| 52 | `IO.B.Output.B110.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=3;s="B110按钮绿灯"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B110 工位按钮指示背光 |

### 4.5 运动控制定位参数 (以 X1 轴为例，Y1/Z1/R1 与 X2/Y2/Z2/R2 结构对称)

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Param.X1.FastSpeed` | `ns=3;s="X1轴定位快速"` | Double | ReadWrite | ROBOT-01 (二层A区) | X1 轴自动高速定位速度 (mm/s) |
| 2 | `Param.X1.SlowSpeed` | `ns=3;s="X1轴定位慢速"` | Double | ReadWrite | ROBOT-01 (二层A区) | X1 轴贴近目标位蠕动减速速度 (mm/s) |
| 3 | `Param.X1.ManualSpeed` | `ns=3;s="X1轴手动速度"` | Double | ReadWrite | ROBOT-01 (二层A区) | X1 轴手动点动与 MDI 调试速度 (mm/s) |
| 4 | `Param.X1.Acceleration` | `ns=3;s="X1轴加速度"` | Double | ReadWrite | ROBOT-01 (二层A区) | X1 轴加减速时间常数 (s) |
| 5 | `Param.X1.PositiveSoftLimit` | `ns=3;s="X1轴正软限位"` | Double | ReadWrite | ROBOT-01 (二层A区) | X1 轴物理正软限位截止坐标 (3000mm) |
| 6 | `Param.X1.NegativeSoftLimit` | `ns=3;s="X1轴负软限位"` | Double | ReadWrite | ROBOT-01 (二层A区) | X1 轴物理负软限位截止坐标 (0mm) |
| 7 | `Param.X1.Calibrate` | `ns=3;s="X1轴位置标定"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | X1 轴零点物理示教标定触发脉冲 |
| 8 | `Param.X1.StandbyPosition` | `ns=3;s="X1轴待料位"` | Double | ReadWrite | ROBOT-01 (二层A区) | X1 轴一键回待料位预设目标坐标 (mm) |

### 4.6 A区手动控制与示教点位 (Manual.A.* / Manual.X1/Y1/Z1/R1)

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Manual.X1.Forward` | `ns=3;s="X1轴正转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | X1 轴正转点动使能（长按置位，松手复位；寸动模式下单次步进） |
| 2 | `Manual.X1.Reverse` | `ns=3;s="X1轴反转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | X1 轴反转点动使能（长按置位，松手复位） |
| 3 | `Manual.Y1.Forward` | `ns=3;s="Y1轴正转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | Y1 轴正转点动 |
| 4 | `Manual.Y1.Reverse` | `ns=3;s="Y1轴反转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | Y1 轴反转点动 |
| 5 | `Manual.Z1.Forward` | `ns=3;s="Z1轴正转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | Z1 轴上升点动 |
| 6 | `Manual.Z1.Reverse` | `ns=3;s="Z1轴反转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | Z1 轴下降点动（低于 500mm 触发工件干涉区报警） |
| 7 | `Manual.R1.Forward` | `ns=3;s="R1轴正转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | R1 轴顺时针旋转点动 |
| 8 | `Manual.R1.Reverse` | `ns=3;s="R1轴反转"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | R1 轴逆时针旋转点动 |
| 9 | `Manual.A.Vacuum1` | `ns=3;s="机械手A真空1按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区吸盘 1 独立手动开启吸附 |
| 10 | `Manual.A.BreakVacuum1` | `ns=3;s="机械手A破真空1按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区吸盘 1 独立手动破空释放 |
| 11 | `Manual.A.Vacuum2` | `ns=3;s="机械手A真空2按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区吸盘 2 独立手动开启吸附 |
| 12 | `Manual.A.BreakVacuum2` | `ns=3;s="机械手A破真空2按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区吸盘 2 独立手动破空释放 |
| 13 | `Manual.A.Vacuum3` | `ns=3;s="机械手A真空3按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区吸盘 3 独立手动开启吸附 |
| 14 | `Manual.A.BreakVacuum3` | `ns=3;s="机械手A破真空3按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区吸盘 3 独立手动破空释放 |
| 15 | `Manual.A.FlowReset` | `ns=3;s="A区流程复位按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区动作流程步序号强置为 0，用于异常中断后步进初始化 |
| 16 | `Manual.A.AxisEnable` | `ns=3;s="A区轴使能按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | A区四轴伺服主回路动力使能开关（现场西门子 PLC 物理反逻辑：0 为常开动力使能接通，1 为切断去使能） |
| 17 | `Manual.A.StopHmi` | `ns=3;s="A区停止按钮_HMI"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | HMI 端一键受控软停止 |
| 18 | `Manual.A.JogMode` | `ns=3;s="A区连续/寸动切换按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | 点动模式: 0: 连续点动 (Hold to Jog); 1: 寸动步进 (Inching) |
| 19 | `Manual.A.JogDistance` | `ns=3;s="A区寸动坐标"` | Double | ReadWrite | ROBOT-01 (二层A区) | 寸动单步位移距离 (mm，支持 0.1, 1.0, 5.0, 10.0, 50.0) |
| 20 | `Manual.A.TargetCoordX` | `ns=3;s="X1轴手动定位坐标"` | Double | ReadWrite | ROBOT-01 (二层A区) | MDI 绝对定位 X 轴目标坐标 (mm) |
| 21 | `Manual.A.TargetCoordY` | `ns=3;s="Y1轴手动定位坐标"` | Double | ReadWrite | ROBOT-01 (二层A区) | MDI 绝对定位 Y 轴目标坐标 (mm) |
| 22 | `Manual.A.TargetCoordZ` | `ns=3;s="Z1轴手动定位坐标"` | Double | ReadWrite | ROBOT-01 (二层A区) | MDI 绝对定位 Z 轴目标坐标 (mm) |
| 23 | `Manual.A.TargetCoordR` | `ns=3;s="R1轴手动定位坐标"` | Double | ReadWrite | ROBOT-01 (二层A区) | MDI 绝对定位 R 轴目标坐标 (°) |
| 24 | `Manual.A.TriggerPositioning` | `ns=3;s="A区手动定位按钮"` | Boolean | ReadWrite | ROBOT-01 (二层A区) | 触发多轴平滑运行至 MDI 目标坐标 |

### 4.7 B区手动控制与示教点位 (Manual.B.* / Manual.X2/Y2/Z2/R2)

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 设备逻辑归属 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Manual.X2.Forward` | `ns=3;s="X2轴正转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | X2 轴正转点动使能（长按置位，松手复位；寸动模式下单次步进） |
| 2 | `Manual.X2.Reverse` | `ns=3;s="X2轴反转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | X2 轴反转点动使能（长按置位，松手复位） |
| 3 | `Manual.Y2.Forward` | `ns=3;s="Y2轴正转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | Y2 轴正转点动 |
| 4 | `Manual.Y2.Reverse` | `ns=3;s="Y2轴反转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | Y2 轴反转点动 |
| 5 | `Manual.Z2.Forward` | `ns=3;s="Z2轴正转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | Z2 轴上升点动 |
| 6 | `Manual.Z2.Reverse` | `ns=3;s="Z2轴反转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | Z2 轴下降点动（低于 500mm 触发工件干涉区报警） |
| 7 | `Manual.R2.Forward` | `ns=3;s="R2轴正转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | R2 轴顺时针旋转点动 |
| 8 | `Manual.R2.Reverse` | `ns=3;s="R2轴反转"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | R2 轴逆时针旋转点动 |
| 9 | `Manual.B.Vacuum1` | `ns=3;s="机械手B真空1按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区吸盘 1 独立手动开启吸附 |
| 10 | `Manual.B.BreakVacuum1` | `ns=3;s="机械手B破真空1按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区吸盘 1 独立手动破空释放 |
| 11 | `Manual.B.Vacuum2` | `ns=3;s="机械手B真空2按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区吸盘 2 独立手动开启吸附 |
| 12 | `Manual.B.BreakVacuum2` | `ns=3;s="机械手B破真空2按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区吸盘 2 独立手动破空释放 |
| 13 | `Manual.B.Vacuum3` | `ns=3;s="机械手B真空3按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区吸盘 3 独立手动开启吸附 |
| 14 | `Manual.B.BreakVacuum3` | `ns=3;s="机械手B破真空3按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区吸盘 3 独立手动破空释放 |
| 15 | `Manual.B.FlowReset` | `ns=3;s="B区流程复位按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区动作流程步序号强置为 0，用于异常中断后步进初始化 |
| 16 | `Manual.B.AxisEnable` | `ns=3;s="B区轴使能按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | B区四轴伺服主回路动力使能开关（现场西门子 PLC 物理反逻辑：0 为常开动力使能接通，1 为切断去使能） |
| 17 | `Manual.B.StopHmi` | `ns=3;s="B区停止按钮_HMI"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | HMI 端一键受控软停止 |
| 18 | `Manual.B.JogMode` | `ns=3;s="B区连续/寸动切换按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | 点动模式: 0: 连续点动 (Hold to Jog); 1: 寸动步进 (Inching) |
| 19 | `Manual.B.JogDistance` | `ns=3;s="B区寸动坐标"` | Double | ReadWrite | ROBOT-02 (一层B区) | 寸动单步位移距离 (mm，支持 0.1, 1.0, 5.0, 10.0, 50.0) |
| 20 | `Manual.B.TargetCoordX` | `ns=3;s="X2轴手动定位坐标"` | Double | ReadWrite | ROBOT-02 (一层B区) | MDI 绝对定位 X 轴目标坐标 (mm) |
| 21 | `Manual.B.TargetCoordY` | `ns=3;s="Y2轴手动定位坐标"` | Double | ReadWrite | ROBOT-02 (一层B区) | MDI 绝对定位 Y 轴目标坐标 (mm) |
| 22 | `Manual.B.TargetCoordZ` | `ns=3;s="Z2轴手动定位坐标"` | Double | ReadWrite | ROBOT-02 (一层B区) | MDI 绝对定位 Z 轴目标坐标 (mm) |
| 23 | `Manual.B.TargetCoordR` | `ns=3;s="R2轴手动定位坐标"` | Double | ReadWrite | ROBOT-02 (一层B区) | MDI 绝对定位 R 轴目标坐标 (°) |
| 24 | `Manual.B.TriggerPositioning` | `ns=3;s="B区手动定位按钮"` | Boolean | ReadWrite | ROBOT-02 (一层B区) | 触发多轴平滑运行至 MDI 目标坐标 |
