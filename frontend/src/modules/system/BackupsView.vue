<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
</script>

<template>
  <div class="page backups-page">
    <header class="page-head">
      <div>
        <h1>备份与恢复</h1>
        <p class="page-sub">
          备份/恢复是受控安装与维护流程：eng/package.ps1 生成部署工件，恢复由外部流程执行并强制对账。
        </p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          disabled
          disabled-reason="在线备份 Contract 尚未冻结；备份由受控安装流程（eng/package.ps1）生成。"
          >立即备份</IndustrialButton
        >
        <IndustrialButton disabled disabled-reason="自动备份策略 Contract 尚未冻结。"
          >自动备份设置</IndustrialButton
        >
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <div class="danger-box">
      恢复操作需要停机并进行双重确认。恢复期间禁止 PLC 下发新任务，完成后必须重新执行状态对账。
    </div>
    <section class="card">
      <div class="card-head">备份记录投影</div>
      <div class="empty">
        备份记录（文件、时间、类型、大小、内容哈希）来自备份 Contract，v2.2 为 Unconfigured。
      </div>
    </section>
    <section class="card">
      <div class="card-head">备份清单校验（FILE_MANIFEST.sha256）</div>
      <div class="empty">部署工件的 sha256 清单由打包流程生成并由 Updater 校验；HMI 不直接读文件系统。</div>
    </section>
  </div>
</template>

<style scoped>
.page-head {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 12px;
}

.page-head h1 {
  margin: 0;
  font: 800 22px var(--dps-font-display);
}

.page-sub {
  margin: 4px 0 0;
  color: var(--dps-muted);
  font-size: 12px;
}

.page-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.danger-box {
  margin-top: 12px;
  padding: 10px 12px;
  background: rgb(200 77 87/12%);
  border-left: 3px solid var(--dps-danger);
  font-size: 12px;
}

.card {
  margin-top: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.card-head {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
}

.empty {
  padding: 16px;
  color: var(--dps-muted);
  font-size: 12px;
}
</style>
