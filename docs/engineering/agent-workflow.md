---
documentId: DPS-AGENT-WORKFLOW
title: DPS Agent 工作流
version: 1.0.0
status: Active
canonical: true
documentType: engineering-workflow
---

# DPS Agent 工作流

## 一页交付流程

```mermaid
flowchart LR
    事实源[读取事实源] --> 校准[核对源码与测试]
    校准 --> 规格[Work Item spec]
    规格 --> 实现[实现与测试]
    实现 --> 提交[实现 commit]
    提交 --> 验证[clean commit verify]
    验证 --> 证据[evidence.json]
    证据 --> 证据提交[Evidence commit]
```

| 中文概念 | Code / API 映射 | 含义 |
|---|---|---|
| 规格冲突 | `SPEC_CONFLICT` | 同级事实源冲突，受影响工作停止 |
| 待确认阻断 | `BLOCKED_TBC` | 软件边界可完成，但生产事实缺失 |
| 环境阻断 | `BLOCKED_ENVIRONMENT` | 需要真实设备或现场环境证据 |
| 已验证 | `PASS` | canonical 命令实际成功且 Evidence 可定位 |

## 触发 Work Item

满足任一条件即创建 `docs/work-items/<id>/spec.md`：Contract、Migration / Persistence、Security、Recovery、Release 的机制/行为变更，或高风险/明显跨层行为变更。仅修改拼写、格式、注释或说明性链接等不改变语义的维护，按轻量局部任务交付。

简单、局部、可逆的修改可直接以清晰 commit 和风险匹配测试交付。

## 开始前校准

以下校准按任务实际受影响边界选择；已知事实源位置时无需遍历文档地图，不涉及的 Migration、Contract 或现场门禁无需展开检查。

1. 读取 `AGENTS.md` 和任务相关 canonical sources；需要定位事实源时使用文档地图。
2. 检查受影响的真实源码、Migration、Contract 与测试，区分目标事实和当前证据。
3. 识别受影响范围内的 Requirement ID、失败路径、TBC、non-goals 与验证门禁。
4. Work Item 不得覆盖 canonical source。若描述存在书写偏差，按 `AGENTS.md` 的事实优先级修正；仅当同级事实源相互矛盾时返回 `SPEC_CONFLICT` 并暂停受影响工作。需要新业务决策时列出待决策项，仅暂停依赖该决定的工作。

## 实施顺序

```text
Contract / Invariant → Domain → Application → Persistence
→ Device / External Port → Adapter / Simulator → API → HMI
→ Integration Test → Fault Injection
```

上述顺序为跨层特性的完整依赖拓扑。局部任务仅处理实际受影响层级，无需遍历无关层。只实施已确认差距，不因计划中存在某项就重建已有且已验证的能力。

## 外部副作用自审

| 问题 | 必须证明的结果 |
|---|---|
| 断网发生在派发之后 | 不把未知结果错误标记为失败或成功 |
| 进程在 DB commit 前后终止 | 业务事实可恢复且不重复推进 |
| 输入重复、乱序或响应丢失 | 幂等键、序列和 Payload 语义稳定 |
| PLC 或设备重启 | Epoch/握手/重同步路径明确 |
| HMI 关闭或 Realtime 断线 | Runtime 独立运行，Projection 可重建 |
| 未知 ErrorCode 或现场值 | fail-closed 并进入 TBC/Unknown 路径 |

## 验证分层

| 层级 | 最低结论 |
|---|---|
| Code Complete | 实现、单元测试、静态检查完成 |
| Feature Verified | Contract、Integration、Simulator/Fault 测试和追踪通过 |
| Production Ready | 阻断 TBC 关闭，HIL/FAT/部署/恢复/长稳 Evidence 到位 |

Code Complete 和 Feature Verified 均不得被描述为 Production Ready。

## Evidence 协议

Evidence 只接受 `PASS / FAIL / NOT_RUN / BLOCKED_TBC / BLOCKED_ENVIRONMENT / SPEC_CONFLICT`。

每条结果至少记录命令、exit code、摘要、原始日志相对路径和 `testedCommit`。不得输出 secret，不得把代码阅读或计划勾选伪装成实际执行。

实现 commit 后工作树必须 clean。验证引用该 commit；随后只提交小型 `evidence.json`，形成独立 Evidence commit。
