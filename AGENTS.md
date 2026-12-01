# DPS Agent 工程规则

## 1. 架构不变量

1. `backend` 是生产 Runtime 与业务事实所有者；`frontend` 只保存可重建 Projection，不得直接访问设备、SQLite、PLC 或散落的 HTTP endpoint。
2. 所有副作用必须经过 Command Contract；HTTP `202` 只表示已受理。外部调用必须区分未派发、已派发但结果未知、协议拒绝、远端拒绝、远端失败与成功。
3. Runtime 生产写入必须经过 Single Writer；Identity 独立使用 `identity.db`；活动 WAL 不得用普通文件复制作为正式备份。
4. SignalR 断线、`streamSeq` 缺口或 `serverEpoch` 变化后必须重新 Bootstrap/Snapshot。
5. `Domec.DPS.Domain` 不依赖 Framework、Persistence、Identity 或设备 Driver。
6. Contract 变更必须保持 Schema、Contract Test、兼容策略与 `contracts/traceability.json` 一致。
7. Production build 不得包含 Simulator、演示凭据、CDN、Service Worker 或现场秘密。
8. LAN HTTP 是已登记偏离 `SEC-RISK-001`；不得将其描述为满足 Web Security P0。
9. 前端所有业务功能与页面均不得向操作员暴露技术内部 Version（如实体乐观锁版本号、数据快照版本等），版本号仅保留在底座协议与通信中；页面文案强制使用规范简体中文，严禁夹带多余英文字段标签或状态代码。
10. 前端 HMI 组件与页面必须严格遵守根目录 [`DESIGN.md`](DESIGN.md)；原子通用组件严禁声明污染外部布局的样式（如根级 `flex-basis`、`margin` 或固定尺寸），同一网格行表单项必须绑定统一高度阶梯（36px/46px），严禁出现非预期的横向滚动条或纵向拉伸变形。
11. 前后端发布标识必须保持严格同态（Release & Contract Identity Homomorphism）：前端编译期注入的 `__HMI_RELEASE_ID__`、`__API_CONTRACT_VERSION__` 与 `__REALTIME_CONTRACT_VERSION__`，必须与后端 Runtime 配置的 `ServerReleaseId`、`HmiReleaseId`、`ApiContractVersion` 与 `RealtimeContractVersion` 保持严格字符级全等；Bootstrap 握手存在任何不匹配时前端将无条件触发 `VM-001` 兼容性阻断（VersionMismatch）并挂起全局控制横幅，严禁跨环境混用未经对齐的前后端构建产物。
12. 现场待确认阻断与设备整图激活语义（TBC Production Gate & All-or-Nothing Runtime Graph）：当系统存在未签署的现场待确认项（`TODO_SITE_CONFIRMATION`）时，系统处于 `Maintenance` 维护模式，`operationalReady` 严格保持 `false` 并挂起安全横幅，物理阻断自动生产作业，但必须保证诊断（`/devices`）与手动（`/manual`）调试可用，严禁将安全门禁误判为系统故障；设备通信运行时采用整图原子就绪（All-or-Nothing）机制，台账激活或重载时只要存在未编译通过或沙箱探测超时的设备，整图将拒绝上线；现场终端（Kiosk）更新后必须彻底终止残留的旧前端进程并重启拉取最新会话，杜绝因旧 Epoch 导致的前端失鲜与“未启动”假死展示。
13. 二维码载荷解析、标签生命周期与旁路防死锁不变量（Label Lifecycle & Anti-Deadlock Bypass）：CAM-01 扫码支持自适应解析标准条码、标称毛重（GrossWeightKg）与标称净重（NetWeightKg）；称重检验优先以二维码自带物理标称毛重为基准，缺失时安全回退至配方静态重量；MES 在线时执行异步富化，离线或超时降级为本地自治并标记物料为 `Pending` 放行，禁止阻断生产流转；在途活动池纸箱在码垛放料完成（`Place Done`）或人工溢流后立即结案移出，保持在途集合极简高可信；当 20 个托盘工位均处于满垛/作业中或无匹配物料时，S2 分流策略强制导向人工码垛区（`PalletRoute.Manual`）旁路溢流，杜绝主干道输送线拥堵死锁。
14. 单 PLC 双机械手正交分区与共享端点不变量 (Single-PLC Dual-Robot Partitioning & Shared Connection Invariant)：现场码垛机械手 1 号（二层 A 区，`ROBOT-01`）与 2 号（一层 B 区，`ROBOT-02`）由同一台物理西门子 S7-1500 PLC 主控承载，共享底层通信端点（`EndpointUrl: 192.168.105.20:4840`，本地仿真为 `127.0.0.1:4840`）与单物理 Session 故障域。软件运行时逻辑解耦为两个独立的 `LogicalDevice`；各区专属运动轴、气缸、吸盘及流程交互点位严格正交绑定，公共点位（如看门狗、垛台矩阵）逻辑共享。点位绑定编译器（`BindingValidator`）对单区机器人实施正交专属豁免，放行单区绑定，严防因单区机器人缺少对方区域点位而阻断整图激活（All-or-Nothing）；上位机在线状态看门狗（`ns=3;s="上位机读写变量"."上位机在线状态"`）在单物理 PLC 下由 `ROBOT-01` 维持 1Hz 脉冲写入，`ROBOT-02` 被动订阅同步，严防双向竞态写导致看门狗闪烁断连。
15. 工业点位寻址与 NodeId 权威事实不变量 (Canonical Device Point & NodeId Invariant)：所有涉及现场工业物理设备（西门子 PLC、工业相机、称重传感器）的点位地址（如 OPC UA NodeId、Modbus 寄存器地址或 TCP 指令报文），必须且只能以生产数据库 `device_ledger` 表的 `binding_profile`（或 C# 设备契约 `*Profile.cs`）中权威持久化的映射为唯一事实基准。严禁任何 Agent、自动化脚本或临时诊断工具凭个人经验、PLC 编程常识或思维惯性自行拼装、假定或臆测层级路径（如盲目为扁平的西门子 PLC Tag 添加多级 DB 块前缀）；在发起现场真机探针测试、读写验证或排查故障前，必须强制前置查询 `device_ledger` 提取真实 NodeId 与 DataType，严防因臆测地址导致的 `BadNodeIdUnknown` 伪故障与假阳性研判。
16. 领域异常与操作员报错提示友好中文化不变量 (Domain Exception & Operator Error Message Invariant)：系统后端所有面向业务校验、生产作业创建、配方准入、标签建档与设备控制的 `DomainRuleException`、Command FailureDetail 以及 API 错误提示，必须且只能向前端输出清晰、友好、具有明确现场处置指引的规范简体中文（例如“配方版本「{id}」的设备生产准入状态为「未评估」，禁止用于创建生产作业。请先在配方管理中完成现场物理设备适配性评估。”），严禁直接拼接抛出纯英文机器文本或未经翻译的技术代码（如 `RecipeVersion '...' is NotEvaluated and cannot create new production work.`）；前端交互在命令被拒绝或失败时必须完整保真展示该中文处置指引，杜绝因生硬英文字符串导致现场操作员理解阻断。
17. 配方生产准入与去过度防御不变量 (Recipe Production Eligibility & Anti-Over-Defense Invariant)：配方的生产准入以工艺生命周期为唯一事实基准。凡处于不可变的「已发布」（`Lifecycle == Published`）状态且具备固化垛型布局与内容哈希的配方版本，即具备投入生产的完整权威事实，系统直接放行用于创建批次（`Batch.Create`）、托盘工位绑定（`Pallet.BindRecipe`）、条码标签绑定（`Label.BindMaterial` / `Label.Create`）并生成 `RecipeProductionSnapshot`；严禁要求现场必须通过未冻结的次生物理设备适配评估（`Eligibility.Status == Eligible`）而过度防御阻断生产作业流转。

## 2. 事实源与冲突处理

事实优先级：

1. 用户最新明确决策。
2. 设备物理测点寻址以数据库 `device_ledger` 与强类型契约 `*Profile.cs` 为权威硬件映射事实源。
3. [主 PRD](docs/product/prd.md)；功能 PRD 只在委托能力域内细化。
4. [主 SAD](docs/architecture/sad.md) 与 ADR；前端视觉、布局与组件规范以根目录 [`DESIGN.md`](DESIGN.md) 为权威设计事实源。
5. Contract Schema / Manifest。
6. 源码、Migration 与测试只作为当前实现证据。

全局事实索引遵循 [文档地图](docs/README.md)。

Work Item 不得覆盖 canonical facts。同级事实源对同一语义存在相互矛盾时返回 `SPEC_CONFLICT`，暂停受影响工作。规格信息缺失时明确列出待决策项；未知现场事实保持 `TODO_SITE_CONFIRMATION`、`Unknown` 或 `Unconfigured`，并按现有 TBC 机制登记；不得猜测生产值，不影响独立工作的继续执行。

## 3. Work Item

`docs/work-items/<id>/spec.md` 是本次任务的**变更契约**，用于**明确并受控维护**目标、范围、非目标、约束、关键决策、预期行为与验收条件，不重新定义 DPS 长期 canonical facts。

以下变更必须创建 Work Item（对应 [DPS Agent 工作流](docs/engineering/agent-workflow.md)）：

- Contract
- Migration / Persistence
- Security
- Recovery
- Release
- 高风险或明显跨层行为变更

其他任务根据行为影响、决策复杂度与跨会话交接需要决定，不以代码行数作为判断标准。
上述类别指相应 Contract、机制、策略或行为的变更；仅修正拼写、排版、链接且不改变业务与安全语义的修改，按轻量局部任务处理。

同一 Work Item 只维护一个 `spec.md` 入口，不创建并行 `plan.md`、`tasks.md` 或 `checklist.md`。任务形成新的长期系统事实时，完成前必须同步回相应 PRD、SAD、ADR 或 Contract。

## 4. 验证

仓库 canonical 验证入口示例如下（兼容 Windows PowerShell 5.1 与 PowerShell 7+）：
```powershell
powershell -NoProfile -File ./eng/verify.ps1 -Profile Build
powershell -NoProfile -File ./eng/verify.ps1 -Profile Full
powershell -NoProfile -File ./eng/verify.ps1 -Profile Release
```

必须根据改动风险选择适用 Profile 或仓库已有专项验证入口，不得自行拼装一套更弱的命令替代 canonical verify。**严禁对小功能、现场点位修复或局部调优无差别触发冗长的 `-Profile Full` 过度验证**；验证执行以下分级原则：

1. **轻量局部任务、现场点位调优与小功能修复（秒级快速闭环）**：
   - 严禁执行全量集成与重放测试。强制采用 **“受影响模块定向靶向测试（Targeted Tests） + `./eng/verify.ps1 -Profile Build` 快速构建门禁”**；
   - 针对性运行受改动影响的单元/集成测试（如 `dotnet test ...Runtime.Tests` 或 `pnpm test:unit`），并以 `-Profile Build` 确保前后端编译无语法、类型或构建破坏，数十秒内完成闭环，保障现场极速交付与调试。
2. **核心重大变更与正式发版封板（全量验证）**：
   - 仅在涉及**数据库迁移（新增/修改 SQL Migration）**、**前后端核心 Contract 契约 Schema 变更**、**跨层核心持久化/恢复机制重构**、以及**版本正式发布（Release）封板交付**时，才必须执行完整的 `-Profile Full` 或 `eng/evidence.ps1`；
   - Work Item 必须明确验证范围及选择依据；涉及 Contract、Persistence、Recovery 等核心行为的交付不得仅以 Build 作为正式验证依据。专项验证的适用条件遵循 canonical 验证文档。

正式 Work Item 验证应直接使用 `eng/evidence.ps1`，其内部已包含完整的 canonical verify，无需前置重复执行。`-Profile Release` 涉及发布包构建与签名参数验证，属于独立发布流程；当前 `eng/evidence.ps1` 尚未支持发布兼容版本与签名参数透传（参见 [发布说明](deploy/README.md)）。Release 验证按发布说明执行统一 `eng/verify.ps1 -Profile Release`；在 `eng/evidence.ps1` 支持发布参数前，不得宣称 Release Work Item 的正式 Evidence 交付已完成，严禁手工拼装成功 Evidence 或以 Full Evidence 替代 Release Evidence。

验证必须覆盖实际受影响行为；编译通过、静态检查通过或测试进程退出码为 `0`，均不得自动等同于业务行为已验证。涉及前端页面布局或通用组件的修改，不得将仅验证 DOM 结构/事件发射的单元测试等同于布局正常，必须在无头浏览器中进行真实视口盒模型尺寸与渲染验证，杜绝组件变形与非预期横向滚动条。

不得通过删除、禁用、跳过测试，降低断言、扩大容忍范围或改变测试选择条件来掩盖本次变更导致的失败。

环境依赖型验证在当前交付范围内属于必需项但环境不可用时，应如实记录为 `BLOCKED_ENVIRONMENT`，不得静默 Skip 后宣称 PASS。

Simulator、软件集成、真实硬件和现场验收必须严格区分；无真实证据不得宣称 HIL、FAT、SAT、72h 长稳或 Production Ready。

向本地一体机服务或现场运行实例（如端口 5180）同步前后端更新时，必须显式对齐目标实例配置的 `ReleaseId`（如生产实例默认 `2.7.0`）进行前端构建与部署，严禁将默认带有 `*-engineering-build` 标记的开发测试资产直接复制到生产 `wwwroot`。更新后必须执行证据验证：调用 `/api/v1/bootstrap` 确认版本同态，并在真实无头浏览器中确认无 `COMPATIBILITY BLOCK · VM-001` 阻断横幅。

## 5. Git 与交付

`main` 是受保护的集成基线，禁止直接 Push 和 Force Push。所有修改通过任务分支进入 `main`。

分支命名采用业界标准语义前缀：`feat/*`（新功能）、`fix/*`（Bug修复）、`docs/*`（文档规范）、`refactor/*`（代码重构）、`chore/*`（工程工具）。存在 Work Item 时格式为 `<type>/<work-item-id>`（如 `feat/alarm-commands`）；无 Work Item 的局部任务格式为 `<type>/<short-topic>`（如 `docs/agent-rules`）。

方案讨论、审查和排查默认不修改仓库。实施前必须检查当前分支与工作区；**不得覆盖、清理、暂存或提交不属于本任务的已有改动**。需要 clean worktree 时必须使用隔离工作区，严禁通过丢弃、重置（如 `git reset --hard`、`git clean`）已有改动来满足验证要求。

用户明确要求实施、修复、开发或交付后，视为一次任务范围内的连续授权。Agent 可自主完成：

`创建任务分支 → 修改 → Implementation Commit(s) → 匹配验证 → Evidence Commit（仅限 Work Item）→ Push 任务分支 → 发起 Pull Request`

上述正常交付步骤不逐项重复请求确认。远程针对自建 Git（如 Gitea），若环境已配置相应 CLI（如 `tea`）则自动创建 PR；未就绪时，在完成分支推送后向用户明确输出远程分支与 PR 创建入口。

实施授权包含任务范围内的排查、修复与重验；初次执行报错或测试未通过不是默认停止点，应自主调整排查思路继续闭环。只有确认存在环境不可用（`BLOCKED_ENVIRONMENT`）、现场未知事实（`BLOCKED_TBC`）、同级事实源矛盾（`SPEC_CONFLICT`）或超出授权边界时，才暂停相关工作并汇报最小所需决策；等待期间继续推进不依赖该决策的独立任务。

交付流程与证据纯粹性要求：

- **Work Item 正式交付**：必须遵循 `final implementation commit → clean testedCommit → canonical verify → evidence.json → Evidence Commit` 双提交结构。
- **Evidence Commit 纯粹性**：Evidence Commit **仅允许包含对应 Work Item 的 `evidence.json`**。严禁夹带任何源码、配置、测试或规范修改（`spec.md` 状态与内容必须在最终实现提交前确定）。验证后若发生任何非 Evidence 摘要变更，必须退回形成新的 implementation commit，并重新执行适用验证与生成 Evidence。
- **轻量局部任务**：在任务分支上以语义清晰的单个 Commit 交付，通过适用层级验证即可，不强制生成 `evidence.json`。
- **Commit Message 规范与中文化门禁**：提交信息遵循 Conventional Commits 格式（`<type>(<scope>): <中文描述>`）；描述部分**强制使用简体中文**，严禁纯英文提交；仓库通过 `.githooks/commit-msg` 实施物理拦截，自动过滤豁免 Merge/Revert 提交；正式 Evidence 提交规范为 `docs(<scope>): 记录 <work-item-id> 的验证证据`。

Pull Request 默认采用 **fast-forward-only** 合并，保持 `testedCommit` 与 Evidence 对应的原始 Commit 身份。不得使用 Squash 或其他会破坏正式 Evidence 提交对应关系的合并方式。

候选提交或集成基线变化后，原 Evidence 不再证明新的候选版本，必须在更新后的 clean 候选版本上重新执行验证并生成新的 Evidence Commit。更新方式须遵守历史重写授权边界；未获独立授权时不执行 Force Push，可从最新 `main` 创建替代任务分支。

**异常与阻断交付状态**：
当前交付范围内的必需验证未通过时，不得声明该范围已验证或 PR 可合并。需要保留阶段进展时，可 Push 分支并创建 **Draft PR**，清晰披露失败（`FAIL`）或阻断（`BLOCKED_ENVIRONMENT` / `BLOCKED_TBC`）项。范围外的 Production TBC 不阻断已通过的软件范围交付，但必须明确披露。

**独立授权边界**：
当前 **Merge 属于独立授权边界**。Agent 完成 Push 与 PR 准备后不得自行合入 `main`，除非用户明确授权 Merge。Force Push、破坏性历史重写、绕过分支保护、Tag、Release 与 Deploy 均不属于普通实施授权。

## 6. Evidence、TBC 与 Release

Work Item Evidence 必须绑定真实 `testedCommit` 和 Clean Worktree，并使用仓库既有状态与 Schema；不得自行创造模糊成功状态。

正式原始验证日志、截图、压测输出等继续写入 ignored `artifacts/evidence/`；交接时需确保本地关键日志留存并说明访问位置；一次性分析和调试产物进入 `.tmp/`。版本库只保留需要长期追溯的小型 Work Item 规格与 Evidence 摘要。

Production TBC 未关闭时，软件范围内的验证可以完成，但 Production Release 必须保持 fail-closed。

`BLOCKED_TBC` 或 `BLOCKED_ENVIRONMENT` 不等于软件实现失败，也绝不等于 Production Ready；交付说明必须明确其边界。

## 7. 文档与局部规则

中文业务概念优先；English 仅用于代码、API、Schema、协议及必要行业专名映射。同一业务概念只保留一个中文 canonical name。

新功能、功能改动和重构的需求表达，以业务场景与用户操作为主线，面向人和编码 Agent 共同阅读。涉及页面时明确入口、页面结构、操作流程与结果反馈；重构说明用户可观察的改善及需保持的既有行为。纯内部重构不强行编造页面或新增产品能力，局部改动只更新受影响需求。

优先用 Mermaid 功能图、页面导航图、业务流程图、状态图及线框图解释功能，文字和表格补充重要字段、业务规则、异常反馈和可测试验收；每张图回答一个明确问题，不追求图的数量。常规产品设计应给出明确方案，不把可由现有事实解决的问题一律转为限制或待决策项。

PRD 说明用户需要什么、如何使用以及完成标准；实现机制进入 SAD / Contract，实施步骤进入 Work Item。保留必要的业务与安全规则，不将技术实现细节和工程交付流程堆入功能需求正文。图文必须一致，关键异常、超时和恢复结果不能只靠读者推断。

详细结构、场景模板与图示规则遵循[文档设计规范](docs/engineering/document-style.md)。

前端所有业务功能与界面一律不得向用户展示内部技术 Version（包括实体版本号、并发锁版本等，业务配方修订号 revision 除外）；界面文案、弹窗反馈、表单校验与系统提示强制保持纯正简体中文，杜绝残留未翻译的英文标识、缩写或底层纯英文报错信息（如 `RecipeVersion '...' is NotEvaluated and cannot create new production work.`）。后端领域规则异常与失败详情必须提供包含处置指引的友好中文。

Root `AGENTS.md` 只保存所有 Agent 都必须长期遵守的全局规则。特定 Backend、Frontend、Contracts、Docs 的实现约束应放入对应 scoped instruction 或 canonical document，不在根文件重复复制机器已经强制的细节。

## 8. 运维与工程脚本规范（PowerShell 优先准则）

1. **PowerShell 优先准则**：部署、运维、自动化与诊断工具必须优先采用纯正原生 PowerShell（`.ps1`）脚本，严禁新增或偏好脆弱的 `.bat` 批处理胶水层；彻底根除 `cmd.exe` 在中文 Windows 环境下 GBK（代码页 936）与工程 UTF-8 编码冲突导致的中文乱码。
2. **编码与语法防御**：所有 `.ps1` 脚本必须以带 UTF-8 BOM 格式保存，避免 Windows PowerShell 5.1 解析中文多字节字符与标点时发生语法截断；避免在严苛模式（StrictMode）下直接访问非数组标量的 `.Count` 属性；所有文件哈希或路径提取强制使用 `-LiteralPath` 以防方括号通配符解析失败。
3. **自提权与零交互门禁**：需系统管理员权限的脚本必须在入口首部实现原生的自提权（Self-Elevation），支持现场操作员右键“使用 PowerShell 运行”无缝调起 UAC；所有脚本必须支持静默自动化运行参数，具备完善的退出码透传与超时保护。
4. **工控现场离线网络不变量**：工业一体机与现场工控主机严禁假定具备公网访问权限，严禁依赖需要联网下载的 Windows Capability 或 Feature on Demand 组件（如未预装在系统镜像中的 OpenSSH Server）；自动化接管与远程运维通道必须优先采用 Windows 操作系统出厂 100% 离线内置的 WinRM（WS-Management）系统核心服务，确保纯内网秒级就地激活，严防在线下载导致的进程挂起与超时阻断。



