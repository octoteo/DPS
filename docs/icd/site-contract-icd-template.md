# DPS 现场 Contract / ICD 模板

> 模板状态：Draft Template。复制本模板创建具体 Site Contract；不得在模板中写入演示 IP、Port、NodeId、重量、公差、坐标或厂家命令。

## 0. 使用规则

- 所有未确认值填写 `TODO_SITE_CONFIRMATION`，不能留成看似有效的示例值。
- 凭据、密码、证书私钥只填写受控 Secret Reference，不写入本文件。
- 正式工件必须具有唯一 ContractId、Version、SHA256、签署人和生效日期。
- 修改已签署值必须创建新版本；禁止原地覆盖历史签署文件。
- `Signed` 不等于 `Activated`；激活前仍需 Schema/Binding Validation、Contract Test 和 HIL/FAT。
- Canonical SITE ID 以 `docs/traceability/site-id-mapping.md` 为准。

## 1. 文档控制

| 字段 | 值 |
| --- | --- |
| Product | DPS |
| SiteId | `TODO_SITE_CONFIRMATION` |
| ContractId | `TODO_SITE_CONFIRMATION` |
| ContractVersion | `TODO_SITE_CONFIRMATION` |
| Status | Draft / Reviewed / Signed / Activated / Superseded |
| Applicable ReleaseId | `TODO_SITE_CONFIRMATION` |
| API Contract Version | `TODO_SITE_CONFIRMATION` |
| Realtime Contract Version | `TODO_SITE_CONFIRMATION` |
| DPS Schema Version | `TODO_SITE_CONFIRMATION` |
| Identity Schema Version | `TODO_SITE_CONFIRMATION` |
| CreatedAtUtc | `TODO_SITE_CONFIRMATION` |
| EffectiveAtUtc | `TODO_SITE_CONFIRMATION` |
| Supersedes | `TODO_SITE_CONFIRMATION` |
| SHA256 | 签署工件生成后填写 |

## 2. 范围与权威

### 2.1 系统责任

| 事实/动作 | 权威方 | DPS 行为 | HMI 行为 |
| --- | --- | --- | --- |
| 急停、安全门、光栅、安全停止 | Safety PLC / 硬接线安全系统 | 只读、Command 前置门禁，不替代安全控制 | 高优先显示 |
| 机械动作完成 | PLC / Robot Completion | 匹配 CommandId/DoneSeq 后提交业务事实 | 显示已提交状态 |
| Material/Recipe/ProductionPallet 业务事实 | DPS 已提交 `dps.db` | 唯一业务事实写入者 | 只读 Projection |
| 用户身份和权限 | DPS Identity / `identity.db` | 最终 Authentication/Authorization | 可见性与 disabledReason |
| 未确认现场值 | 责任方签署 Contract | 保持 Unconfigured/Unknown | 显示未配置，不猜测 |

### 2.2 关联 SITE 项

| SITE ID | 本 Contract 是否覆盖 | 附件/章节 | 状态 |
| --- | --- | --- | --- |
| `SITE-001` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-002` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-003` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-004` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-005` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-006` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-007` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-008` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-009` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-010` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-011` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-012` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-013` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-014` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-015` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| `SITE-016` | Yes / No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |

## 3. 现场环境与网络

| 项目 | 冻结值 | Owner | Verification |
| --- | --- | --- | --- |
| Windows Edition/Version | `TODO_SITE_CONFIRMATION` | 客户 IT | Compatibility Test |
| Edge Version/Update Policy | `TODO_SITE_CONFIRMATION` | 客户 IT | Kiosk Regression |
| Server Hostname | `TODO_SITE_CONFIRMATION` | 客户 IT | DNS/Host Check |
| DPS Listen Address/Port | `TODO_SITE_CONFIRMATION` | 软件/客户 IT | Port Scan |
| HTTP/HTTPS | `TODO_SITE_CONFIRMATION` | 客户 IT/安全 | Risk/TLS Evidence |
| Approved Client Subnet/IP | `TODO_SITE_CONFIRMATION` | 客户 IT | Firewall Export |
| OT VLAN / Routing Boundary | `TODO_SITE_CONFIRMATION` | 客户 IT | Network Diagram |
| NTP/Time Source | `TODO_SITE_CONFIRMATION` | 客户 IT/PLC | Clock Drift Test |
| Time Zone | `TODO_SITE_CONFIRMATION` | 客户 | UTC Conversion Test |
| Certificate/Trust Reference | `TODO_SITE_CONFIRMATION` | 客户 IT | Certificate Validation |
| Windows Service Identity | `TODO_SITE_CONFIRMATION` | 交付/客户 IT | ACL Audit |
| Kiosk Windows Account | `TODO_SITE_CONFIRMATION` | 交付/客户 IT | Least Privilege Audit |

如采用 LAN HTTP，必须关联 `SEC-RISK-001` 的站点级风险签署、有效期和补偿控制证据。

## 4. Device Ledger

| DeviceId | Name | DeviceType | DeviceProfile@Version | Protocol | ConnectionProfile | BindingProfile@Version | TimingProfile@Version | Criticality | Enabled | Owner |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | No | `TODO_SITE_CONFIRMATION` |

规则：

- `DeviceType` 与 `Protocol` 正交，不能写成 `Robot=OpcUa` 等源码假设。
- 未完成 Binding Compile/Validate 的设备必须 `Enabled=false`。
- Connection/Binding/Timing 变更形成新 Revision 与 ConfigurationHash。

## 5. Logical Point Contract

| SITE ID | DeviceId | LogicalKey | Data Type | Unit | Access | Owner | Required for Ready | Quality Mapping | Freshness Limit | Source Timestamp | Initial Read | Description |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `SITE-003` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Read/Write/Observe | PLC/DPS/Device | Yes/No | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Required/Optional/Unavailable | Yes/No | `TODO_SITE_CONFIRMATION` |

Quality 必须映射到：`Good / Uncertain / Bad / Stale / Unknown`，同时保留原始 `ProtocolStatus`。

## 6. Logical Operation Contract

| SITE ID | DeviceId | OperationKey | Request Schema | Response Schema | Preconditions | Completion Evidence | Idempotency Key | Timeout | Retry Rule | Required Permission | Risk Level |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | CommandId/ReqSeq/DoneSeq | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Normal/High |

Transport Success 不得作为机械完成；Completion Evidence 必须明确来自 PLC/Robot/Device 的何种状态和序列。

## 7. PLC OPC UA ICD

### 7.1 Endpoint 与安全

| 项目 | 冻结值 |
| --- | --- |
| Endpoint URL | `TODO_SITE_CONFIRMATION` |
| Application URI | `TODO_SITE_CONFIRMATION` |
| Security Policy | `TODO_SITE_CONFIRMATION` |
| Message Security Mode | `TODO_SITE_CONFIRMATION` |
| User Token Type | `TODO_SITE_CONFIRMATION` |
| Server Certificate Fingerprint | `TODO_SITE_CONFIRMATION` |
| Client Certificate Reference | `TODO_SITE_CONFIRMATION` |
| Session Timeout | `TODO_SITE_CONFIRMATION` |
| Publishing Interval | `TODO_SITE_CONFIRMATION` |
| Sampling Intervals | `TODO_SITE_CONFIRMATION` |
| KeepAlive/Lifetime | `TODO_SITE_CONFIRMATION` |
| Auto Trust Unknown Certificate | Forbidden |

### 7.2 Point Binding

| SITE ID | LogicalKey | NodeId | Built-in Type | Rank/Length | Access | PLC Owner | DPS Owner | Enum/Scale | Bad/Uncertain Handling | Test Case |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `SITE-003` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Fail Closed/Diagnostic Only | `TODO_SITE_CONFIRMATION` |

## 8. ReqSeq / ResultSeq / DoneSeq 握手

对 S1、S2、Pick1、Pick2、Robot1、Robot2 分别填写，不允许用一份模糊时序覆盖所有流程。

| Flow | Request Owner | ReqSeq Width/Wrap | Result Owner | ResultSeq Rule | Accepted/Executing Owner | DoneSeq Rule | Ack Owner | Reset/Power-cycle Behavior | Duplicate Rule | Out-of-order Rule |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Same result, no duplicate effect | Recovery/Reject |

每条 Flow 附带 Sequence Diagram，至少覆盖：正常、重复 Request、超时、PLC 重启、DPS 重启、Ack 丢失、DoneSeq 冲突、状态倒退。

## 9. Modbus TCP ICD（如适用）

| DeviceId | UnitId | LogicalKey | Area | Address | Quantity | Function Code | Data Type | Byte/Word Order | Scale/Offset | Poll Interval | Write Verification |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |

需额外冻结：持久连接、并发请求限制、Exception Code 映射、连续地址合并边界、Deadline Miss 行为和断线后写入策略。

## 10. Custom TCP ICD（如适用）

| DeviceId | DPS Role | Endpoint | Framing | Encoding | Request Correlation | Heartbeat | Connect Timeout | Command Timeout | Max Frame | CodecId@Version |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | Client/Server | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |

### 10.1 Operation Frame

| OperationKey | Request Frame/Grammar | Response Frame/Grammar | Success Code | Rejection Code | Stable/Quality Semantics | Raw Frame Redaction | Replay Safety |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Safe/Unsafe/Conditional |

禁止将密码、Token、证书私钥或敏感凭据写入 Raw Frame 日志。

## 11. S1 重量与身份 Contract

| 项目 | 冻结值 | SITE ID |
| --- | --- | --- |
| Weight Reference Source | `TODO_SITE_CONFIRMATION` | `SITE-001` |
| Tolerance Type/Value | `TODO_SITE_CONFIRMATION` | `SITE-001` |
| Scale Unit/Precision | `TODO_SITE_CONFIRMATION` | `SITE-001/002` |
| Stable Definition | `TODO_SITE_CONFIRMATION` | `SITE-002` |
| Quality Acceptance | `TODO_SITE_CONFIRMATION` | `SITE-002` |
| Camera/Scale Correlation Window | `TODO_SITE_CONFIRMATION` | `SITE-012` |
| TrackingId/Barcode Uniqueness | `TODO_SITE_CONFIRMATION` | `SITE-004` |
| Barcode → Material Mapping | `TODO_SITE_CONFIRMATION` | `SITE-010` |
| Ambiguous Identity Behavior | Recovery/Explicit Reject，最终值待签署 | `SITE-004/010` |

## 12. S2 Route Contract

| 项目 | 冻结值 | SITE ID |
| --- | --- | --- |
| UPPER Domain | Robot1 / Pick1，现场确认待签署 | `SITE-005/006` |
| LOWER Domain | Robot2 / Pick2，现场确认待签署 | `SITE-005/006` |
| Both Available Priority | `TODO_SITE_CONFIRMATION` | `SITE-005` |
| No Domain Available | Explicit NoRoute/Wait，详细值待签署 | `SITE-005` |
| Route Physical Ack | `TODO_SITE_CONFIRMATION` | `SITE-003` |

S2 Contract 禁止包含最终 PalletStation/XYZR；最终托盘选择只在最终 Pick 请求后发生。

## 13. Robot、Pallet 与 Geometry Contract

### 13.1 Serviceability

| RobotId | PickPoint | Serviceable PalletStations | Shared Reachable Area | Mutual Exclusion Owner | Evidence |
| --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | PLC/Safety/Robot，待签署 | Reachability Test |

### 13.2 Mechanical Constraints

| Constraint | Value/Unit | Owner | SITE ID | Verification |
| --- | --- | --- | --- | --- |
| Mechanical Dimension Min/Max | `TODO_SITE_CONFIRMATION` | 机械 | `SITE-007` | Mechanical Sign-off |
| Gripper Envelope | `TODO_SITE_CONFIRMATION` | 机械/机器人 | `SITE-008` | Physical Test |
| Maximum Box Weight | `TODO_SITE_CONFIRMATION` | 机械/机器人 | `SITE-008` | Load Test |
| Rotation Restrictions | `TODO_SITE_CONFIRMATION` | 机械/机器人 | `SITE-008` | Recipe Validation Test |
| Label Direction Rules | `TODO_SITE_CONFIRMATION` | 工艺 | `SITE-008` | FAT |
| Pallet Effective Area | `TODO_SITE_CONFIRMATION` | 工艺/机械 | `SITE-009` | Geometry Test |
| Maximum Stack Height/Load | `TODO_SITE_CONFIRMATION` | 工艺/机械 | `SITE-009` | FAT/SAT |

### 13.3 Coordinate Systems

| Coordinate System | Definition/Unit | Transform Owner | Calibration Version | Validation |
| --- | --- | --- | --- | --- |
| HMI CAD 1973×532 | Display only；不得参与 XYZR | HMI | Layout Version | UI Test |
| Production World | `TODO_SITE_CONFIRMATION` | 机械/机器人 | `TODO_SITE_CONFIRMATION` | Calibration/HIL |
| Robot Local | `TODO_SITE_CONFIRMATION` | 机器人 | `TODO_SITE_CONFIRMATION` | Robot Test |

## 14. Timing、Quality 与 Freshness

| Flow/Point | Expected Period | Freshness Good | Stale Threshold | Command Timeout | Physical Ack Timeout | Retry Budget | P95 Budget | Owner |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `SITE-012` Owner |

设备采集频率、业务计算预算、SignalR 展示频率分别定义，禁止用 HMI 刷新频率反向决定设备采集周期。

## 15. Recovery / Reconciliation Contract

| 本地事实 | PLC/设备事实 | 允许动作 | 禁止动作 | Audit Evidence |
| --- | --- | --- | --- | --- |
| Outbox 已提交 | 相同 ReqSeq Requested | 重发同一结果 | 重新计算新结果 | CommandId/ReqSeq/Hash |
| Task Active | Accepted/Executing 且 ID 匹配 | 继续等待/查询 | 新建 Task | CommandId/DoneSeq |
| Local Completed | PLC Completed、Ack 未确认 | 只重试 Ack | 再次推进计数 | Tx B/Ack Outbox |
| Local Active | PLC Completed、DoneSeq 匹配 | 一次 Tx B 后 Ack | 重复 Tx B | Unique Evidence |
| ID/Seq 冲突 | 无法证明同一事务 | Recovery | 自动猜测/继续生产 | ReconciliationCase |

人工 Recovery 只能选择签署的动作集合：

| Recovery Action Code | Preconditions | Required Permission | Reauthentication | Reason | Post-read Required | Owner Approval |
| --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `Recovery.Resolve` | Required | Required | Yes | `TODO_SITE_CONFIRMATION` |

## 16. HMI Offline Policy

| 项目 | 冻结值 |
| --- | --- |
| Existing in-flight transactions | `TODO_SITE_CONFIRMATION` |
| Allow new automatic transactions while HMI offline | `TODO_SITE_CONFIRMATION` |
| Required operator confirmation points | `TODO_SITE_CONFIRMATION` |
| Maximum offline duration | `TODO_SITE_CONFIRMATION` |
| Alarm escalation | `TODO_SITE_CONFIRMATION` |
| PLC responsibility | `TODO_SITE_CONFIRMATION` |

关联 `SITE-016`。浏览器进程意外退出本身不能隐式成为安全或生产停止 Contract。

## 17. Retention、Backup 与 Upgrade

| Data Class | Retention | Archive | Deletion Authority | Included in Backup | SITE ID |
| --- | --- | --- | --- | --- | --- |
| Production Trace | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Yes | `SITE-015` |
| Audit/Security Audit | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | System controlled | Yes | `SITE-015` |
| Alarm Events | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | System controlled | Yes | `SITE-015` |
| Raw Device Frames | `TODO_SITE_CONFIRMATION` | Ring buffer/important errors，待签署 | System controlled | Policy dependent | `SITE-015` |
| Runtime Logs | `TODO_SITE_CONFIRMATION` | Rolling files | System controlled | Policy dependent | `SITE-015` |

双数据库 Backup/Restore 必须遵循 `docs/governance/phase-0-deviations-and-gates.md`。

## 18. Contract Test / HIL / FAT

| Test ID | Requirement/SITE | Scenario | Injection/Input | Expected Device State | Expected DPS State | Expected DB/Audit | Evidence | Result |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Normal | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Log/Trace/Screenshot/Packet | Not Run |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Duplicate ReqSeq | Same request ×100 | No duplicate motion | Same result / one effect | Unique constraint holds | Evidence path | Not Run |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Server Kill | Kill at named crash point | PLC factual state retained | Reconcile or Recovery | No duplicate Tx B | Evidence path | Not Run |
| `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Bad/Stale | Inject quality/age | No unsafe command | Fail Closed | Audit/Alarm | Evidence path | Not Run |

最低故障矩阵：断网、PLC 重启、设备重启、DPS 重启、Edge 强杀、Ack 丢失、乱序、重复、旧 Epoch、磁盘满、SQLite busy、Clock Drift、证书拒绝、TCP 分帧错误。

## 19. 偏离

| Deviation ID | Baseline Requirement | Deviation | Residual Risk | Compensating Controls | Owner | Expiry/Review | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `SEC-RISK-001` 或 `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` | Open |

## 20. 签署

签署仅确认本 Contract 中明确列出的事实和责任；不把 DPS 声明为 Functional Safety Component。

| 角色 | 姓名/组织 | 结论 | 日期 | 签名/签章 Reference |
| --- | --- | --- | --- | --- |
| 产品负责人 | `TODO_SITE_CONFIRMATION` | Approve / Reject | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 软件架构 | `TODO_SITE_CONFIRMATION` | Approve / Reject | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| PLC 负责人 | `TODO_SITE_CONFIRMATION` | Approve / Reject | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 设备供应商 | `TODO_SITE_CONFIRMATION` | Approve / Reject | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 机械/机器人 | `TODO_SITE_CONFIRMATION` | Approve / Reject | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 工艺/客户 | `TODO_SITE_CONFIRMATION` | Approve / Reject | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| 客户 IT/安全 | `TODO_SITE_CONFIRMATION` | Approve / Reject | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |
| FAT/SAT 见证 | `TODO_SITE_CONFIRMATION` | Pass / Fail | `TODO_SITE_CONFIRMATION` | `TODO_SITE_CONFIRMATION` |

## 21. Activation Record

| 字段 | 值 |
| --- | --- |
| Activated ContractVersion/SHA256 | `TODO_SITE_CONFIRMATION` |
| ConfigurationRevision/Hash | `TODO_SITE_CONFIRMATION` |
| Binding Validation Report | `TODO_SITE_CONFIRMATION` |
| Contract/HIL/FAT Report | `TODO_SITE_CONFIRMATION` |
| ActivatedBy | `TODO_SITE_CONFIRMATION` |
| ActivatedAtUtc | `TODO_SITE_CONFIRMATION` |
| Previous Active Version | `TODO_SITE_CONFIRMATION` |
| Rollback Result | `TODO_SITE_CONFIRMATION` |
