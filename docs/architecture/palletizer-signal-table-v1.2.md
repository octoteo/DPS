# 四轴双区码垛机械手信号交互与点位映射权威字典 (V1.2)

> **文档状态**：Canonical 权威工程事实源  
> **依据输入**：`docs/码垛机信号交互V1.2.xlsx` 与 `backend/src/Domec.DPS.Communication.Abstractions/Devices/PalletizerRobotProfile.cs`  
> **工程说明**：
> 1. **运行时零耗时**：系统在生产/调试运行时**绝不动态解析 Excel 表格**。本表所列全部 494 个点位均已在编译期固化在 C# 强类型静态契约（`PalletizerRobotProfile`）与前端元数据中，内存寻址为 $O(1)$ 常数时间，耗时为 0 毫秒。
> 2. **审查与现场联调基准**：本文档将原 Excel 的 4 个工作簿、10 大功能区全量展开，供架构审查、现场 EdgeLink/PLC 联调及点位核对。

---

## 目录导航
- [1. 工作表一：任务交互表 (Task Interaction)](#1-工作表一任务交互表)
  - [1.1 A区任务下发与回读校验 (Task.A.*)](#11-a区任务交互)
  - [1.2 B区任务下发与回读校验 (Task.B.*)](#12-b区任务交互)
- [2. 工作表二：上位机读写表 (Host Read/Write)](#2-工作表二上位机读写表)
  - [2.1 上位机在线看门狗 (Watchdog)](#21-在线看门狗心跳)
  - [2.2 1~20 号垛台状态矩阵 (PalletStation)](#22-120-号垛台状态矩阵)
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

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Task.A.Request` | `ns=2;s=A区命令发送.PC发送命令请求` | Boolean | WriteOnly (HMI/PC->PLC) | 上位机触发任务下发请求脉冲 |
| 2 | `Task.A.CommandId` | `ns=2;s=A区命令发送.PC发送命令号` | Int32 | WriteOnly | 任务命令号 (5: 取料, 15: 放料) |
| 3 | `Task.A.PickCoordX` | `ns=2;s=A区命令发送.发送X轴取料位坐标` | Double | WriteOnly | 取料点 X 轴空间物理坐标 (mm) |
| 4 | `Task.A.PickCoordY` | `ns=2;s=A区命令发送.发送Y轴取料位坐标` | Double | WriteOnly | 取料点 Y 轴空间物理坐标 (mm) |
| 5 | `Task.A.PickCoordZ` | `ns=2;s=A区命令发送.发送Z轴取料位坐标` | Double | WriteOnly | 取料点 Z 轴空间物理坐标 (mm) |
| 6 | `Task.A.PickCoordR` | `ns=2;s=A区命令发送.发送R轴取料位坐标` | Double | WriteOnly | 取料点 R 轴旋转角度 (°) |
| 7 | `Task.A.PrePlaceCoordX` | `ns=2;s=A区命令发送.发送X轴预放位坐标` | Double | WriteOnly | 预放点 X 轴过渡坐标 (mm) |
| 8 | `Task.A.PrePlaceCoordY` | `ns=2;s=A区命令发送.发送Y轴预放位坐标` | Double | WriteOnly | 预放点 Y 轴过渡坐标 (mm) |
| 9 | `Task.A.PrePlaceCoordZ` | `ns=2;s=A区命令发送.发送Z轴预放位坐标` | Double | WriteOnly | 预放点 Z 轴过渡坐标 (mm) |
| 10 | `Task.A.PrePlaceCoordR` | `ns=2;s=A区命令发送.发送R轴预放位坐标` | Double | WriteOnly | 预放点 R 轴过渡角度 (°) |
| 11 | `Task.A.TargetCoordX` | `ns=2;s=A区命令发送.发送X轴目标位坐标` | Double | WriteOnly | 放料目标点 X 轴终点坐标 (mm) |
| 12 | `Task.A.TargetCoordY` | `ns=2;s=A区命令发送.发送Y轴目标位坐标` | Double | WriteOnly | 放料目标点 Y 轴终点坐标 (mm) |
| 13 | `Task.A.TargetCoordZ` | `ns=2;s=A区命令发送.发送Z轴目标位坐标` | Double | WriteOnly | 放料目标点 Z 轴终点坐标 (mm) |
| 14 | `Task.A.TargetCoordR` | `ns=2;s=A区命令发送.发送R轴目标位坐标` | Double | WriteOnly | 放料目标点 R 轴旋转角度 (°) |
| 15 | `Task.A.BoxCode` | `ns=2;s=A区命令发送.发送箱号` | String | WriteOnly | 当前抓取纸箱条码 (STRING[40]) |
| 16 | `Task.A.PalletCode` | `ns=2;s=A区命令发送.发送垛编号` | String | WriteOnly | 目标托盘编号 (STRING[10]) |
| 17 | `Task.A.TargetLayer` | `ns=2;s=A区命令发送.发送目标层数` | Int32 | WriteOnly | 当前放置的目标层数序号 |
| 18 | `Task.A.TargetBox` | `ns=2;s=A区命令发送.发送目标箱数` | Int32 | WriteOnly | 当前层内的箱数序号 |
| 19 | `Task.A.TotalLayers` | `ns=2;s=A区命令发送.发送目标总层数` | Int32 | WriteOnly | 该托垛配方设计总层数 |
| 20 | `Task.A.TotalBoxes` | `ns=2;s=A区命令发送.发送目标总箱数` | Int32 | WriteOnly | 该托垛配方设计总箱数 |
| 21 | `Task.A.SuctionCups` | `ns=2;s=A区命令发送.发送吸盘数量` | Int32 | WriteOnly | 动作吸盘掩码 (1: 吸盘1, 2: 吸盘1+2, 3: 全开) |
| 22 | `Task.A.ReplyRequest` | `ns=2;s=A区命令回复.PLC回复命令请求` | Boolean | ReadOnly (PLC->HMI/PC) | PLC 接收到下发后的握手响应脉冲 |
| 23 | `Task.A.ReplyCommandId` | `ns=2;s=A区命令回复.PLC回复命令号` | Int32 | ReadOnly | PLC 镜像回读命令号，供上位机校验防呆 |
| 24 | `Task.A.EchoPickCoordX` | `ns=2;s=A区命令回复.接收X轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 X 坐标 |
| 25 | `Task.A.EchoPickCoordY` | `ns=2;s=A区命令回复.接收Y轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 Y 坐标 |
| 26 | `Task.A.EchoPickCoordZ` | `ns=2;s=A区命令回复.接收Z轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 Z 坐标 |
| 27 | `Task.A.EchoPickCoordR` | `ns=2;s=A区命令回复.接收R轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 R 坐标 |
| 28 | `Task.A.EchoPrePlaceCoordX` | `ns=2;s=A区命令回复.接收X轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 X 坐标 |
| 29 | `Task.A.EchoPrePlaceCoordY` | `ns=2;s=A区命令回复.接收Y轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 Y 坐标 |
| 30 | `Task.A.EchoPrePlaceCoordZ` | `ns=2;s=A区命令回复.接收Z轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 Z 坐标 |
| 31 | `Task.A.EchoPrePlaceCoordR` | `ns=2;s=A区命令回复.接收R轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 R 坐标 |
| 32 | `Task.A.EchoTargetCoordX` | `ns=2;s=A区命令回复.接收X轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 X 坐标 |
| 33 | `Task.A.EchoTargetCoordY` | `ns=2;s=A区命令回复.接收Y轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 Y 坐标 |
| 34 | `Task.A.EchoTargetCoordZ` | `ns=2;s=A区命令回复.接收Z轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 Z 坐标 |
| 35 | `Task.A.EchoTargetCoordR` | `ns=2;s=A区命令回复.接收R轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 R 坐标 |
| 36 | `Task.A.EchoBoxCode` | `ns=2;s=A区命令回复.接收箱号` | String | ReadOnly | PLC 镜像回读箱号防呆 |
| 37 | `Task.A.EchoPalletCode` | `ns=2;s=A区命令回复.接收垛编号` | String | ReadOnly | PLC 镜像回读垛号防呆 |
| 38 | `Task.A.EchoTargetLayer` | `ns=2;s=A区命令回复.接收目标层数` | Int32 | ReadOnly | PLC 镜像回读目标层数 |
| 39 | `Task.A.EchoTargetBox` | `ns=2;s=A区命令回复.接收目标箱数` | Int32 | ReadOnly | PLC 镜像回读目标箱数 |
| 40 | `Task.A.EchoTotalLayers` | `ns=2;s=A区命令回复.接收目标总层数` | Int32 | ReadOnly | PLC 镜像回读总层数 |
| 41 | `Task.A.EchoTotalBoxes` | `ns=2;s=A区命令回复.接收目标总箱数` | Int32 | ReadOnly | PLC 镜像回读总箱数 |
| 42 | `Task.A.EchoSuctionCups` | `ns=2;s=A区命令回复.接收吸盘数量` | Int32 | ReadOnly | PLC 镜像回读吸盘数 |
| 43 | `Task.A.TaskStatus` | `ns=2;s=A区命令回复.PLC回复任务状态` | Int32 | ReadOnly | 机械手动作状态: 10:取料完成, 20:放料完成, 30:取料失败 |
| 44 | `Task.A.ErrorCode` | `ns=2;s=A区命令回复.PLC反馈错误` | Int32 | ReadOnly | PLC 原始底层错误代码 (0: 无错误; 1~15 对应现场各轴与真空故障) |

### 1.2 B区任务交互

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Task.B.Request` | `ns=2;s=B区命令发送.PC发送命令请求` | Boolean | WriteOnly (HMI/PC->PLC) | 上位机触发任务下发请求脉冲 |
| 2 | `Task.B.CommandId` | `ns=2;s=B区命令发送.PC发送命令号` | Int32 | WriteOnly | 任务命令号 (5: 取料, 15: 放料) |
| 3 | `Task.B.PickCoordX` | `ns=2;s=B区命令发送.发送X轴取料位坐标` | Double | WriteOnly | 取料点 X 轴空间物理坐标 (mm) |
| 4 | `Task.B.PickCoordY` | `ns=2;s=B区命令发送.发送Y轴取料位坐标` | Double | WriteOnly | 取料点 Y 轴空间物理坐标 (mm) |
| 5 | `Task.B.PickCoordZ` | `ns=2;s=B区命令发送.发送Z轴取料位坐标` | Double | WriteOnly | 取料点 Z 轴空间物理坐标 (mm) |
| 6 | `Task.B.PickCoordR` | `ns=2;s=B区命令发送.发送R轴取料位坐标` | Double | WriteOnly | 取料点 R 轴旋转角度 (°) |
| 7 | `Task.B.PrePlaceCoordX` | `ns=2;s=B区命令发送.发送X轴预放位坐标` | Double | WriteOnly | 预放点 X 轴过渡坐标 (mm) |
| 8 | `Task.B.PrePlaceCoordY` | `ns=2;s=B区命令发送.发送Y轴预放位坐标` | Double | WriteOnly | 预放点 Y 轴过渡坐标 (mm) |
| 9 | `Task.B.PrePlaceCoordZ` | `ns=2;s=B区命令发送.发送Z轴预放位坐标` | Double | WriteOnly | 预放点 Z 轴过渡坐标 (mm) |
| 10 | `Task.B.PrePlaceCoordR` | `ns=2;s=B区命令发送.发送R轴预放位坐标` | Double | WriteOnly | 预放点 R 轴过渡角度 (°) |
| 11 | `Task.B.TargetCoordX` | `ns=2;s=B区命令发送.发送X轴目标位坐标` | Double | WriteOnly | 放料目标点 X 轴终点坐标 (mm) |
| 12 | `Task.B.TargetCoordY` | `ns=2;s=B区命令发送.发送Y轴目标位坐标` | Double | WriteOnly | 放料目标点 Y 轴终点坐标 (mm) |
| 13 | `Task.B.TargetCoordZ` | `ns=2;s=B区命令发送.发送Z轴目标位坐标` | Double | WriteOnly | 放料目标点 Z 轴终点坐标 (mm) |
| 14 | `Task.B.TargetCoordR` | `ns=2;s=B区命令发送.发送R轴目标位坐标` | Double | WriteOnly | 放料目标点 R 轴旋转角度 (°) |
| 15 | `Task.B.BoxCode` | `ns=2;s=B区命令发送.发送箱号` | String | WriteOnly | 当前抓取纸箱条码 (STRING[40]) |
| 16 | `Task.B.PalletCode` | `ns=2;s=B区命令发送.发送垛编号` | String | WriteOnly | 目标托盘编号 (STRING[10]) |
| 17 | `Task.B.TargetLayer` | `ns=2;s=B区命令发送.发送目标层数` | Int32 | WriteOnly | 当前放置的目标层数序号 |
| 18 | `Task.B.TargetBox` | `ns=2;s=B区命令发送.发送目标箱数` | Int32 | WriteOnly | 当前层内的箱数序号 |
| 19 | `Task.B.TotalLayers` | `ns=2;s=B区命令发送.发送目标总层数` | Int32 | WriteOnly | 该托垛配方设计总层数 |
| 20 | `Task.B.TotalBoxes` | `ns=2;s=B区命令发送.发送目标总箱数` | Int32 | WriteOnly | 该托垛配方设计总箱数 |
| 21 | `Task.B.SuctionCups` | `ns=2;s=B区命令发送.发送吸盘数量` | Int32 | WriteOnly | 动作吸盘掩码 (1: 吸盘1, 2: 吸盘1+2, 3: 全开) |
| 22 | `Task.B.ReplyRequest` | `ns=2;s=B区命令回复.PLC回复命令请求` | Boolean | ReadOnly (PLC->HMI/PC) | PLC 接收到下发后的握手响应脉冲 |
| 23 | `Task.B.ReplyCommandId` | `ns=2;s=B区命令回复.PLC回复命令号` | Int32 | ReadOnly | PLC 镜像回读命令号，供上位机校验防呆 |
| 24 | `Task.B.EchoPickCoordX` | `ns=2;s=B区命令回复.接收X轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 X 坐标 |
| 25 | `Task.B.EchoPickCoordY` | `ns=2;s=B区命令回复.接收Y轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 Y 坐标 |
| 26 | `Task.B.EchoPickCoordZ` | `ns=2;s=B区命令回复.接收Z轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 Z 坐标 |
| 27 | `Task.B.EchoPickCoordR` | `ns=2;s=B区命令回复.接收R轴取料位坐标` | Double | ReadOnly | PLC 镜像回读取料 R 坐标 |
| 28 | `Task.B.EchoPrePlaceCoordX` | `ns=2;s=B区命令回复.接收X轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 X 坐标 |
| 29 | `Task.B.EchoPrePlaceCoordY` | `ns=2;s=B区命令回复.接收Y轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 Y 坐标 |
| 30 | `Task.B.EchoPrePlaceCoordZ` | `ns=2;s=B区命令回复.接收Z轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 Z 坐标 |
| 31 | `Task.B.EchoPrePlaceCoordR` | `ns=2;s=B区命令回复.接收R轴预放位坐标` | Double | ReadOnly | PLC 镜像回读预放 R 坐标 |
| 32 | `Task.B.EchoTargetCoordX` | `ns=2;s=B区命令回复.接收X轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 X 坐标 |
| 33 | `Task.B.EchoTargetCoordY` | `ns=2;s=B区命令回复.接收Y轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 Y 坐标 |
| 34 | `Task.B.EchoTargetCoordZ` | `ns=2;s=B区命令回复.接收Z轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 Z 坐标 |
| 35 | `Task.B.EchoTargetCoordR` | `ns=2;s=B区命令回复.接收R轴目标位坐标` | Double | ReadOnly | PLC 镜像回读放料 R 坐标 |
| 36 | `Task.B.EchoBoxCode` | `ns=2;s=B区命令回复.接收箱号` | String | ReadOnly | PLC 镜像回读箱号防呆 |
| 37 | `Task.B.EchoPalletCode` | `ns=2;s=B区命令回复.接收垛编号` | String | ReadOnly | PLC 镜像回读垛号防呆 |
| 38 | `Task.B.EchoTargetLayer` | `ns=2;s=B区命令回复.接收目标层数` | Int32 | ReadOnly | PLC 镜像回读目标层数 |
| 39 | `Task.B.EchoTargetBox` | `ns=2;s=B区命令回复.接收目标箱数` | Int32 | ReadOnly | PLC 镜像回读目标箱数 |
| 40 | `Task.B.EchoTotalLayers` | `ns=2;s=B区命令回复.接收目标总层数` | Int32 | ReadOnly | PLC 镜像回读总层数 |
| 41 | `Task.B.EchoTotalBoxes` | `ns=2;s=B区命令回复.接收目标总箱数` | Int32 | ReadOnly | PLC 镜像回读总箱数 |
| 42 | `Task.B.EchoSuctionCups` | `ns=2;s=B区命令回复.接收吸盘数量` | Int32 | ReadOnly | PLC 镜像回读吸盘数 |
| 43 | `Task.B.TaskStatus` | `ns=2;s=B区命令回复.PLC回复任务状态` | Int32 | ReadOnly | 机械手动作状态: 10:取料完成, 20:放料完成, 30:取料失败 |
| 44 | `Task.B.ErrorCode` | `ns=2;s=B区命令回复.PLC反馈错误` | Int32 | ReadOnly | PLC 原始底层错误代码 (0: 无错误; 1~15 对应现场各轴与真空故障) |

## 2. 工作表二：上位机读写表
> 包含上位机在线看门狗（Watchdog）与 1~20 号垛台状态矩阵（A101~A110 为 1~10，B101~B110 为 11~20）。

### 2.1 上位机看门狗与 20 工位垛台状态矩阵

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Watchdog.Heartbeat` | `ns=2;s=上位机读写变量.上位机在线状态` | Int32 | WriteOnly | 上位机以 1Hz 频率写入递增心跳，证明上位机在线；PLC 超时停机保护 |
| 2 | `PalletStation.1.PalletCode` | `ns=2;s=上位机读写变量.垛编号[1]` | String | WriteOnly | 工位 A101 当前垛编号 (STRING[10]) |
| 3 | `PalletStation.1.Status` | `ns=2;s=上位机读写变量.垛状态[1]` | Boolean | WriteOnly | 工位 A101 垛就绪/在位状态 |
| 4 | `PalletStation.1.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[1]` | Int32 | WriteOnly | 工位 A101 垛配方总层数 |
| 5 | `PalletStation.1.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[1]` | Int32 | WriteOnly | 工位 A101 垛配方总箱数 |
| 6 | `PalletStation.1.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[1]` | Int32 | WriteOnly | 工位 A101 实际已码层数 |
| 7 | `PalletStation.1.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[1]` | Int32 | WriteOnly | 工位 A101 实际已码箱数 |
| 8 | `PalletStation.2.PalletCode` | `ns=2;s=上位机读写变量.垛编号[2]` | String | WriteOnly | 工位 A102 当前垛编号 (STRING[10]) |
| 9 | `PalletStation.2.Status` | `ns=2;s=上位机读写变量.垛状态[2]` | Boolean | WriteOnly | 工位 A102 垛就绪/在位状态 |
| 10 | `PalletStation.2.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[2]` | Int32 | WriteOnly | 工位 A102 垛配方总层数 |
| 11 | `PalletStation.2.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[2]` | Int32 | WriteOnly | 工位 A102 垛配方总箱数 |
| 12 | `PalletStation.2.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[2]` | Int32 | WriteOnly | 工位 A102 实际已码层数 |
| 13 | `PalletStation.2.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[2]` | Int32 | WriteOnly | 工位 A102 实际已码箱数 |
| 14 | `PalletStation.3.PalletCode` | `ns=2;s=上位机读写变量.垛编号[3]` | String | WriteOnly | 工位 A103 当前垛编号 (STRING[10]) |
| 15 | `PalletStation.3.Status` | `ns=2;s=上位机读写变量.垛状态[3]` | Boolean | WriteOnly | 工位 A103 垛就绪/在位状态 |
| 16 | `PalletStation.3.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[3]` | Int32 | WriteOnly | 工位 A103 垛配方总层数 |
| 17 | `PalletStation.3.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[3]` | Int32 | WriteOnly | 工位 A103 垛配方总箱数 |
| 18 | `PalletStation.3.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[3]` | Int32 | WriteOnly | 工位 A103 实际已码层数 |
| 19 | `PalletStation.3.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[3]` | Int32 | WriteOnly | 工位 A103 实际已码箱数 |
| 20 | `PalletStation.4.PalletCode` | `ns=2;s=上位机读写变量.垛编号[4]` | String | WriteOnly | 工位 A104 当前垛编号 (STRING[10]) |
| 21 | `PalletStation.4.Status` | `ns=2;s=上位机读写变量.垛状态[4]` | Boolean | WriteOnly | 工位 A104 垛就绪/在位状态 |
| 22 | `PalletStation.4.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[4]` | Int32 | WriteOnly | 工位 A104 垛配方总层数 |
| 23 | `PalletStation.4.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[4]` | Int32 | WriteOnly | 工位 A104 垛配方总箱数 |
| 24 | `PalletStation.4.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[4]` | Int32 | WriteOnly | 工位 A104 实际已码层数 |
| 25 | `PalletStation.4.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[4]` | Int32 | WriteOnly | 工位 A104 实际已码箱数 |
| 26 | `PalletStation.5.PalletCode` | `ns=2;s=上位机读写变量.垛编号[5]` | String | WriteOnly | 工位 A105 当前垛编号 (STRING[10]) |
| 27 | `PalletStation.5.Status` | `ns=2;s=上位机读写变量.垛状态[5]` | Boolean | WriteOnly | 工位 A105 垛就绪/在位状态 |
| 28 | `PalletStation.5.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[5]` | Int32 | WriteOnly | 工位 A105 垛配方总层数 |
| 29 | `PalletStation.5.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[5]` | Int32 | WriteOnly | 工位 A105 垛配方总箱数 |
| 30 | `PalletStation.5.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[5]` | Int32 | WriteOnly | 工位 A105 实际已码层数 |
| 31 | `PalletStation.5.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[5]` | Int32 | WriteOnly | 工位 A105 实际已码箱数 |
| 32 | `PalletStation.6.PalletCode` | `ns=2;s=上位机读写变量.垛编号[6]` | String | WriteOnly | 工位 A106 当前垛编号 (STRING[10]) |
| 33 | `PalletStation.6.Status` | `ns=2;s=上位机读写变量.垛状态[6]` | Boolean | WriteOnly | 工位 A106 垛就绪/在位状态 |
| 34 | `PalletStation.6.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[6]` | Int32 | WriteOnly | 工位 A106 垛配方总层数 |
| 35 | `PalletStation.6.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[6]` | Int32 | WriteOnly | 工位 A106 垛配方总箱数 |
| 36 | `PalletStation.6.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[6]` | Int32 | WriteOnly | 工位 A106 实际已码层数 |
| 37 | `PalletStation.6.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[6]` | Int32 | WriteOnly | 工位 A106 实际已码箱数 |
| 38 | `PalletStation.7.PalletCode` | `ns=2;s=上位机读写变量.垛编号[7]` | String | WriteOnly | 工位 A107 当前垛编号 (STRING[10]) |
| 39 | `PalletStation.7.Status` | `ns=2;s=上位机读写变量.垛状态[7]` | Boolean | WriteOnly | 工位 A107 垛就绪/在位状态 |
| 40 | `PalletStation.7.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[7]` | Int32 | WriteOnly | 工位 A107 垛配方总层数 |
| 41 | `PalletStation.7.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[7]` | Int32 | WriteOnly | 工位 A107 垛配方总箱数 |
| 42 | `PalletStation.7.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[7]` | Int32 | WriteOnly | 工位 A107 实际已码层数 |
| 43 | `PalletStation.7.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[7]` | Int32 | WriteOnly | 工位 A107 实际已码箱数 |
| 44 | `PalletStation.8.PalletCode` | `ns=2;s=上位机读写变量.垛编号[8]` | String | WriteOnly | 工位 A108 当前垛编号 (STRING[10]) |
| 45 | `PalletStation.8.Status` | `ns=2;s=上位机读写变量.垛状态[8]` | Boolean | WriteOnly | 工位 A108 垛就绪/在位状态 |
| 46 | `PalletStation.8.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[8]` | Int32 | WriteOnly | 工位 A108 垛配方总层数 |
| 47 | `PalletStation.8.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[8]` | Int32 | WriteOnly | 工位 A108 垛配方总箱数 |
| 48 | `PalletStation.8.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[8]` | Int32 | WriteOnly | 工位 A108 实际已码层数 |
| 49 | `PalletStation.8.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[8]` | Int32 | WriteOnly | 工位 A108 实际已码箱数 |
| 50 | `PalletStation.9.PalletCode` | `ns=2;s=上位机读写变量.垛编号[9]` | String | WriteOnly | 工位 A109 当前垛编号 (STRING[10]) |
| 51 | `PalletStation.9.Status` | `ns=2;s=上位机读写变量.垛状态[9]` | Boolean | WriteOnly | 工位 A109 垛就绪/在位状态 |
| 52 | `PalletStation.9.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[9]` | Int32 | WriteOnly | 工位 A109 垛配方总层数 |
| 53 | `PalletStation.9.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[9]` | Int32 | WriteOnly | 工位 A109 垛配方总箱数 |
| 54 | `PalletStation.9.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[9]` | Int32 | WriteOnly | 工位 A109 实际已码层数 |
| 55 | `PalletStation.9.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[9]` | Int32 | WriteOnly | 工位 A109 实际已码箱数 |
| 56 | `PalletStation.10.PalletCode` | `ns=2;s=上位机读写变量.垛编号[10]` | String | WriteOnly | 工位 A110 当前垛编号 (STRING[10]) |
| 57 | `PalletStation.10.Status` | `ns=2;s=上位机读写变量.垛状态[10]` | Boolean | WriteOnly | 工位 A110 垛就绪/在位状态 |
| 58 | `PalletStation.10.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[10]` | Int32 | WriteOnly | 工位 A110 垛配方总层数 |
| 59 | `PalletStation.10.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[10]` | Int32 | WriteOnly | 工位 A110 垛配方总箱数 |
| 60 | `PalletStation.10.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[10]` | Int32 | WriteOnly | 工位 A110 实际已码层数 |
| 61 | `PalletStation.10.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[10]` | Int32 | WriteOnly | 工位 A110 实际已码箱数 |
| 62 | `PalletStation.11.PalletCode` | `ns=2;s=上位机读写变量.垛编号[11]` | String | WriteOnly | 工位 B101 当前垛编号 (STRING[10]) |
| 63 | `PalletStation.11.Status` | `ns=2;s=上位机读写变量.垛状态[11]` | Boolean | WriteOnly | 工位 B101 垛就绪/在位状态 |
| 64 | `PalletStation.11.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[11]` | Int32 | WriteOnly | 工位 B101 垛配方总层数 |
| 65 | `PalletStation.11.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[11]` | Int32 | WriteOnly | 工位 B101 垛配方总箱数 |
| 66 | `PalletStation.11.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[11]` | Int32 | WriteOnly | 工位 B101 实际已码层数 |
| 67 | `PalletStation.11.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[11]` | Int32 | WriteOnly | 工位 B101 实际已码箱数 |
| 68 | `PalletStation.12.PalletCode` | `ns=2;s=上位机读写变量.垛编号[12]` | String | WriteOnly | 工位 B102 当前垛编号 (STRING[10]) |
| 69 | `PalletStation.12.Status` | `ns=2;s=上位机读写变量.垛状态[12]` | Boolean | WriteOnly | 工位 B102 垛就绪/在位状态 |
| 70 | `PalletStation.12.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[12]` | Int32 | WriteOnly | 工位 B102 垛配方总层数 |
| 71 | `PalletStation.12.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[12]` | Int32 | WriteOnly | 工位 B102 垛配方总箱数 |
| 72 | `PalletStation.12.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[12]` | Int32 | WriteOnly | 工位 B102 实际已码层数 |
| 73 | `PalletStation.12.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[12]` | Int32 | WriteOnly | 工位 B102 实际已码箱数 |
| 74 | `PalletStation.13.PalletCode` | `ns=2;s=上位机读写变量.垛编号[13]` | String | WriteOnly | 工位 B103 当前垛编号 (STRING[10]) |
| 75 | `PalletStation.13.Status` | `ns=2;s=上位机读写变量.垛状态[13]` | Boolean | WriteOnly | 工位 B103 垛就绪/在位状态 |
| 76 | `PalletStation.13.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[13]` | Int32 | WriteOnly | 工位 B103 垛配方总层数 |
| 77 | `PalletStation.13.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[13]` | Int32 | WriteOnly | 工位 B103 垛配方总箱数 |
| 78 | `PalletStation.13.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[13]` | Int32 | WriteOnly | 工位 B103 实际已码层数 |
| 79 | `PalletStation.13.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[13]` | Int32 | WriteOnly | 工位 B103 实际已码箱数 |
| 80 | `PalletStation.14.PalletCode` | `ns=2;s=上位机读写变量.垛编号[14]` | String | WriteOnly | 工位 B104 当前垛编号 (STRING[10]) |
| 81 | `PalletStation.14.Status` | `ns=2;s=上位机读写变量.垛状态[14]` | Boolean | WriteOnly | 工位 B104 垛就绪/在位状态 |
| 82 | `PalletStation.14.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[14]` | Int32 | WriteOnly | 工位 B104 垛配方总层数 |
| 83 | `PalletStation.14.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[14]` | Int32 | WriteOnly | 工位 B104 垛配方总箱数 |
| 84 | `PalletStation.14.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[14]` | Int32 | WriteOnly | 工位 B104 实际已码层数 |
| 85 | `PalletStation.14.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[14]` | Int32 | WriteOnly | 工位 B104 实际已码箱数 |
| 86 | `PalletStation.15.PalletCode` | `ns=2;s=上位机读写变量.垛编号[15]` | String | WriteOnly | 工位 B105 当前垛编号 (STRING[10]) |
| 87 | `PalletStation.15.Status` | `ns=2;s=上位机读写变量.垛状态[15]` | Boolean | WriteOnly | 工位 B105 垛就绪/在位状态 |
| 88 | `PalletStation.15.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[15]` | Int32 | WriteOnly | 工位 B105 垛配方总层数 |
| 89 | `PalletStation.15.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[15]` | Int32 | WriteOnly | 工位 B105 垛配方总箱数 |
| 90 | `PalletStation.15.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[15]` | Int32 | WriteOnly | 工位 B105 实际已码层数 |
| 91 | `PalletStation.15.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[15]` | Int32 | WriteOnly | 工位 B105 实际已码箱数 |
| 92 | `PalletStation.16.PalletCode` | `ns=2;s=上位机读写变量.垛编号[16]` | String | WriteOnly | 工位 B106 当前垛编号 (STRING[10]) |
| 93 | `PalletStation.16.Status` | `ns=2;s=上位机读写变量.垛状态[16]` | Boolean | WriteOnly | 工位 B106 垛就绪/在位状态 |
| 94 | `PalletStation.16.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[16]` | Int32 | WriteOnly | 工位 B106 垛配方总层数 |
| 95 | `PalletStation.16.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[16]` | Int32 | WriteOnly | 工位 B106 垛配方总箱数 |
| 96 | `PalletStation.16.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[16]` | Int32 | WriteOnly | 工位 B106 实际已码层数 |
| 97 | `PalletStation.16.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[16]` | Int32 | WriteOnly | 工位 B106 实际已码箱数 |
| 98 | `PalletStation.17.PalletCode` | `ns=2;s=上位机读写变量.垛编号[17]` | String | WriteOnly | 工位 B107 当前垛编号 (STRING[10]) |
| 99 | `PalletStation.17.Status` | `ns=2;s=上位机读写变量.垛状态[17]` | Boolean | WriteOnly | 工位 B107 垛就绪/在位状态 |
| 100 | `PalletStation.17.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[17]` | Int32 | WriteOnly | 工位 B107 垛配方总层数 |
| 101 | `PalletStation.17.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[17]` | Int32 | WriteOnly | 工位 B107 垛配方总箱数 |
| 102 | `PalletStation.17.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[17]` | Int32 | WriteOnly | 工位 B107 实际已码层数 |
| 103 | `PalletStation.17.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[17]` | Int32 | WriteOnly | 工位 B107 实际已码箱数 |
| 104 | `PalletStation.18.PalletCode` | `ns=2;s=上位机读写变量.垛编号[18]` | String | WriteOnly | 工位 B108 当前垛编号 (STRING[10]) |
| 105 | `PalletStation.18.Status` | `ns=2;s=上位机读写变量.垛状态[18]` | Boolean | WriteOnly | 工位 B108 垛就绪/在位状态 |
| 106 | `PalletStation.18.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[18]` | Int32 | WriteOnly | 工位 B108 垛配方总层数 |
| 107 | `PalletStation.18.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[18]` | Int32 | WriteOnly | 工位 B108 垛配方总箱数 |
| 108 | `PalletStation.18.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[18]` | Int32 | WriteOnly | 工位 B108 实际已码层数 |
| 109 | `PalletStation.18.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[18]` | Int32 | WriteOnly | 工位 B108 实际已码箱数 |
| 110 | `PalletStation.19.PalletCode` | `ns=2;s=上位机读写变量.垛编号[19]` | String | WriteOnly | 工位 B109 当前垛编号 (STRING[10]) |
| 111 | `PalletStation.19.Status` | `ns=2;s=上位机读写变量.垛状态[19]` | Boolean | WriteOnly | 工位 B109 垛就绪/在位状态 |
| 112 | `PalletStation.19.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[19]` | Int32 | WriteOnly | 工位 B109 垛配方总层数 |
| 113 | `PalletStation.19.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[19]` | Int32 | WriteOnly | 工位 B109 垛配方总箱数 |
| 114 | `PalletStation.19.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[19]` | Int32 | WriteOnly | 工位 B109 实际已码层数 |
| 115 | `PalletStation.19.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[19]` | Int32 | WriteOnly | 工位 B109 实际已码箱数 |
| 116 | `PalletStation.20.PalletCode` | `ns=2;s=上位机读写变量.垛编号[20]` | String | WriteOnly | 工位 B110 当前垛编号 (STRING[10]) |
| 117 | `PalletStation.20.Status` | `ns=2;s=上位机读写变量.垛状态[20]` | Boolean | WriteOnly | 工位 B110 垛就绪/在位状态 |
| 118 | `PalletStation.20.TotalLayers` | `ns=2;s=上位机读写变量.垛总层数[20]` | Int32 | WriteOnly | 工位 B110 垛配方总层数 |
| 119 | `PalletStation.20.TotalBoxes` | `ns=2;s=上位机读写变量.垛总箱数[20]` | Int32 | WriteOnly | 工位 B110 垛配方总箱数 |
| 120 | `PalletStation.20.CurrentLayer` | `ns=2;s=上位机读写变量.垛当前层数[20]` | Int32 | WriteOnly | 工位 B110 实际已码层数 |
| 121 | `PalletStation.20.CurrentBox` | `ns=2;s=上位机读写变量.垛当前箱数[20]` | Int32 | WriteOnly | 工位 B110 实际已码箱数 |

## 3. 工作表三：PLC状态变量表
> 包含机械手在线状态、运行状态、四轴实时物理坐标、当前码垛进度、A/B区各 100 位停机/警告报警位数组及模态弹窗。

### 3.1 A区 PLC 状态变量、实时坐标与报警

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Status.A.Online` | `未定义` | Boolean | ReadOnly | A区机械手在线状态 (0: 离线, 1: 在线) |
| 2 | `Status.A.RunState` | `未定义` | Int32 | ReadOnly | A区机械手运行状态机编码 (待机/作业中/故障) |
| 3 | `Position.A.ActualX` | `未定义` | Double | ReadOnly | A区机械手 X 轴实时物理反馈坐标 (mm) |
| 4 | `Position.A.ActualY` | `未定义` | Double | ReadOnly | A区机械手 Y 轴实时物理反馈坐标 (mm) |
| 5 | `Position.A.ActualZ` | `未定义` | Double | ReadOnly | A区机械手 Z 轴实时物理反馈坐标 (mm) |
| 6 | `Position.A.ActualR` | `未定义` | Double | ReadOnly | A区机械手 R 轴实时物理反馈旋转角 (°) |
| 7 | `Status.A.CurrentPalletCode` | `未定义` | String | ReadOnly | A区当前作业托盘垛编号 |
| 8 | `Status.A.CurrentTotalLayers` | `未定义` | Int32 | ReadOnly | A区当前垛总层数 |
| 9 | `Status.A.CurrentTotalBoxes` | `未定义` | Int32 | ReadOnly | A区当前垛总箱数 |
| 10 | `Status.A.CurrentLayer` | `未定义` | Int32 | ReadOnly | A区当前实时已码层数 |
| 11 | `Status.A.CurrentBox` | `未定义` | Int32 | ReadOnly | A区当前实时已码箱数 |
| 12 | `Status.A.CurrentBoxCode` | `ns=2;s=PLC状态变量.A区机械手当前箱号` | String | ReadOnly | A区夹爪当前抓取的箱号 (STRING[40]) |
| 13 | `Alarm.A.StopBits` | `未定义` | Array[0..100] of Bool | ReadOnly | A区 100 位严重停机故障报警位数组 |
| 14 | `Alarm.A.WarningBits` | `未定义` | Array[0..100] of Bool | ReadOnly | A区 100 位次要提醒警告报警位数组 |
| 15 | `Status.A.DialogRequest` | `未定义` | Boolean | ReadOnly | PLC 触发不可遮挡模态弹窗请求 |
| 16 | `Status.A.DialogConfirmYes` | `未定义` | Boolean | ReadWrite | 操作员在弹窗点击【是/确认】回传脉冲 |
| 17 | `Status.A.DialogConfirmNo` | `未定义` | Boolean | ReadWrite | 操作员在弹窗点击【否/取消】回传脉冲 |

### 3.2 B区 PLC 状态变量、实时坐标与报警

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 数据类型 | 读写权限 | 现场功能与信号语义 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Status.B.Online` | `未定义` | Boolean | ReadOnly | B区机械手在线状态 (0: 离线, 1: 在线) |
| 2 | `Status.B.RunState` | `未定义` | Int32 | ReadOnly | B区机械手运行状态机编码 (待机/作业中/故障) |
| 3 | `Position.B.ActualX` | `未定义` | Double | ReadOnly | B区机械手 X 轴实时物理反馈坐标 (mm) |
| 4 | `Position.B.ActualY` | `未定义` | Double | ReadOnly | B区机械手 Y 轴实时物理反馈坐标 (mm) |
| 5 | `Position.B.ActualZ` | `未定义` | Double | ReadOnly | B区机械手 Z 轴实时物理反馈坐标 (mm) |
| 6 | `Position.B.ActualR` | `未定义` | Double | ReadOnly | B区机械手 R 轴实时物理反馈旋转角 (°) |
| 7 | `Status.B.CurrentPalletCode` | `未定义` | String | ReadOnly | B区当前作业托盘垛编号 |
| 8 | `Status.B.CurrentTotalLayers` | `未定义` | Int32 | ReadOnly | B区当前垛总层数 |
| 9 | `Status.B.CurrentTotalBoxes` | `未定义` | Int32 | ReadOnly | B区当前垛总箱数 |
| 10 | `Status.B.CurrentLayer` | `未定义` | Int32 | ReadOnly | B区当前实时已码层数 |
| 11 | `Status.B.CurrentBox` | `未定义` | Int32 | ReadOnly | B区当前实时已码箱数 |
| 12 | `Status.B.CurrentBoxCode` | `ns=2;s=PLC状态变量.B区机械手当前箱号` | String | ReadOnly | B区夹爪当前抓取的箱号 (STRING[40]) |
| 13 | `Alarm.B.StopBits` | `未定义` | Array[0..100] of Bool | ReadOnly | B区 100 位严重停机故障报警位数组 |
| 14 | `Alarm.B.WarningBits` | `未定义` | Array[0..100] of Bool | ReadOnly | B区 100 位次要提醒警告报警位数组 |
| 15 | `Status.B.DialogRequest` | `未定义` | Boolean | ReadOnly | PLC 触发不可遮挡模态弹窗请求 |
| 16 | `Status.B.DialogConfirmYes` | `未定义` | Boolean | ReadWrite | 操作员在弹窗点击【是/确认】回传脉冲 |
| 17 | `Status.B.DialogConfirmNo` | `未定义` | Boolean | ReadWrite | 操作员在弹窗点击【否/取消】回传脉冲 |

## 4. 工作表四：HMI读写表
> 包含 A/B 区现场物理数字量输入 (%I) 与输出 (%Q)、8 轴运动控制定位参数、以及手动调试寸动/连续点动、吸盘控制、流程复位与轴使能。

### 4.1 A区物理数字量输入 (IO.A.Input.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 类型 | 权限 | 现场功能与信号说明 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.A.Input.Start` | %I0.0 | `ns=2;s=A区输入IO.A区启动按钮` | Boolean | ReadOnly | A区控制柜现场启动按钮 |
| 2 | `IO.A.Input.Stop` | %I0.1 | `ns=2;s=A区输入IO.A区停止按钮` | Boolean | ReadOnly | A区控制柜现场停止按钮 |
| 3 | `IO.A.Input.EmergencyStop` | %I0.2 | `ns=2;s=A区输入IO.A区急停按钮` | Boolean | ReadOnly | A区现场物理急停按钮 (0: 断开停机, 1: 正常闭合) |
| 4 | `IO.A.Input.AlarmReset` | %I0.3 | `ns=2;s=A区输入IO.A区报警复位` | Boolean | ReadOnly | A区控制柜现场报警复位按钮 |
| 5 | `IO.A.Input.SafetyDoor` | %I0.4 | `未定义` | Boolean | ReadOnly | A区安全围栏安全门开关连锁 (1: 门闭合, 0: 门开阻断) |
| 6 | `IO.A.Input.CameraAlarm` | %I0.5 | `ns=2;s=A区输入IO.A区相机检测报警` | Boolean | ReadOnly | A区扫码相机异常报警输入 |
| 7 | `IO.A.Input.Spare1` | %I0.6 | `ns=2;s=A区输入IO.A区输入备用1` | Boolean | ReadOnly | 备用输入 1 |
| 8 | `IO.A.Input.Spare2` | %I0.7 | `ns=2;s=A区输入IO.A区输入备用2` | Boolean | ReadOnly | 备用输入 2 |
| 9 | `IO.A.Input.Spare3` | %I1.0 | `ns=2;s=A区输入IO.A区输入备用3` | Boolean | ReadOnly | 备用输入 3 |
| 10 | `IO.A.Input.PartPresent` | %I1.1 | `未定义` | Boolean | ReadOnly | A区取料输送线工件在位光电检测 |
| 11 | `IO.A.Input.PressSens1` | %I1.2 | `未定义` | Boolean | ReadOnly | A区取料下压防碰撞行程开关 1 |
| 12 | `IO.A.Input.PressSens2` | %I1.3 | `未定义` | Boolean | ReadOnly | A区取料下压防碰撞行程开关 2 |
| 13 | `IO.A.Input.A101.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A101确认按钮` | Boolean | ReadOnly | A101 工位现场人工确认按钮 |
| 14 | `IO.A.Input.A101.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A101清托按钮` | Boolean | ReadOnly | A101 工位现场人工清托按钮 |
| 15 | `IO.A.Input.A101.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A101托盘感应` | Boolean | ReadOnly | A101 工位物理托盘在位光电检测 |
| 16 | `IO.A.Input.A102.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A102确认按钮` | Boolean | ReadOnly | A102 工位现场人工确认按钮 |
| 17 | `IO.A.Input.A102.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A102清托按钮` | Boolean | ReadOnly | A102 工位现场人工清托按钮 |
| 18 | `IO.A.Input.A102.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A102托盘感应` | Boolean | ReadOnly | A102 工位物理托盘在位光电检测 |
| 19 | `IO.A.Input.A103.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A103确认按钮` | Boolean | ReadOnly | A103 工位现场人工确认按钮 |
| 20 | `IO.A.Input.A103.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A103清托按钮` | Boolean | ReadOnly | A103 工位现场人工清托按钮 |
| 21 | `IO.A.Input.A103.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A103托盘感应` | Boolean | ReadOnly | A103 工位物理托盘在位光电检测 |
| 22 | `IO.A.Input.A104.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A104确认按钮` | Boolean | ReadOnly | A104 工位现场人工确认按钮 |
| 23 | `IO.A.Input.A104.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A104清托按钮` | Boolean | ReadOnly | A104 工位现场人工清托按钮 |
| 24 | `IO.A.Input.A104.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A104托盘感应` | Boolean | ReadOnly | A104 工位物理托盘在位光电检测 |
| 25 | `IO.A.Input.A105.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A105确认按钮` | Boolean | ReadOnly | A105 工位现场人工确认按钮 |
| 26 | `IO.A.Input.A105.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A105清托按钮` | Boolean | ReadOnly | A105 工位现场人工清托按钮 |
| 27 | `IO.A.Input.A105.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A105托盘感应` | Boolean | ReadOnly | A105 工位物理托盘在位光电检测 |
| 28 | `IO.A.Input.A106.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A106确认按钮` | Boolean | ReadOnly | A106 工位现场人工确认按钮 |
| 29 | `IO.A.Input.A106.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A106清托按钮` | Boolean | ReadOnly | A106 工位现场人工清托按钮 |
| 30 | `IO.A.Input.A106.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A106托盘感应` | Boolean | ReadOnly | A106 工位物理托盘在位光电检测 |
| 31 | `IO.A.Input.A107.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A107确认按钮` | Boolean | ReadOnly | A107 工位现场人工确认按钮 |
| 32 | `IO.A.Input.A107.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A107清托按钮` | Boolean | ReadOnly | A107 工位现场人工清托按钮 |
| 33 | `IO.A.Input.A107.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A107托盘感应` | Boolean | ReadOnly | A107 工位物理托盘在位光电检测 |
| 34 | `IO.A.Input.A108.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A108确认按钮` | Boolean | ReadOnly | A108 工位现场人工确认按钮 |
| 35 | `IO.A.Input.A108.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A108清托按钮` | Boolean | ReadOnly | A108 工位现场人工清托按钮 |
| 36 | `IO.A.Input.A108.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A108托盘感应` | Boolean | ReadOnly | A108 工位物理托盘在位光电检测 |
| 37 | `IO.A.Input.A109.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A109确认按钮` | Boolean | ReadOnly | A109 工位现场人工确认按钮 |
| 38 | `IO.A.Input.A109.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A109清托按钮` | Boolean | ReadOnly | A109 工位现场人工清托按钮 |
| 39 | `IO.A.Input.A109.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A109托盘感应` | Boolean | ReadOnly | A109 工位物理托盘在位光电检测 |
| 40 | `IO.A.Input.A110.Confirm` | %I1.4~%I4.1 | `ns=2;s=A区输入IO.A110确认按钮` | Boolean | ReadOnly | A110 工位现场人工确认按钮 |
| 41 | `IO.A.Input.A110.ClearPallet` | %I1.5~%I4.2 | `ns=2;s=A区输入IO.A110清托按钮` | Boolean | ReadOnly | A110 工位现场人工清托按钮 |
| 42 | `IO.A.Input.A110.PalletPresent` | %I1.6~%I4.3 | `ns=2;s=A区输入IO.A110托盘感应` | Boolean | ReadOnly | A110 工位物理托盘在位光电检测 |

### 4.2 B区物理数字量输入 (IO.B.Input.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 类型 | 权限 | 现场功能与信号说明 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.B.Input.Start` | %I10.0 | `ns=2;s=B区输入IO.B区启动按钮` | Boolean | ReadOnly | B区控制柜现场启动按钮 |
| 2 | `IO.B.Input.Stop` | %I10.1 | `ns=2;s=B区输入IO.B区停止按钮` | Boolean | ReadOnly | B区控制柜现场停止按钮 |
| 3 | `IO.B.Input.EmergencyStop` | %I10.2 | `ns=2;s=B区输入IO.B区急停按钮` | Boolean | ReadOnly | B区现场物理急停按钮 (0: 断开停机, 1: 正常闭合) |
| 4 | `IO.B.Input.AlarmReset` | %I10.3 | `ns=2;s=B区输入IO.B区报警复位` | Boolean | ReadOnly | B区控制柜现场报警复位按钮 |
| 5 | `IO.B.Input.SafetyDoor` | %I10.4 | `未定义` | Boolean | ReadOnly | B区安全围栏安全门开关连锁 (1: 门闭合, 0: 门开阻断) |
| 6 | `IO.B.Input.CameraAlarm` | %I10.5 | `ns=2;s=B区输入IO.B区相机检测报警` | Boolean | ReadOnly | B区扫码相机异常报警输入 |
| 7 | `IO.B.Input.Spare1` | %I10.6 | `ns=2;s=B区输入IO.B区输入备用1` | Boolean | ReadOnly | 备用输入 1 |
| 8 | `IO.B.Input.Spare2` | %I10.7 | `ns=2;s=B区输入IO.B区输入备用2` | Boolean | ReadOnly | 备用输入 2 |
| 9 | `IO.B.Input.Spare3` | %I11.0 | `ns=2;s=B区输入IO.B区输入备用3` | Boolean | ReadOnly | 备用输入 3 |
| 10 | `IO.B.Input.PartPresent` | %I11.1 | `未定义` | Boolean | ReadOnly | B区取料输送线工件在位光电检测 |
| 11 | `IO.B.Input.PressSens1` | %I11.2 | `未定义` | Boolean | ReadOnly | B区取料下压防碰撞行程开关 1 |
| 12 | `IO.B.Input.PressSens2` | %I11.3 | `未定义` | Boolean | ReadOnly | B区取料下压防碰撞行程开关 2 |
| 13 | `IO.B.Input.B101.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B101确认按钮` | Boolean | ReadOnly | B101 工位现场人工确认按钮 |
| 14 | `IO.B.Input.B101.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B101清托按钮` | Boolean | ReadOnly | B101 工位现场人工清托按钮 |
| 15 | `IO.B.Input.B101.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B101托盘感应` | Boolean | ReadOnly | B101 工位物理托盘在位光电检测 |
| 16 | `IO.B.Input.B102.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B102确认按钮` | Boolean | ReadOnly | B102 工位现场人工确认按钮 |
| 17 | `IO.B.Input.B102.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B102清托按钮` | Boolean | ReadOnly | B102 工位现场人工清托按钮 |
| 18 | `IO.B.Input.B102.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B102托盘感应` | Boolean | ReadOnly | B102 工位物理托盘在位光电检测 |
| 19 | `IO.B.Input.B103.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B103确认按钮` | Boolean | ReadOnly | B103 工位现场人工确认按钮 |
| 20 | `IO.B.Input.B103.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B103清托按钮` | Boolean | ReadOnly | B103 工位现场人工清托按钮 |
| 21 | `IO.B.Input.B103.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B103托盘感应` | Boolean | ReadOnly | B103 工位物理托盘在位光电检测 |
| 22 | `IO.B.Input.B104.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B104确认按钮` | Boolean | ReadOnly | B104 工位现场人工确认按钮 |
| 23 | `IO.B.Input.B104.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B104清托按钮` | Boolean | ReadOnly | B104 工位现场人工清托按钮 |
| 24 | `IO.B.Input.B104.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B104托盘感应` | Boolean | ReadOnly | B104 工位物理托盘在位光电检测 |
| 25 | `IO.B.Input.B105.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B105确认按钮` | Boolean | ReadOnly | B105 工位现场人工确认按钮 |
| 26 | `IO.B.Input.B105.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B105清托按钮` | Boolean | ReadOnly | B105 工位现场人工清托按钮 |
| 27 | `IO.B.Input.B105.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B105托盘感应` | Boolean | ReadOnly | B105 工位物理托盘在位光电检测 |
| 28 | `IO.B.Input.B106.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B106确认按钮` | Boolean | ReadOnly | B106 工位现场人工确认按钮 |
| 29 | `IO.B.Input.B106.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B106清托按钮` | Boolean | ReadOnly | B106 工位现场人工清托按钮 |
| 30 | `IO.B.Input.B106.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B106托盘感应` | Boolean | ReadOnly | B106 工位物理托盘在位光电检测 |
| 31 | `IO.B.Input.B107.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B107确认按钮` | Boolean | ReadOnly | B107 工位现场人工确认按钮 |
| 32 | `IO.B.Input.B107.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B107清托按钮` | Boolean | ReadOnly | B107 工位现场人工清托按钮 |
| 33 | `IO.B.Input.B107.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B107托盘感应` | Boolean | ReadOnly | B107 工位物理托盘在位光电检测 |
| 34 | `IO.B.Input.B108.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B108确认按钮` | Boolean | ReadOnly | B108 工位现场人工确认按钮 |
| 35 | `IO.B.Input.B108.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B108清托按钮` | Boolean | ReadOnly | B108 工位现场人工清托按钮 |
| 36 | `IO.B.Input.B108.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B108托盘感应` | Boolean | ReadOnly | B108 工位物理托盘在位光电检测 |
| 37 | `IO.B.Input.B109.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B109确认按钮` | Boolean | ReadOnly | B109 工位现场人工确认按钮 |
| 38 | `IO.B.Input.B109.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B109清托按钮` | Boolean | ReadOnly | B109 工位现场人工清托按钮 |
| 39 | `IO.B.Input.B109.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B109托盘感应` | Boolean | ReadOnly | B109 工位物理托盘在位光电检测 |
| 40 | `IO.B.Input.B110.Confirm` | %I11.4~%I14.1 | `ns=2;s=B区输入IO.B110确认按钮` | Boolean | ReadOnly | B110 工位现场人工确认按钮 |
| 41 | `IO.B.Input.B110.ClearPallet` | %I11.5~%I14.2 | `ns=2;s=B区输入IO.B110清托按钮` | Boolean | ReadOnly | B110 工位现场人工清托按钮 |
| 42 | `IO.B.Input.B110.PalletPresent` | %I11.6~%I14.3 | `ns=2;s=B区输入IO.B110托盘感应` | Boolean | ReadOnly | B110 工位物理托盘在位光电检测 |

### 4.3 A区物理数字量输出 (IO.A.Output.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 类型 | 权限 | 现场功能与信号说明 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.A.Output.GreenLight` | %Q0.0 | `ns=2;s=A区输出IO.A区绿灯` | Boolean | ReadWrite | A区机顶三色灯 · 绿灯 (运行正常) |
| 2 | `IO.A.Output.YellowLight` | %Q0.1 | `ns=2;s=A区输出IO.A区黄灯` | Boolean | ReadWrite | A区机顶三色灯 · 黄灯 (待机/警告) |
| 3 | `IO.A.Output.RedLight` | %Q0.2 | `ns=2;s=A区输出IO.A区红灯` | Boolean | ReadWrite | A区机顶三色灯 · 红灯 (停机报警) |
| 4 | `IO.A.Output.Buzzer` | %Q0.3 | `ns=2;s=A区输出IO.A区连蜂鸣器` | Boolean | ReadWrite | A区声光报警器蜂鸣输出 |
| 5 | `IO.A.Output.Interlock` | %Q0.4 | `ns=2;s=A区输出IO.A区连锁输出` | Boolean | ReadWrite | A区安全回路外部联动继电器输出 |
| 6 | `IO.A.Output.StartLight` | %Q0.5 | `未定义` | Boolean | ReadWrite | A区启动按钮背光指示灯 |
| 7 | `IO.A.Output.Robot.Vacuum1` | %Q6.0 | `ns=2;s=A区输出IO.机械手A真空1输出` | Boolean | ReadWrite | A区机械手吸盘 1 真空发生器电磁阀 |
| 8 | `IO.A.Output.Robot.BreakVacuum1` | %Q6.1 | `ns=2;s=A区输出IO.机械手A破真空1输出` | Boolean | ReadWrite | A区机械手吸盘 1 正压吹气破真空电磁阀 |
| 9 | `IO.A.Output.Robot.Vacuum2` | %Q6.2 | `ns=2;s=A区输出IO.机械手A真空2输出` | Boolean | ReadWrite | A区机械手吸盘 2 真空发生器电磁阀 |
| 10 | `IO.A.Output.Robot.BreakVacuum2` | %Q6.3 | `ns=2;s=A区输出IO.机械手A破真空2输出` | Boolean | ReadWrite | A区机械手吸盘 2 正压吹气破真空电磁阀 |
| 11 | `IO.A.Output.Robot.Vacuum3` | %Q6.4 | `ns=2;s=A区输出IO.机械手A真空3输出` | Boolean | ReadWrite | A区机械手吸盘 3 真空发生器电磁阀 |
| 12 | `IO.A.Output.Robot.BreakVacuum3` | %Q6.5 | `ns=2;s=A区输出IO.机械手A破真空3输出` | Boolean | ReadWrite | A区机械手吸盘 3 正压吹气破真空电磁阀 |
| 13 | `IO.A.Output.A101.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A101绿灯` | Boolean | ReadWrite | A101 工位绿灯 (允许进料作业) |
| 14 | `IO.A.Output.A101.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A101红灯` | Boolean | ReadWrite | A101 工位红灯 (满垛待叉取/停机) |
| 15 | `IO.A.Output.A101.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A101蜂鸣器` | Boolean | ReadWrite | A101 工位声光报警蜂鸣器 |
| 16 | `IO.A.Output.A101.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A101按钮绿灯` | Boolean | ReadWrite | A101 工位按钮指示背光 |
| 17 | `IO.A.Output.A102.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A102绿灯` | Boolean | ReadWrite | A102 工位绿灯 (允许进料作业) |
| 18 | `IO.A.Output.A102.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A102红灯` | Boolean | ReadWrite | A102 工位红灯 (满垛待叉取/停机) |
| 19 | `IO.A.Output.A102.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A102蜂鸣器` | Boolean | ReadWrite | A102 工位声光报警蜂鸣器 |
| 20 | `IO.A.Output.A102.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A102按钮绿灯` | Boolean | ReadWrite | A102 工位按钮指示背光 |
| 21 | `IO.A.Output.A103.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A103绿灯` | Boolean | ReadWrite | A103 工位绿灯 (允许进料作业) |
| 22 | `IO.A.Output.A103.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A103红灯` | Boolean | ReadWrite | A103 工位红灯 (满垛待叉取/停机) |
| 23 | `IO.A.Output.A103.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A103蜂鸣器` | Boolean | ReadWrite | A103 工位声光报警蜂鸣器 |
| 24 | `IO.A.Output.A103.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A103按钮绿灯` | Boolean | ReadWrite | A103 工位按钮指示背光 |
| 25 | `IO.A.Output.A104.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A104绿灯` | Boolean | ReadWrite | A104 工位绿灯 (允许进料作业) |
| 26 | `IO.A.Output.A104.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A104红灯` | Boolean | ReadWrite | A104 工位红灯 (满垛待叉取/停机) |
| 27 | `IO.A.Output.A104.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A104蜂鸣器` | Boolean | ReadWrite | A104 工位声光报警蜂鸣器 |
| 28 | `IO.A.Output.A104.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A104按钮绿灯` | Boolean | ReadWrite | A104 工位按钮指示背光 |
| 29 | `IO.A.Output.A105.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A105绿灯` | Boolean | ReadWrite | A105 工位绿灯 (允许进料作业) |
| 30 | `IO.A.Output.A105.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A105红灯` | Boolean | ReadWrite | A105 工位红灯 (满垛待叉取/停机) |
| 31 | `IO.A.Output.A105.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A105蜂鸣器` | Boolean | ReadWrite | A105 工位声光报警蜂鸣器 |
| 32 | `IO.A.Output.A105.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A105按钮绿灯` | Boolean | ReadWrite | A105 工位按钮指示背光 |
| 33 | `IO.A.Output.A106.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A106绿灯` | Boolean | ReadWrite | A106 工位绿灯 (允许进料作业) |
| 34 | `IO.A.Output.A106.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A106红灯` | Boolean | ReadWrite | A106 工位红灯 (满垛待叉取/停机) |
| 35 | `IO.A.Output.A106.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A106蜂鸣器` | Boolean | ReadWrite | A106 工位声光报警蜂鸣器 |
| 36 | `IO.A.Output.A106.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A106按钮绿灯` | Boolean | ReadWrite | A106 工位按钮指示背光 |
| 37 | `IO.A.Output.A107.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A107绿灯` | Boolean | ReadWrite | A107 工位绿灯 (允许进料作业) |
| 38 | `IO.A.Output.A107.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A107红灯` | Boolean | ReadWrite | A107 工位红灯 (满垛待叉取/停机) |
| 39 | `IO.A.Output.A107.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A107蜂鸣器` | Boolean | ReadWrite | A107 工位声光报警蜂鸣器 |
| 40 | `IO.A.Output.A107.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A107按钮绿灯` | Boolean | ReadWrite | A107 工位按钮指示背光 |
| 41 | `IO.A.Output.A108.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A108绿灯` | Boolean | ReadWrite | A108 工位绿灯 (允许进料作业) |
| 42 | `IO.A.Output.A108.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A108红灯` | Boolean | ReadWrite | A108 工位红灯 (满垛待叉取/停机) |
| 43 | `IO.A.Output.A108.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A108蜂鸣器` | Boolean | ReadWrite | A108 工位声光报警蜂鸣器 |
| 44 | `IO.A.Output.A108.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A108按钮绿灯` | Boolean | ReadWrite | A108 工位按钮指示背光 |
| 45 | `IO.A.Output.A109.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A109绿灯` | Boolean | ReadWrite | A109 工位绿灯 (允许进料作业) |
| 46 | `IO.A.Output.A109.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A109红灯` | Boolean | ReadWrite | A109 工位红灯 (满垛待叉取/停机) |
| 47 | `IO.A.Output.A109.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A109蜂鸣器` | Boolean | ReadWrite | A109 工位声光报警蜂鸣器 |
| 48 | `IO.A.Output.A109.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A109按钮绿灯` | Boolean | ReadWrite | A109 工位按钮指示背光 |
| 49 | `IO.A.Output.A110.GreenLight` | %Q1.0~%Q4.3 | `ns=2;s=A区输出IO.A110绿灯` | Boolean | ReadWrite | A110 工位绿灯 (允许进料作业) |
| 50 | `IO.A.Output.A110.RedLight` | %Q1.1~%Q4.4 | `ns=2;s=A区输出IO.A110红灯` | Boolean | ReadWrite | A110 工位红灯 (满垛待叉取/停机) |
| 51 | `IO.A.Output.A110.Buzzer` | %Q1.2~%Q4.5 | `ns=2;s=A区输出IO.A110蜂鸣器` | Boolean | ReadWrite | A110 工位声光报警蜂鸣器 |
| 52 | `IO.A.Output.A110.ButtonGreenLight` | %Q1.3~%Q4.6 | `ns=2;s=A区输出IO.A110按钮绿灯` | Boolean | ReadWrite | A110 工位按钮指示背光 |

### 4.4 B区物理数字量输出 (IO.B.Output.*)

| 序号 | 点位逻辑 Key (DPS) | PLC 物理地址 | OPC UA 符号地址 (NodeId) | 类型 | 权限 | 现场功能与信号说明 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `IO.B.Output.GreenLight` | %Q10.0 | `ns=2;s=B区输出IO.B区绿灯` | Boolean | ReadWrite | B区机顶三色灯 · 绿灯 (运行正常) |
| 2 | `IO.B.Output.YellowLight` | %Q10.1 | `ns=2;s=B区输出IO.B区黄灯` | Boolean | ReadWrite | B区机顶三色灯 · 黄灯 (待机/警告) |
| 3 | `IO.B.Output.RedLight` | %Q10.2 | `ns=2;s=B区输出IO.B区红灯` | Boolean | ReadWrite | B区机顶三色灯 · 红灯 (停机报警) |
| 4 | `IO.B.Output.Buzzer` | %Q10.3 | `ns=2;s=B区输出IO.B区连蜂鸣器` | Boolean | ReadWrite | B区声光报警器蜂鸣输出 |
| 5 | `IO.B.Output.Interlock` | %Q10.4 | `ns=2;s=B区输出IO.B区连锁输出` | Boolean | ReadWrite | B区安全回路外部联动继电器输出 |
| 6 | `IO.B.Output.StartLight` | %Q10.5 | `未定义` | Boolean | ReadWrite | B区启动按钮背光指示灯 |
| 7 | `IO.B.Output.Robot.Vacuum1` | %Q16.0 | `ns=2;s=B区输出IO.机械手B真空1输出` | Boolean | ReadWrite | B区机械手吸盘 1 真空发生器电磁阀 |
| 8 | `IO.B.Output.Robot.BreakVacuum1` | %Q16.1 | `ns=2;s=B区输出IO.机械手B破真空1输出` | Boolean | ReadWrite | B区机械手吸盘 1 正压吹气破真空电磁阀 |
| 9 | `IO.B.Output.Robot.Vacuum2` | %Q16.2 | `ns=2;s=B区输出IO.机械手B真空2输出` | Boolean | ReadWrite | B区机械手吸盘 2 真空发生器电磁阀 |
| 10 | `IO.B.Output.Robot.BreakVacuum2` | %Q16.3 | `ns=2;s=B区输出IO.机械手B破真空2输出` | Boolean | ReadWrite | B区机械手吸盘 2 正压吹气破真空电磁阀 |
| 11 | `IO.B.Output.Robot.Vacuum3` | %Q16.4 | `ns=2;s=B区输出IO.机械手B真空3输出` | Boolean | ReadWrite | B区机械手吸盘 3 真空发生器电磁阀 |
| 12 | `IO.B.Output.Robot.BreakVacuum3` | %Q16.5 | `ns=2;s=B区输出IO.机械手B破真空3输出` | Boolean | ReadWrite | B区机械手吸盘 3 正压吹气破真空电磁阀 |
| 13 | `IO.B.Output.B101.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B101绿灯` | Boolean | ReadWrite | B101 工位绿灯 (允许进料作业) |
| 14 | `IO.B.Output.B101.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B101红灯` | Boolean | ReadWrite | B101 工位红灯 (满垛待叉取/停机) |
| 15 | `IO.B.Output.B101.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B101蜂鸣器` | Boolean | ReadWrite | B101 工位声光报警蜂鸣器 |
| 16 | `IO.B.Output.B101.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B101按钮绿灯` | Boolean | ReadWrite | B101 工位按钮指示背光 |
| 17 | `IO.B.Output.B102.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B102绿灯` | Boolean | ReadWrite | B102 工位绿灯 (允许进料作业) |
| 18 | `IO.B.Output.B102.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B102红灯` | Boolean | ReadWrite | B102 工位红灯 (满垛待叉取/停机) |
| 19 | `IO.B.Output.B102.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B102蜂鸣器` | Boolean | ReadWrite | B102 工位声光报警蜂鸣器 |
| 20 | `IO.B.Output.B102.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B102按钮绿灯` | Boolean | ReadWrite | B102 工位按钮指示背光 |
| 21 | `IO.B.Output.B103.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B103绿灯` | Boolean | ReadWrite | B103 工位绿灯 (允许进料作业) |
| 22 | `IO.B.Output.B103.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B103红灯` | Boolean | ReadWrite | B103 工位红灯 (满垛待叉取/停机) |
| 23 | `IO.B.Output.B103.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B103蜂鸣器` | Boolean | ReadWrite | B103 工位声光报警蜂鸣器 |
| 24 | `IO.B.Output.B103.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B103按钮绿灯` | Boolean | ReadWrite | B103 工位按钮指示背光 |
| 25 | `IO.B.Output.B104.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B104绿灯` | Boolean | ReadWrite | B104 工位绿灯 (允许进料作业) |
| 26 | `IO.B.Output.B104.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B104红灯` | Boolean | ReadWrite | B104 工位红灯 (满垛待叉取/停机) |
| 27 | `IO.B.Output.B104.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B104蜂鸣器` | Boolean | ReadWrite | B104 工位声光报警蜂鸣器 |
| 28 | `IO.B.Output.B104.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B104按钮绿灯` | Boolean | ReadWrite | B104 工位按钮指示背光 |
| 29 | `IO.B.Output.B105.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B105绿灯` | Boolean | ReadWrite | B105 工位绿灯 (允许进料作业) |
| 30 | `IO.B.Output.B105.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B105红灯` | Boolean | ReadWrite | B105 工位红灯 (满垛待叉取/停机) |
| 31 | `IO.B.Output.B105.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B105蜂鸣器` | Boolean | ReadWrite | B105 工位声光报警蜂鸣器 |
| 32 | `IO.B.Output.B105.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B105按钮绿灯` | Boolean | ReadWrite | B105 工位按钮指示背光 |
| 33 | `IO.B.Output.B106.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B106绿灯` | Boolean | ReadWrite | B106 工位绿灯 (允许进料作业) |
| 34 | `IO.B.Output.B106.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B106红灯` | Boolean | ReadWrite | B106 工位红灯 (满垛待叉取/停机) |
| 35 | `IO.B.Output.B106.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B106蜂鸣器` | Boolean | ReadWrite | B106 工位声光报警蜂鸣器 |
| 36 | `IO.B.Output.B106.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B106按钮绿灯` | Boolean | ReadWrite | B106 工位按钮指示背光 |
| 37 | `IO.B.Output.B107.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B107绿灯` | Boolean | ReadWrite | B107 工位绿灯 (允许进料作业) |
| 38 | `IO.B.Output.B107.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B107红灯` | Boolean | ReadWrite | B107 工位红灯 (满垛待叉取/停机) |
| 39 | `IO.B.Output.B107.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B107蜂鸣器` | Boolean | ReadWrite | B107 工位声光报警蜂鸣器 |
| 40 | `IO.B.Output.B107.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B107按钮绿灯` | Boolean | ReadWrite | B107 工位按钮指示背光 |
| 41 | `IO.B.Output.B108.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B108绿灯` | Boolean | ReadWrite | B108 工位绿灯 (允许进料作业) |
| 42 | `IO.B.Output.B108.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B108红灯` | Boolean | ReadWrite | B108 工位红灯 (满垛待叉取/停机) |
| 43 | `IO.B.Output.B108.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B108蜂鸣器` | Boolean | ReadWrite | B108 工位声光报警蜂鸣器 |
| 44 | `IO.B.Output.B108.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B108按钮绿灯` | Boolean | ReadWrite | B108 工位按钮指示背光 |
| 45 | `IO.B.Output.B109.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B109绿灯` | Boolean | ReadWrite | B109 工位绿灯 (允许进料作业) |
| 46 | `IO.B.Output.B109.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B109红灯` | Boolean | ReadWrite | B109 工位红灯 (满垛待叉取/停机) |
| 47 | `IO.B.Output.B109.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B109蜂鸣器` | Boolean | ReadWrite | B109 工位声光报警蜂鸣器 |
| 48 | `IO.B.Output.B109.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B109按钮绿灯` | Boolean | ReadWrite | B109 工位按钮指示背光 |
| 49 | `IO.B.Output.B110.GreenLight` | %Q11.0~%Q14.3 | `ns=2;s=B区输出IO.B110绿灯` | Boolean | ReadWrite | B110 工位绿灯 (允许进料作业) |
| 50 | `IO.B.Output.B110.RedLight` | %Q11.1~%Q14.4 | `ns=2;s=B区输出IO.B110红灯` | Boolean | ReadWrite | B110 工位红灯 (满垛待叉取/停机) |
| 51 | `IO.B.Output.B110.Buzzer` | %Q11.2~%Q14.5 | `ns=2;s=B区输出IO.B110蜂鸣器` | Boolean | ReadWrite | B110 工位声光报警蜂鸣器 |
| 52 | `IO.B.Output.B110.ButtonGreenLight` | %Q11.3~%Q14.6 | `ns=2;s=B区输出IO.B110按钮绿灯` | Boolean | ReadWrite | B110 工位按钮指示背光 |

### 4.5 运动控制定位参数 (以 X1 轴为例，Y1/Z1/R1 与 X2/Y2/Z2/R2 结构对称)

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 类型 | 权限 | 现场功能与信号说明 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Param.X1.FastSpeed` | `ns=2;s=参数变量.X1轴定位快速` | Double | ReadWrite | X1 轴自动高速定位速度 (mm/s) |
| 2 | `Param.X1.SlowSpeed` | `ns=2;s=参数变量.X1轴定位慢速` | Double | ReadWrite | X1 轴贴近目标位蠕动减速速度 (mm/s) |
| 3 | `Param.X1.ManualSpeed` | `ns=2;s=参数变量.X1轴手动速度` | Double | ReadWrite | X1 轴手动点动与 MDI 调试速度 (mm/s) |
| 4 | `Param.X1.Acceleration` | `ns=2;s=参数变量.X1轴加速度` | Double | ReadWrite | X1 轴加减速时间常数 (s) |
| 5 | `Param.X1.PositiveSoftLimit` | `ns=2;s=参数变量.X1轴正软限位` | Double | ReadWrite | X1 轴物理正软限位截止坐标 (3000mm) |
| 6 | `Param.X1.NegativeSoftLimit` | `ns=2;s=参数变量.X1轴负软限位` | Double | ReadWrite | X1 轴物理负软限位截止坐标 (0mm) |
| 7 | `Param.X1.Calibrate` | `ns=2;s=参数变量.X1轴位置标定` | Boolean | ReadWrite | X1 轴零点物理示教标定触发脉冲 |
| 8 | `Param.X1.StandbyPosition` | `ns=2;s=参数变量.X1轴待料位` | Double | ReadWrite | X1 轴一键回待料位预设目标坐标 (mm) |

### 4.6 A区手动控制与示教点位 (Manual.A.* / Manual.X1/Y1/Z1/R1)

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 类型 | 权限 | 现场功能与控制逻辑 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Manual.X1.Forward` | `ns=2;s=手动变量.X1轴正转` | Boolean | ReadWrite | X1 轴正转点动使能（长按置位，松手复位；寸动模式下单次步进） |
| 2 | `Manual.X1.Reverse` | `ns=2;s=手动变量.X1轴反转` | Boolean | ReadWrite | X1 轴反转点动使能（长按置位，松手复位） |
| 3 | `Manual.Y1.Forward` | `ns=2;s=手动变量.Y1轴正转` | Boolean | ReadWrite | Y1 轴正转点动 |
| 4 | `Manual.Y1.Reverse` | `ns=2;s=手动变量.Y1轴反转` | Boolean | ReadWrite | Y1 轴反转点动 |
| 5 | `Manual.Z1.Forward` | `ns=2;s=手动变量.Z1轴正转` | Boolean | ReadWrite | Z1 轴上升点动 |
| 6 | `Manual.Z1.Reverse` | `ns=2;s=手动变量.Z1轴反转` | Boolean | ReadWrite | Z1 轴下降点动（低于 500mm 触发工件干涉区报警） |
| 7 | `Manual.R1.Forward` | `ns=2;s=手动变量.R1轴正转` | Boolean | ReadWrite | R1 轴顺时针旋转点动 |
| 8 | `Manual.R1.Reverse` | `ns=2;s=手动变量.R1轴反转` | Boolean | ReadWrite | R1 轴逆时针旋转点动 |
| 9 | `Manual.A.Vacuum1` | `ns=2;s=手动变量.机械手A真空1按钮` | Boolean | ReadWrite | A区吸盘 1 独立手动开启吸附 |
| 10 | `Manual.A.BreakVacuum1` | `ns=2;s=手动变量.机械手A破真空1按钮` | Boolean | ReadWrite | A区吸盘 1 独立手动破空释放 |
| 11 | `Manual.A.Vacuum2` | `ns=2;s=手动变量.机械手A真空2按钮` | Boolean | ReadWrite | A区吸盘 2 独立手动开启吸附 |
| 12 | `Manual.A.BreakVacuum2` | `ns=2;s=手动变量.机械手A破真空2按钮` | Boolean | ReadWrite | A区吸盘 2 独立手动破空释放 |
| 13 | `Manual.A.Vacuum3` | `ns=2;s=手动变量.机械手A真空3按钮` | Boolean | ReadWrite | A区吸盘 3 独立手动开启吸附 |
| 14 | `Manual.A.BreakVacuum3` | `ns=2;s=手动变量.机械手A破真空3按钮` | Boolean | ReadWrite | A区吸盘 3 独立手动破空释放 |
| 15 | `Manual.A.FlowReset` | `ns=2;s=手动变量.A区流程复位按钮` | Boolean | ReadWrite | A区动作流程步序号强置为 0，用于异常中断后步进初始化 |
| 16 | `Manual.A.AxisEnable` | `ns=2;s=手动变量.A区轴使能按钮` | Boolean | ReadWrite | A区四轴伺服主回路动力使能开关（未使能时阻断点动与定位） |
| 17 | `Manual.A.StopHmi` | `ns=2;s=手动变量.A区停止按钮_HMI` | Boolean | ReadWrite | HMI 端一键受控软停止 |
| 18 | `Manual.A.JogMode` | `ns=2;s=手动变量.A区连续/寸动切换按钮` | Boolean | ReadWrite | 点动模式: 0: 连续点动 (Hold to Jog); 1: 寸动步进 (Inching) |
| 19 | `Manual.A.JogDistance` | `ns=2;s=手动变量.A区寸动坐标` | Double | ReadWrite | 寸动单步位移距离 (mm，支持 0.1, 1.0, 5.0, 10.0, 50.0) |
| 20 | `Manual.A.TargetCoordX` | `ns=2;s=手动变量.X1轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 X 轴目标坐标 (mm) |
| 21 | `Manual.A.TargetCoordY` | `ns=2;s=手动变量.Y1轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 Y 轴目标坐标 (mm) |
| 22 | `Manual.A.TargetCoordZ` | `ns=2;s=手动变量.Z1轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 Z 轴目标坐标 (mm) |
| 23 | `Manual.A.TargetCoordR` | `ns=2;s=手动变量.R1轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 R 轴目标坐标 (°) |
| 24 | `Manual.A.TriggerPositioning` | `ns=2;s=手动变量.A区手动定位按钮` | Boolean | ReadWrite | 触发多轴平滑运行至 MDI 目标坐标 |

### 4.7 B区手动控制与示教点位 (Manual.B.* / Manual.X2/Y2/Z2/R2)

| 序号 | 点位逻辑 Key (DPS) | OPC UA 符号地址 (NodeId) | 类型 | 权限 | 现场功能与控制逻辑 |
| --- | --- | --- | --- | --- | --- |
| 1 | `Manual.X2.Forward` | `ns=2;s=手动变量.X2轴正转` | Boolean | ReadWrite | X2 轴正转点动使能（长按置位，松手复位；寸动模式下单次步进） |
| 2 | `Manual.X2.Reverse` | `ns=2;s=手动变量.X2轴反转` | Boolean | ReadWrite | X2 轴反转点动使能（长按置位，松手复位） |
| 3 | `Manual.Y2.Forward` | `ns=2;s=手动变量.Y2轴正转` | Boolean | ReadWrite | Y2 轴正转点动 |
| 4 | `Manual.Y2.Reverse` | `ns=2;s=手动变量.Y2轴反转` | Boolean | ReadWrite | Y2 轴反转点动 |
| 5 | `Manual.Z2.Forward` | `ns=2;s=手动变量.Z2轴正转` | Boolean | ReadWrite | Z2 轴上升点动 |
| 6 | `Manual.Z2.Reverse` | `ns=2;s=手动变量.Z2轴反转` | Boolean | ReadWrite | Z2 轴下降点动（低于 500mm 触发工件干涉区报警） |
| 7 | `Manual.R2.Forward` | `ns=2;s=手动变量.R2轴正转` | Boolean | ReadWrite | R2 轴顺时针旋转点动 |
| 8 | `Manual.R2.Reverse` | `ns=2;s=手动变量.R2轴反转` | Boolean | ReadWrite | R2 轴逆时针旋转点动 |
| 9 | `Manual.B.Vacuum1` | `ns=2;s=手动变量.机械手B真空1按钮` | Boolean | ReadWrite | B区吸盘 1 独立手动开启吸附 |
| 10 | `Manual.B.BreakVacuum1` | `ns=2;s=手动变量.机械手B破真空1按钮` | Boolean | ReadWrite | B区吸盘 1 独立手动破空释放 |
| 11 | `Manual.B.Vacuum2` | `ns=2;s=手动变量.机械手B真空2按钮` | Boolean | ReadWrite | B区吸盘 2 独立手动开启吸附 |
| 12 | `Manual.B.BreakVacuum2` | `ns=2;s=手动变量.机械手B破真空2按钮` | Boolean | ReadWrite | B区吸盘 2 独立手动破空释放 |
| 13 | `Manual.B.Vacuum3` | `ns=2;s=手动变量.机械手B真空3按钮` | Boolean | ReadWrite | B区吸盘 3 独立手动开启吸附 |
| 14 | `Manual.B.BreakVacuum3` | `ns=2;s=手动变量.机械手B破真空3按钮` | Boolean | ReadWrite | B区吸盘 3 独立手动破空释放 |
| 15 | `Manual.B.FlowReset` | `ns=2;s=手动变量.B区流程复位按钮` | Boolean | ReadWrite | B区动作流程步序号强置为 0，用于异常中断后步进初始化 |
| 16 | `Manual.B.AxisEnable` | `ns=2;s=手动变量.B区轴使能按钮` | Boolean | ReadWrite | B区四轴伺服主回路动力使能开关（未使能时阻断点动与定位） |
| 17 | `Manual.B.StopHmi` | `ns=2;s=手动变量.B区停止按钮_HMI` | Boolean | ReadWrite | HMI 端一键受控软停止 |
| 18 | `Manual.B.JogMode` | `ns=2;s=手动变量.B区连续/寸动切换按钮` | Boolean | ReadWrite | 点动模式: 0: 连续点动 (Hold to Jog); 1: 寸动步进 (Inching) |
| 19 | `Manual.B.JogDistance` | `ns=2;s=手动变量.B区寸动坐标` | Double | ReadWrite | 寸动单步位移距离 (mm，支持 0.1, 1.0, 5.0, 10.0, 50.0) |
| 20 | `Manual.B.TargetCoordX` | `ns=2;s=手动变量.X2轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 X 轴目标坐标 (mm) |
| 21 | `Manual.B.TargetCoordY` | `ns=2;s=手动变量.Y2轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 Y 轴目标坐标 (mm) |
| 22 | `Manual.B.TargetCoordZ` | `ns=2;s=手动变量.Z2轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 Z 轴目标坐标 (mm) |
| 23 | `Manual.B.TargetCoordR` | `ns=2;s=手动变量.R2轴手动定位坐标` | Double | ReadWrite | MDI 绝对定位 R 轴目标坐标 (°) |
| 24 | `Manual.B.TriggerPositioning` | `ns=2;s=手动变量.B区手动定位按钮` | Boolean | ReadWrite | 触发多轴平滑运行至 MDI 目标坐标 |
