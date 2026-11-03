# Work Item: 单物理PLC承载双码垛机械手点位正交拆分与仿真闭环 (`split-robot-device-points`)

- **Work Item ID**: `split-robot-device-points`
- **状态 (Status)**: `Verified`
- **分支规范**: `feat/split-robot-device-points`
- **事实源与关联文档**:
  - [ADR-0010: 单物理PLC承载双码垛机械手架构决策与正交分区](../../adr/0010-single-plc-dual-robot-partitioning.md)
  - [AGENTS.md 架构不变量第 14 条](../../../AGENTS.md)
  - [设备通讯架构设计](../../architecture/device-communication.md)
  - [码垛机信号交互表 V1.2](../../architecture/palletizer-signal-table-v1.2.md)
  - [系统架构设计 (SAD)](../../architecture/sad.md)
  - [产品需求规格说明书 (PRD)](../../product/prd.md)

---

## 1. 目标与范围 (Goals & Scope)

### 1.1 业务与工程目标

1. **设备点位台账正交拆分与持久化迁移 (`0031_split_robot_device_ledger_points.sql`)**：
   - 彻底打破历史单体 `ROBOT-01` 包含全线 494 个测点的过度集中模型；
   - 通过 Flyway 兼容迁移脚本，将点位正交重构为：
     - `ROBOT-01`（二层 A 区机械手）：绑定 A 区专属（238 点）+ 公共共享（18 点），共计 256 个点位；
     - `ROBOT-02`（一层 B 区机械手）：绑定 B 区专属（238 点）+ 公共共享（18 点），共计 256 个点位；
   - 通信端点统一指向现场西门子 S7-1500 PLC 主控（生产 IP: `192.168.105.20:4840`，本地仿真为 `127.0.0.1:4840`）。

2. **绑定编译器正交专属豁免（Area-Exclusive Exemption）**：
   - 在 `BindingValidator` 编译规则中支持多工区单区机器人放行逻辑；
   - 对 `ROBOT-01` 自动豁免 B 区点位绑定要求，对 `ROBOT-02` 自动豁免 A 区点位绑定要求；
   - 确保单区机器人各自在缺失另一工区点位的情况下仍能独立通过静态编译，保障 All-or-Nothing 整图原子上线。

3. **在线状态看门狗单向脉冲仲裁**：
   - 在上位机在线状态点位 `ns=3;s="上位机读写变量"."上位机在线状态"` 上，由 `ROBOT-01` 维持 1Hz 脉冲写入；
   - `ROBOT-02` 仅以被动订阅模式监听通讯活性，杜绝双写竞态导致的看门狗闪烁断连。

4. **EdgeLink 4840 仿真服务画像同构融合**：
   - 将西门子 S7-1500 的 494 测点全量同构定义融合至 EdgeLink 仿真配置 `PalletizerRobot.V1.json`，节点总数扩充至 1139 个；
   - 彻底修复 `ROBOT-02` 拆分后出现的 `bad 72/228` 节点缺失问题，实现 ROBOT-01 与 ROBOT-02 全量 256 + 256 点位 100.0% 命中（0 缺失）。

5. **前端 HMI 诊断与控制台双机器人分舱验证**：
   - 前端真实接入后端主数据，操作员可在独立 Tab 分舱下清晰查看与操作 `ROBOT-01` 与 `ROBOT-02`；
   - 在真实浏览器视口下完成端到端诊断验证，确认双机器人状态均为通信正常（Ready/Good）。

6. **手动控制台双机械手契约对齐与安全回路分立加固**：
   - 前端 DeviceId 权威化收敛为 `ROBOT-01` 与 `ROBOT-02`；
   - 安全回路（硬件急停、软件急停、安全门互锁、伺服使能）实现双区独立响应式字典，根除工区切换遥测串扰假象；
   - 点位监视器（`ManualPointsExplorer.vue`）默认约束在当前设备 256 点，增加专属(238)/公共(18)/全线总览(494)胶囊及未绑定测点禁止跨设备写入物理防呆。

7. **报警扫描与模态弹窗双机械手路由收敛**：
   - 扩展 `InspectionRuntimeOptions` 增加 `Robot2DeviceId = "ROBOT-02"` 默认配置；
   - `PalletizerAlarmParserService`、`PlcDialogCoordinator` 与 `DeviceAcknowledgePlcDialogCommandExecutor` 正交分流 A/B 区测点读写，彻底根除跨设备读取异常与日志噪音。

### 1.2 非目标 (Non-Goals)

- 不改变车间物理现场 PLC 内部 DB 块与符号命名；
- 不修改既有相机、称重机与主线输送线 PLC 的握手逻辑；
- 不拆分物理网络端口或增加额外的物理硬件。

---

## 2. 关键架构决策与行为规范

1. **单物理连接与共享故障域**：
   - 两个逻辑设备复用单物理会话连接池，降低工控 PLC 会话开销；
   - 物理通信异常（连接断开）作为共享故障向两台逻辑设备同步触发，逻辑业务报警（如单区故障）严格隔离。
2. **点位地址规范化**：
   - 全面清除历史遗留的 `ns=2;s=...` 格式，全量升级为现场真实的西门子符号命名规范 `ns=3;s="..."`。
3. **换行符免疫与迁移稳健性**：
   - 增强迁移管理器校验和计算逻辑，对 CRLF/LF 换行符差异完全免疫，保障跨平台开发与生产部署的确定性。

---

## 3. 验收标准与验证结论 (Acceptance Criteria & Verification)

1. **数据库正交迁移与台账生效**：
   - 执行增量迁移，`ROBOT-01` 与 `ROBOT-02` 设备点位台账成功插入，点位数量各为 256：**PASS**
2. **编译器正交豁免与整图激活**：
   - 运行针对性单元测试 `BindingCompilerTests`（6/6 全部通过），双区单体绑定顺利通过编译：**PASS**
   - 启动系统运行时，6 台设备（相机、称重机、输送线、主控、双机械手）原子整图激活成功：**PASS**
3. **EdgeLink 4840 仿真画像命中率**：
   - 4840 虚拟节点扩充至 1139 个，`ROBOT-01` 与 `ROBOT-02` 测点命中率达到 100.0%（256/256，Bad 测点数为 0）：**PASS**
4. **前端端到端运行态验证**：
   - 通过 Playwright 真实无头浏览器验证 `/devices` 诊断页，`ROBOT-01` 与 `ROBOT-02` 均呈现“通信已建立、数据质量良好、就绪正常”，延迟 < 20ms：**PASS**
5. **手动控制台双工区分立与点位监视器防呆**：
   - 验证 A/B 工区切换、安全回路响应式隔离、256 点绑定约束与非绑定测点禁止写入：**PASS**
6. **报警扫描与模态弹窗双机械手路由收敛**：
   - 验证 `PalletizerAlarmParserService` 与 `PlcDialogCoordinator` 针对 ROBOT-01 (A区) 与 ROBOT-02 (B区) 的正交分流读写，无未知设备异常：**PASS**
7. **工程 Canonical Full 验证**：
   - 遵循改动风险覆盖规则，运行标准全量工程验证 `eng/evidence.ps1 -WorkItemId split-robot-device-points -Profile Full`：**PASS**
