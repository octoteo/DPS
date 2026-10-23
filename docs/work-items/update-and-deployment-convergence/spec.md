---
documentId: DPS-WI-UPDATE-DEPLOYMENT-CONVERGENCE
title: 系统更新完善与一体机一键智能部署收口
version: 1.0.0
status: Implemented
canonical: false
---

# 系统更新完善与一体机一键智能部署收口

## 1. 目标

1. **HMI 系统升级页面规范化收口**：重构 `UpgradeView.vue`，彻底消除原型期草稿文案与无效的 disabled 按钮。基于服务端 `bootstrap` 响应，将其构建为专业的“系统部署版本投影与离线运维指引”界面，展示 Server/HMI 生产发布版本、契约版本、双库迁移架构版本及同源匹配状态。
2. **操作门禁矩阵与路由对齐**：在 `contracts/operation-gate-matrix.json` 中将 `/manual` 路由的 `implementation` 从遗留的 `PlaceholderDisabled` 正式修正为 `ReadProjection`，与已联调完毕的手动控制台保持事实一致，消除发布门禁检查的阻断项。
3. **闭环系统质量追溯矩阵**：在 `contracts/traceability.json` 中将 `TRACE-RELEASE-QUALITY`（关联 `UPD-001..008` 与 `MIG-DATA-001..007`）的状态推进为 `Implemented`，完善其实现与验证证据链。
4. **交付一体机一键智能部署与卸载套件**：编写端到端自动化脚本 `Install-DpsHost.ps1`、`Uninstall-DpsHost.ps1` 以及桌面提权引导启动器 `一键部署.bat` / `一键卸载.bat`，打通自检、ACL 权限、验签释放、双库初始化、Windows 服务托管自愈以及前台 Edge Kiosk 全屏自启动的工业现场交付闭环。

---

## 2. 架构设计与不变量

```mermaid
flowchart TD
    subgraph Host["现场工控一体机 (Windows 10/11 IoT Enterprise)"]
        subgraph Scripts["一键运维套件 (deploy/windows)"]
            Bat["一键部署.bat / 一键卸载.bat<br>(双击管理员提权启动)"]
            Inst["Install-DpsHost.ps1<br>(自检/ACL/验签/释放/初始化/服务/自启)"]
            Uninst["Uninstall-DpsHost.ps1<br>(干净卸载与环境重置)"]
            Bat --> Inst
            Bat --> Uninst
        end

        subgraph Runtime["运行时双进程"]
            Svc["Domec DPS Server<br>(Windows Service 自动恢复守护)"]
            Kiosk["Domec.DPS.KioskLauncher<br>(Edge 全屏 Kiosk 触控壳)"]
            Inst --> Svc
            Inst --> Kiosk
        end

        subgraph HMI["前端用户界面"]
            UV["UpgradeView.vue<br>(只读系统版本投影 + 离线运维 SOP)"]
            Svc --> UV
            Kiosk --> UV
        end
    end
```

### 核心不变量与规则约束
1. **升级生命周期外部独立持有**：工控上位机系统严禁在前端 HMI 提供“在线热更新”按钮；升级与回滚由外部独立程序 `Domec.DPS.Updater.exe` 在停机状态下持有排他锁执行。
2. **版本号与展示规范（AGENTS.md 规则 9）**：前端界面严禁暴露实体内部乐观锁版本号（RowVersion）；仅将系统整体发布版本（ReleaseId）、API 契约版本、实时契约版本和数据库迁移架构版本作为系统只读状态呈现。
3. **界面文案全量纯正简体中文**：遵循 `DESIGN.md` 设计体系，杜绝英文内部字段标签，杜绝页面非预期横向滚动条。
4. **程序与数据目录严格物理隔离**：程序位于 `C:\Program Files\Domec\DPS\current`（只读、同卷整包切换），数据与密钥位于 `C:\ProgramData\Domec\DPS`（受严格 Windows ACL 保护）。

---

## 3. 验收矩阵

| 编号 | 验收条件 | 验证证据 |
|---|---|---|
| `WI-UDC-001` | `UpgradeView.vue` 正确呈现系统发布版本与各契约版本，无禁用占位按钮与内部乐观锁暴露 | 前端组件测试 `upgrade-view.spec.ts` |
| `WI-UDC-002` | `contracts/operation-gate-matrix.json` 中 `/manual` 路由为 `ReadProjection`，解除路由门禁阻断 | `contracts` 校验与 `OperationGateMatrixTests` |
| `WI-UDC-003` | `contracts/traceability.json` 中 `TRACE-RELEASE-QUALITY` 状态为 `Implemented` | `contracts` 追溯检查 |
| `WI-UDC-004` | 提供 `Install-DpsHost.ps1` 支持环境检测、ACL 赋权、验签解压、初始化、服务注册与 Kiosk 配置一键闭环 | 脚本语法解析与 Dry-Run 验证 |
| `WI-UDC-005` | 提供 `Uninstall-DpsHost.ps1` 支持停止服务、删除自启与环境清理 | 脚本语法解析与逻辑验证 |
| `WI-UDC-006` | 提供 `一键部署.bat` 与 `一键卸载.bat` 支持现场桌面双击管理员提权启动 | 批处理文件校验 |
| `WI-UDC-007` | 前端 52 个测试套件、340+ 个用例全量通过，Canonical Build 验证通过 | `npm run test:unit` & `eng/verify.ps1 -Profile Build` |
