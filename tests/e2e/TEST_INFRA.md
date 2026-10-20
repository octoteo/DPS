# 端到端黑盒测试基础设施规范 (E2E Test Infrastructure Specification)

本文档定义四轴双工区码垛机器人（PalletizerRobot.V1）端到端黑盒测试套件（Dual Track: E2E Testing Track）的工程架构、执行环境、安全机制与测试方法学。

---

## 1. 架构与测试层级 (4-Tier Methodology)

本测试套件完全遵循 4-Tier 需求驱动黑盒测试方法学，覆盖 `ORIGINAL_REQUEST.md` (lines 211-314) 及 `PROJECT.md` 中定义的全部 6 项核心业务需求（R1~R6）与 6 项验收标准（AC1~AC6）：

```
+---------------------------------------------------------------------------------+
|                   Tier 4: 真实工况端到端全流程场景测试 (5 Scenarios)               |
|   双工区自主循环码垛、码满叉车换托安全闭环、吸盘气压故障模态排查、手动示教切换、断电重启基线重同步  |
+---------------------------------------------------------------------------------+
|                   Tier 3: 跨功能组合交互测试 (8 Pairwise Tests)                  |
|          R1+R3 标定联动运动学、R2+R1 示教写仓储、R3+R4 任务握手、R4+R5 码放工位同步、           |
|          R2+R6 报警切断点动、R5+R3 离线避让挂起、R4+R6 硬件故障弹窗、R1+R2 MDI定位到原点          |
+---------------------------------------------------------------------------------+
|                   Tier 2: 边界与极端异常测试 (30 Test Cases)                     |
|           R1~R6 各 5 个边界用例：非法工位、超程限位、并发冲突、防篡改签名、急停断开、              |
|           安全门联锁、长按点动超时刹车、未分流拦截、满托放料挂起、180度就近旋转、Echo微小偏差拦截...    |
+---------------------------------------------------------------------------------+
|                   Tier 1: 功能主路径与核心特性覆盖测试 (30 Test Cases)              |
|           R1~R6 各 5 个功能用例：20工位标定读取、双区基准坐标、标定保存与审计、配方坐标解耦、         |
|           Hold-to-Jog点动、寸动步进、吸盘分控、MDI定位、回待料位、取放料流程路由、Echo握手、看门狗...  |
+---------------------------------------------------------------------------------+
```

---

## 2. 目录布局与文件结构

测试套件位于仓库统一规划的 `tests/e2e/` 目录中：

```
tests/e2e/
├── Domec.DPS.Tests.E2E.csproj                     # 独立 .NET 10.0 xUnit 测试工程
├── Run-E2ETests.ps1                              # 一键式自动化测试执行与多层级筛选启动器
├── TEST_INFRA.md                                 # 本基础设施技术规范
├── TEST_READY.md                                 # 测试套件就绪发布声明与用例清单
├── Infrastructure/
│   ├── PalletizerE2EConstants.cs                 # 494点位契约、20工位标识、命令类型与15种错误码常量
│   ├── TestModels.cs                             # 黑盒测试请求与数据传输模型（DTOs）
│   └── E2ETestFixture.cs                         # WebApplicationFactory 隔离引导、安全认证与HTTP辅助
├── Tier1_FeatureCoverage/
│   ├── R1_CalibrationServiceTests.cs             # R1 工位标定服务特性覆盖（5 个用例）
│   ├── R2_ManualStationControlTests.cs           # R2 手动调试维护台特性覆盖（5 个用例）
│   ├── R3_KinematicsOrchestrationTests.cs         # R3 抓取放料流程与运动学特性覆盖（5 个用例）
│   ├── R4_TaskHandshakeEchoTests.cs              # R4 专机下发与Echo回读防呆特性覆盖（5 个用例）
│   ├── R5_WatchdogStationSyncTests.cs            # R5 1Hz看门狗与20工位矩阵特性覆盖（5 个用例）
│   └── R6_AlarmModalDialogTests.cs               # R6 报警中心与模态弹窗特性覆盖（5 个用例）
├── Tier2_BoundaryCases/
│   ├── R1_CalibrationBoundaryTests.cs            # R1 标定越界、并发与防篡改边界（5 个用例）
│   ├── R2_ManualControlBoundaryTests.cs          # R2 急停、安全门、点动超时边界（5 个用例）
│   ├── R3_KinematicsBoundaryTests.cs             # R3 未分流、满垛、180度就近旋转边界（5 个用例）
│   ├── R4_TaskEchoBoundaryTests.cs               # R4 单轴0.1mm偏差拦截与错误码边界（5 个用例）
│   ├── R5_WatchdogStationBoundaryTests.cs        # R5 心跳溢出、数组越界与离线感应边界（5 个用例）
│   └── R6_AlarmModalBoundaryTests.cs             # R6 100位报警全极值与弹窗防抖边界（5 个用例）
├── Tier3_CrossFeature/
│   └── CrossFeaturePairwiseTests.cs              # 两两跨功能交互闭环测试（8 个用例）
└── Tier4_ApplicationScenarios/
    └── RealWorldApplicationScenarioTests.cs      # 真实工业场景端到端闭环（5 个完整场景）
```

---

## 3. 测试环境隔离与安全策略

1. **环境与存储隔离**:
   - `E2ETestFixture` 在每次测试生命周期中于系统的临时目录生成独立的 `DPS.E2E.Tests/<Guid>` 工作目录；
   - 包含独立的 `dps.db`、`identity.db` 与 `data-protection-keys`，测试完成后自动回收清理，绝不污染生产或现场环境。
2. **安全认证与权限**:
   - 自动生成测试操作员 `e2e-operator` 并分配拥有全部生产操作、设备控制、标定编辑及报警确认权限的角色；
   - 严格适配系统身份网关，支持 Bearer Token 与 Cookie 双通道。
3. **防跨站请求伪造 (Antiforgery)**:
   - 全面覆盖系统 `AntiforgeryEndpointFilter`，在登录和所有状态修改 POST 请求前自动调用 `/api/v1/security/antiforgery` 获取并注入请求头，防止安全门禁误拦截。
4. **渐进式可测性与黑盒访问**:
   - 测试通过 HTTP REST API (`/api/v1/commands/{commandType}`, `/api/v1/calibration`, `/api/v1/alarms` 等) 提交指令与拉取数据；
   - 验证受控命令网关矩阵中的状态迁移（如在当前未激活时给出受控拒绝信号，激活后给出 Accepted 与终态）。

---

## 4. 运行方式与命令行入口

### 4.1 使用一键式 PowerShell 启动器

```powershell
# 执行全部 4 层测试
powershell -NoProfile -File tests/e2e/Run-E2ETests.ps1 -Tier All -Configuration Release

# 仅执行指定层级
powershell -NoProfile -File tests/e2e/Run-E2ETests.ps1 -Tier Tier1 -Configuration Release
powershell -NoProfile -File tests/e2e/Run-E2ETests.ps1 -Tier Tier2 -Configuration Release
powershell -NoProfile -File tests/e2e/Run-E2ETests.ps1 -Tier Tier3 -Configuration Release
powershell -NoProfile -File tests/e2e/Run-E2ETests.ps1 -Tier Tier4 -Configuration Release
```

### 4.2 使用 dotnet CLI 直接执行

```powershell
# 运行全部测试
dotnet test tests/e2e/Domec.DPS.Tests.E2E.csproj --configuration Release

# 按分类执行
dotnet test tests/e2e/Domec.DPS.Tests.E2E.csproj --configuration Release --filter "Category=Tier1"
dotnet test tests/e2e/Domec.DPS.Tests.E2E.csproj --configuration Release --filter "Category=Tier2"
dotnet test tests/e2e/Domec.DPS.Tests.E2E.csproj --configuration Release --filter "Category=Tier3"
dotnet test tests/e2e/Domec.DPS.Tests.E2E.csproj --configuration Release --filter "Category=Tier4"
```

### 4.3 产出与证据留存

测试结果及时间戳摘要写入：
`artifacts/test-results/e2e/e2e-summary-<timestamp>.json`
包含测试套件名称、层级、耗时、退出码及总体通过状态。
