---
documentId: DPS-WI-RECIPE-PHYSICAL-CORRECTION
title: 配方布局、工艺间隙与层间承托修正
version: 1.0.0
status: Implemented
canonical: false
---

# 配方布局、工艺间隙与层间承托修正

## 目标与范围

```mermaid
flowchart LR
  输入[物料与基线箱数] --> 设计[名义布局与候选]
  设计 --> 校验[间隙 / 标签 / 承托 / 重心]
  校验 -->|通过| 发布[新规则冻结快照]
  校验 -->|冲突| 阻断[保留基线并报告原因]
  发布 --> 门禁[新周期检查当前规则]
```

- 修正原点遮挡、等比例坐标换算、共享层型显示与交替层误标。
- 审计全部 12 个基线和 4 个示例，B/H/J 恢复每层 9/12/9 箱。保留其他尺寸、层数与重量。
- 保留必要工艺间隙、减少无依据的大空洞；未冻结现场值保持未评估。
- 非目标：机器人世界坐标、抓具轨迹规划、现场验收及运行中周期重新排布。

## 决策与接口

| 边界 | 规则 |
|---|---|
| 坐标 | 左下角原点，X 向右、Y 向上；保存坐标语义不变 |
| 层规则 | 单层重复 A/A/A；奇偶交替 A/B/A/B，编辑共享层型影响全部引用层 |
| 标签 | 固有贴标面不变；外围朝外，内部箱豁免 |
| 互锁 | 必须实际错缝搭接且满足承托；相同几何不得宣称互锁 |
| 支撑 | 上层足印与下层足印并集的交集面积占比 |
| 重心 | 同规格箱按标称等重量计算每层重心偏移 |
| Contract | API 兼容新增至 3.1.0-candidate；Realtime 保持 2.1.0-candidate |
| 候选查询 | 可选 targetBoxesPerLayer 为 1～100；无法满足时返回明确字段错误，不减箱 |
| 现场快照 | 可选 minimumBoxGapMm，缺失仍可读取历史快照但不能获得当前生产资格 |
| 规则 | recipe-rules/2.0.0；新生产绑定拒绝旧规则快照 |
| 历史 | 已发布内容与运行周期不改；通过新修订重新发布 |

## 异常与现场边界

- J 的 9 箱基线在当前 Right 固有贴标面与外周遮挡模型下存在标签约束冲突；H 的 12 箱当前候选也存在标签违规，保留名义布局并明确阻断，禁止自动发布。
- 是否修改标签工艺、包装姿态或其他现场约束必须由现场确认；本工作项不更改基线箱数解决冲突。
- 未确认最小间隙、抓具释放与退出空间、支撑或重心阈值登记 SITE-022，保持 BLOCKED_TBC。名义零间隙仅用于设计测试。
- 软件几何测试不等于 HIL、FAT、SAT、运输稳定性或 Production Ready。

## 验收与验证

| ID | 条件 | 验证 |
|---|---|---|
| WI-RPC-001 | 16 个模板箱数、尺寸、边界、碰撞与标签缺陷真实可追溯 | 模板逐项单测 |
| WI-RPC-002 | 正间隙、支撑并集、重心与缺失阈值正确处理 | Domain 与前端正负测试 |
| WI-RPC-003 | 发布不能绕过实际物理校验，新周期不能使用旧规则 | API / Domain 命令测试 |
| WI-RPC-004 | 原点无遮挡、比例正确、拖拽往返和共享层选择正确 | 1024/1280/1366/1920 真实浏览器 |
| WI-RPC-005 | 兼容字段、Schema、类型、Manifest、Traceability 一致 | Contract / OpenAPI / drift |

正式验证使用 `powershell -NoProfile -File ./eng/evidence.ps1 -WorkItemId recipe-layout-physical-correction -Profile Full`。
选择 Full 的依据是 Contract、发布与生产门禁跨层变更，Build 或单测不足以作为正式 Evidence。
实现提交必须 clean；后续 Evidence Commit 只包含本工作项 evidence.json。日志保留在 ignored artifacts/evidence/。
当前宿主同时安装 Windows PowerShell 与 PowerShell 7，验证子进程隔离 `PSModulePath` 为当前 Windows PowerShell 的 `$PSHOME/Modules`，避免加载不匹配的 Utility 模块而缺少 `Get-FileHash`。仍使用完整 canonical Evidence 入口及真实 SHA-256 与签名、升级回滚校验。

## 交付边界

配方专项测试和真实视口验证已覆盖本次行为。正式 Full 结果以 evidence.json 为准，非 PASS 时仅交付 Draft PR，不声明可合并。
窄屏工作区将画布置于上方，配方库与 340px 参数面板置于下方，在工作区内部纵向滚动；宽屏保留三栏。真实盒模型验证同时检查三栏未被裁切及各面板没有横向溢出，画布工艺间隙下限读取现场快照，缺失时明确显示待现场确认。
当前 main 基线存在设备页面 ESLint、样式与格式错误；原始 HEAD 副本已复现。响应式用例的版本文字断言也与现有状态轨不一致，基线副本同样失败。
用户已授权最小修复上述基线门禁错误：修正类型判断、JSON 原始值转换、动态属性删除、现有样式与格式；响应式测试按现有软件版本显示和完整诊断提示校验，保留版本不兼容状态、双语业务检查及真实尺寸断言，并明确断言参数台账不暴露内部版本列。不得放宽断言或跳过测试获得 PASS。现场 SITE-022 保持 Open，与软件验证结果分开披露。
完整 E2E 的 11 worker 冷启动在路由懒加载时出现 5 项首轮超时、重试通过；CI 限制为 4 worker，与后端验证的并发预算一致。用例、视口、超时、重试次数与断言不变，原始 trace 保留在 ignored artifacts/evidence/recipe-gates-preflight-20261014/。
Full 发现既有 TCP 拒绝连接用例释放临时端口后被其他监听复用；测试改为在断言期间持有独占绑定但不监听的 Socket，保持真实 TCP 连接、ConnectionFailed 异常及断开状态断言，不更改生产通信实现。
Simulator 进程启动测试在进程运行期间持续消费已重定向的标准输出与错误流，避免管道写满阻塞；失败信息包含真实进程输出。进程参数、HTTP 成功响应断言和等待期限保持不变。
