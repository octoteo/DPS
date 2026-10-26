<script setup lang="ts">
import { computed } from 'vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()

const isReleaseConsistent = computed(() => {
  if (!runtime.bootstrap) return true
  return runtime.bootstrap.serverReleaseId === runtime.bootstrap.hmiReleaseId
})

const isDatabaseReady = computed(() => {
  return runtime.bootstrap?.serviceReady === true
})
</script>

<template>
  <div class="page upgrade-page">
    <header class="page-head">
      <div class="head-title-group">
        <h1>系统升级与维护</h1>
        <p class="page-sub">系统部署版本投影与离线运维指引 · 遵循工业现场停机维护与外部独立升级器安全规范</p>
      </div>
      <div class="page-actions">
        <StatusTag
          :tone="runtime.live ? 'success' : 'danger'"
          :label="runtime.live ? '运行时在线' : runtime.clientState"
        />
        <StatusTag
          :tone="isReleaseConsistent ? 'success' : 'warning'"
          :label="isReleaseConsistent ? '前后端版本一致' : '版本存在偏差'"
        />
        <StatusTag
          :tone="isDatabaseReady ? 'success' : 'danger'"
          :label="isDatabaseReady ? '数据库正常' : '存储受限'"
        />
      </div>
    </header>

    <!-- 离线运维合规安全横幅 -->
    <div class="banner info-banner">
      <div class="banner-icon">
        <svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="2">
          <circle cx="12" cy="12" r="10" />
          <line x1="12" y1="8" x2="12" y2="12" />
          <line x1="12" y1="16" x2="12.01" y2="16" />
        </svg>
      </div>
      <div class="banner-body">
        <div class="banner-title">受控离线维护策略 (Controlled Offline Maintenance)</div>
        <div class="banner-desc">
          本工控上位机系统直接调度产线 PLC
          与码垛机械手，严格禁止在浏览器在线执行热升级。升级与维护流程必须由授权工程师在停机维护窗口中，通过外部独立升级工具（Domec.DPS.Updater）或一体机一键部署脚本执行。
        </div>
      </div>
    </div>

    <!-- 第一板块：当前部署版本与契约投影 -->
    <section class="card section-card">
      <div class="card-head">
        <span class="head-indicator"></span>
        <h2>当前部署版本与契约状态</h2>
      </div>
      <div class="card-body">
        <div class="version-grid">
          <div class="version-item">
            <div class="version-label">服务端程序版本 (Server)</div>
            <div class="version-val">{{ runtime.bootstrap?.serverReleaseId ?? '待联机获取' }}</div>
            <div class="version-hint">主运行核心与通信驱动宿主</div>
          </div>
          <div class="version-item">
            <div class="version-label">操作终端界面版本 (HMI)</div>
            <div class="version-val">{{ runtime.bootstrap?.hmiReleaseId ?? '待联机获取' }}</div>
            <div class="version-hint">同源宿主触控界面静态资产</div>
          </div>
          <div class="version-item">
            <div class="version-label">API 接口契约版本</div>
            <div class="version-val">{{ runtime.bootstrap?.apiContractVersion ?? '待联机获取' }}</div>
            <div class="version-hint">命令总线与状态投影契约约束</div>
          </div>
          <div class="version-item">
            <div class="version-label">实时通信契约版本</div>
            <div class="version-val">{{ runtime.bootstrap?.realtimeContractVersion ?? '待联机获取' }}</div>
            <div class="version-hint">SignalR 遥测与事件信封基线</div>
          </div>
          <div class="version-item">
            <div class="version-label">业务数据架构版本 (Production)</div>
            <div class="version-val">
              {{
                runtime.bootstrap?.schemaVersions?.dps
                  ? `v${runtime.bootstrap.schemaVersions.dps}`
                  : '待联机获取'
              }}
            </div>
            <div class="version-hint">生产业务实体与 WAL 存储架构</div>
          </div>
          <div class="version-item">
            <div class="version-label">身份数据架构版本 (Identity)</div>
            <div class="version-val">
              {{
                runtime.bootstrap?.schemaVersions?.identity
                  ? `v${runtime.bootstrap.schemaVersions.identity}`
                  : '待联机获取'
              }}
            </div>
            <div class="version-hint">用户鉴权与角色权限数据表架构</div>
          </div>
        </div>
      </div>
    </section>

    <!-- 第二板块：四层工业安全更新保障 -->
    <section class="card section-card">
      <div class="card-head">
        <span class="head-indicator"></span>
        <h2>工业高可用更新保障机制 (FT-008 合规)</h2>
      </div>
      <div class="card-body">
        <div class="defense-grid">
          <div class="defense-card">
            <div class="defense-index">01</div>
            <div class="defense-title">排他锁与在途阻断</div>
            <div class="defense-text">
              升级前强制检查 DataRoot
              排他锁并验证任务队列已清空。若存在正在运动的机械手或未完成命令，自动阻断升级。
            </div>
          </div>
          <div class="defense-card">
            <div class="defense-index">02</div>
            <div class="defense-title">双库原子预备份</div>
            <div class="defense-text">
              在修改任何文件前，自动通过 SQLite VACUUM INTO 对业务库与身份库进行物理快照，并写入完整性清单。
            </div>
          </div>
          <div class="defense-card">
            <div class="defense-index">03</div>
            <div class="defense-title">持久化日志与崩溃自愈</div>
            <div class="defense-text">
              升级全流程写入 durable Journal。若遭遇意外断电或强杀中断，重启后自动收敛回滚，避免半损坏状态。
            </div>
          </div>
          <div class="defense-card">
            <div class="defense-index">04</div>
            <div class="defense-title">同卷原子目录切换</div>
            <div class="defense-text">
              程序文件与持久化数据物理隔离，通过同卷目录原子替换机制实现秒级切换与一键无损回滚。
            </div>
          </div>
        </div>
      </div>
    </section>

    <!-- 第三板块：离线升级与维护操作指引 (SOP) -->
    <section class="card section-card">
      <div class="card-head">
        <span class="head-indicator"></span>
        <h2>离线升级与维护操作指引 (SOP)</h2>
      </div>
      <div class="card-body">
        <div class="sop-steps">
          <div class="sop-step">
            <div class="step-num">1</div>
            <div class="step-content">
              <div class="step-title">进入维护停机窗口并停止服务</div>
              <div class="step-desc">确认当前码垛批次已结束，在 Windows 终端中停止上位机服务：</div>
              <div class="code-box">sc.exe stop "Domec DPS Server"</div>
            </div>
          </div>
          <div class="sop-step">
            <div class="step-num">2</div>
            <div class="step-content">
              <div class="step-title">接入受信更新 U 盘并校验升级包</div>
              <div class="step-desc">校验升级包数字签名、哈希清单与目标版本兼容性（只验签不修改系统）：</div>
              <div class="code-box">
                .\Domec.DPS.Updater.exe verify-upgrade-package --package "E:\DPS-Release"
                --trusted-certificate "C:\ProgramData\Domec\Trust\dps-release-signer.cer"
              </div>
            </div>
          </div>
          <div class="sop-step">
            <div class="step-num">3</div>
            <div class="step-content">
              <div class="step-title">执行受控原子升级或一键更新</div>
              <div class="step-desc">运行升级命令（工具将自动执行双库预备份、Schema 迁移与程序替换）：</div>
              <div class="code-box">
                .\Domec.DPS.Updater.exe upgrade --install-root "C:\Program Files\Domec\DPS" --data-root
                "C:\ProgramData\Domec\DPS" --package "E:\DPS-Release"
              </div>
            </div>
          </div>
          <div class="sop-step">
            <div class="step-num">4</div>
            <div class="step-content">
              <div class="step-title">启动服务并恢复生产监控</div>
              <div class="step-desc">
                升级成功后重启后台服务，一体机前台 Edge 触控壳将自动重新加载新版界面：
              </div>
              <div class="code-box">sc.exe start "Domec DPS Server"</div>
            </div>
          </div>
        </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
.page {
  display: flex;
  flex-direction: column;
  gap: 16px;
  padding: 16px;
  box-sizing: border-box;
  max-width: 1400px;
  margin: 0 auto;
}

.page-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: wrap;
}

.head-title-group h1 {
  margin: 0;
  font: 800 22px var(--dps-font-display, sans-serif);
  color: var(--dps-text, #e2e8f0);
}

.page-sub {
  margin: 4px 0 0;
  color: var(--dps-muted, #94a3b8);
  font-size: 13px;
}

.page-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.banner {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  padding: 12px 16px;
  border-radius: var(--dps-radius, 4px);
  background: var(--dps-surface-2, #1e293b);
  border: 1px solid var(--dps-border, #334155);
}

.info-banner {
  border-left: 4px solid var(--dps-accent, #3b82f6);
}

.banner-icon {
  color: var(--dps-accent, #3b82f6);
  flex-shrink: 0;
  margin-top: 2px;
}

.banner-title {
  font-weight: 700;
  font-size: 13px;
  color: var(--dps-text, #e2e8f0);
  margin-bottom: 2px;
}

.banner-desc {
  font-size: 12px;
  color: var(--dps-muted, #94a3b8);
  line-height: 1.5;
}

.section-card {
  background: var(--dps-surface, #0f172a);
  border: 1px solid var(--dps-border, #334155);
  border-radius: var(--dps-radius, 4px);
  overflow: hidden;
}

.card-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 16px;
  background: var(--dps-surface-2, #1e293b);
  border-bottom: 1px solid var(--dps-border, #334155);
}

.head-indicator {
  width: 4px;
  height: 14px;
  background: var(--dps-accent, #3b82f6);
  border-radius: 2px;
}

.card-head h2 {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text, #e2e8f0);
}

.card-body {
  padding: 16px;
}

/* 第一板块：版本矩阵网格 */
.version-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(280px, 1fr));
  gap: 12px;
}

.version-item {
  padding: 12px 14px;
  background: var(--dps-surface-2, #1e293b);
  border: 1px solid var(--dps-border, #334155);
  border-radius: var(--dps-radius, 4px);
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.version-label {
  font-size: 12px;
  color: var(--dps-muted, #94a3b8);
}

.version-val {
  font-family: var(--dps-font-mono, monospace);
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text, #f8fafc);
  word-break: break-all;
}

.version-hint {
  font-size: 11px;
  color: var(--dps-muted, #64748b);
}

/* 第二板块：安全机制网格 */
.defense-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
  gap: 12px;
}

.defense-card {
  padding: 14px;
  background: var(--dps-surface-2, #1e293b);
  border: 1px solid var(--dps-border, #334155);
  border-radius: var(--dps-radius, 4px);
  position: relative;
}

.defense-index {
  position: absolute;
  top: 10px;
  right: 12px;
  font-family: var(--dps-font-mono, monospace);
  font-size: 16px;
  font-weight: 800;
  color: var(--dps-muted, #475569);
  opacity: 0.5;
}

.defense-title {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text, #e2e8f0);
  margin-bottom: 6px;
}

.defense-text {
  font-size: 12px;
  color: var(--dps-muted, #94a3b8);
  line-height: 1.5;
}

/* 第三板块：SOP 步骤 */
.sop-steps {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.sop-step {
  display: flex;
  align-items: flex-start;
  gap: 12px;
}

.step-num {
  width: 24px;
  height: 24px;
  border-radius: 50%;
  background: var(--dps-accent, #3b82f6);
  color: #fff;
  font-size: 12px;
  font-weight: 800;
  display: flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
  margin-top: 2px;
}

.step-content {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.step-title {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text, #e2e8f0);
}

.step-desc {
  font-size: 12px;
  color: var(--dps-muted, #94a3b8);
}

.code-box {
  margin-top: 4px;
  padding: 8px 12px;
  background: #090d16;
  border: 1px solid var(--dps-border, #334155);
  border-radius: var(--dps-radius, 4px);
  font-family: var(--dps-font-mono, monospace);
  font-size: 12px;
  color: #38bdf8;
  word-break: break-all;
  user-select: all;
}
</style>
