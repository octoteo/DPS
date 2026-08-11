# 关键动作语义矩阵

本矩阵是 HTML 动作向 WPF `ICommand`、Application Use Case、领域状态机和审计事件映射的基线。

| 模块 | 动作 | 最低角色 | 核心前置条件 | 确认/输入 | 状态或结果 | 失败分支 | 审计要求 | WPF 映射 |
|---|---|---|---|---|---|---|---|---|
| 认证 | 登录 | 所有 | 账号启用且未锁定 | 用户名、密码 | 创建会话并进入总览 | 密码错误、锁定、首次改密 | 成败、终端、会话 | `LoginCommand` / `AuthenticationService` |
| 认证 | 锁定/解锁 | 所有 | 活动会话 | 当前密码 | UI 锁定或恢复 | 密码错误、会话失效 | 锁定、解锁、失败 | `WorkstationLockService` |
| 个人中心 | 修改资料 | 所有 | 本人会话 | 字段校验 | 保存个人资料 | 邮箱/手机号非法 | 前后值 | `UpdateMyProfileUseCase` |
| 个人中心 | 修改密码 | 所有 | 原密码正确 | 强度校验 | 撤销其他会话 | 原密码错误、策略不满足 | 安全日志 | `ChangeMyPasswordUseCase` |
| 调度 | 接收 PLC 请求 | 自动 | 通信 GOOD、序列合法 | 无 | Received → Validating | 重复、无配方、无托盘 | `req_seq`、来源时间 | `ReceiveBoxRequestUseCase` |
| 调度 | ACCEPT/REJECT | 自动 | 规则校验完成 | 原因码 | ResponseSent | 响应超时 | 请求、决定、原因 | `RequestDecisionService` |
| 调度 | 预约机器人 | 自动 | 机器人空闲、区域可用 | 无 | Accepted → Reserved | 槽位冲突、故障 | 机器人、区域、任务 | `RobotReservationStateMachine` |
| 调度 | 码放完成 | 自动 | PLC 完成序列匹配 | 无 | Completed、追溯落库 | `done_seq` 不一致 | 命令、任务、托盘、箱 | `ConfirmPlacementUseCase` |
| 调度 | 人工对账 | 工程师 | 状态 Unknown | 原因、现场确认 | 补确认/撤销/隔离 | 证据不足 | 前后状态和操作者 | `ReconcileUnknownCommandUseCase` |
| 模式 | 自动→手动 | 工程师 | 自动任务已停、安全允许 | 二次确认 | Manual | 任务未清空、互锁不满足 | 模式前后值 | `ChangeOperatingModeCommand` |
| 手动 | 点动 | 工程师 | 手动模式、GOOD、安全回路、设备正常 | 按住运行 | 连续运动、松开停止 | 通信断开、设备故障 | 开始、停止、轴、速度 | `JogStart/JogStopCommand` |
| 手动 | 回原点/停靠 | 工程师 | 手动模式、安全允许 | 确认 | 命令生命周期 | Rejected/TimedOut/Failed/Unknown | `CommandId` 和生命周期 | `DeviceCommandService` |
| 配方 | 创建修订版 | 工程师 | 选中已发布版本 | 修改原因 | 新草稿版本 | 已存在未完成修订 | 父版本、原因 | `CreateRecipeRevisionUseCase` |
| 配方 | 编辑纸箱 | 工程师 | 草稿且未锁定 | 坐标/尺寸/方向 | 工作区变更、脏状态 | 越界、冲突、非法值 | 保存时记录差异 | `RecipeEditorViewModel` |
| 配方 | 校验 | 工程师 | 草稿有纸箱 | 无 | 生成多维校验结果 | 阻断项 | 规则版本和结果 | `RecipeValidationService` |
| 配方 | 发布 | 工程师 | 校验全过、权限满足 | 确认、修改原因 | 不可变 Published 版本 | 校验失败、引用冲突 | 内容哈希、版本、人员 | `PublishRecipeUseCase` |
| 配方 | 回滚历史版本 | 工程师 | 历史版本存在 | 原因 | 由历史版本创建新修订 | 版本缺失 | 来源版本和新版本 | `ForkRecipeRevisionUseCase` |
| 批次 | 开班/换批/结班 | 操作员 | 产品和配方有效 | 确认 | 批次状态迁移 | 活动任务冲突 | 批次、产品、数量 | `BatchStateMachine` |
| 托盘 | 确认取走 | 操作员 | 满托待取或在位信号消失 | 确认 | 工位释放 | 传感器矛盾 | 工位、托盘、状态 | `ConfirmPalletRemovalUseCase` |
| 托盘 | 强制释放 | 工程师 | 无安全阻断 | 双重确认、原因 | 强制释放/待对账 | 活动命令存在 | 完整前后值 | `ForceReleasePalletUseCase` |
| 报警 | 确认 | 操作员 | 活动未确认 | 处理备注 | Acknowledged | 权限/状态冲突 | 报警码、人员、备注 | `AcknowledgeAlarmUseCase` |
| 报警 | 定位 | 所有 | 关联对象存在 | 无 | 打开 2D/3D 并选中 | 对象已移除 | 导航日志 | `AlarmNavigationService` |
| 通信 | 测试连接 | 工程师 | 配置完整 | 无 | 返回分类诊断 | TCP/证书/认证/点位错误 | 连接和错误分类 | `ConnectionTestUseCase` |
| OPC UA | 受控写入/调用 | 工程师 | 手动、GOOD、节点可写 | 原因、确认 | 命令生命周期 | BadQuality/拒绝/超时 | 节点、前后值、原因 | `ControlledPointWriteUseCase` |
| 标定 | 示教/保存偏移 | 工程师 | 手动、安全允许 | 确认 | 基准+偏移形成实际值 | 超限、通信异常 | 坐标前后值 | `CalibrationUseCase` |
| 日志 | 查看事件链 | 工程师 | 关联 ID 存在 | 无 | 展示因果链 | 链条不完整 | 查询行为可选审计 | `CorrelationQueryService` |
| 用户 | 禁用/重置密码 | 管理员 | 不能删除内置 admin/自己 | 确认 | 撤销会话或临时密码 | 约束冲突 | 安全日志 | `UserAdministrationService` |
| 权限 | 保存授权 | 管理员 | 至少一个菜单 | 确认 | 角色权限版本更新 | 内置权限锁定 | 前后权限集合 | `SaveRolePermissionsUseCase` |
| 备份 | 创建备份 | 管理员 | 路径可写、空间充足 | 无 | 校验后的备份记录 | IO/空间/校验失败 | 文件、哈希、结果 | `BackupService` |
| 备份 | 恢复 | 管理员 | 停机、备份有效 | 双重确认、原因 | 维护、恢复、对账 | 损坏/Schema不兼容 | 全流程审计 | `RestoreOrchestrator` |
| 升级 | 验证升级包 | 管理员 | 包已选择 | 无 | 签名、哈希、兼容性结果 | 签名无效、架构不符 | 包ID、证书、哈希 | `PackageVerificationService` |
| 升级 | 安装 | 管理员 | 维护、队列空、回滚点、检查全过 | 高风险确认 | 外部 Updater 接管 | 迁移/启动自检失败 | 阶段、耗时、结果 | `UpgradeCoordinator` |
| 升级 | 回滚 | 管理员 | 有效回滚点 | 双重确认、原因 | 恢复程序和数据库 | 回滚点损坏 | 版本前后、原因 | `RollbackCoordinator` |
