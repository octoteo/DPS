<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
</script>

<template>
  <div class="page upgrade-page">
    <header class="page-head">
      <div>
        <h1>系统升级</h1>
        <p class="page-sub">
          升级由外部 Updater 进程接管（FT-008）：暂停生产、冻结命令、备份数据库、替换程序文件。
        </p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          disabled
          disabled-reason="升级包验证/安装/回滚由外部 Updater 执行；HMI 升级命令 Contract 尚未冻结。"
          >检查在线更新</IndustrialButton
        >
        <IndustrialButton
          disabled
          disabled-reason="升级包验证/安装/回滚由外部 Updater 执行；HMI 升级命令 Contract 尚未冻结。"
          >选择离线包</IndustrialButton
        >
        <IndustrialButton
          disabled
          disabled-reason="升级包验证/安装/回滚由外部 Updater 执行；HMI 升级命令 Contract 尚未冻结。"
          >验证升级包</IndustrialButton
        >
        <IndustrialButton
          disabled
          disabled-reason="升级包验证/安装/回滚由外部 Updater 执行；HMI 升级命令 Contract 尚未冻结。"
          >创建回滚点</IndustrialButton
        >
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <div class="banner">
      <b>未进入维护窗口</b>
      <span>进入维护窗口需要停机、队列清空与有效回滚点；该生命周期由外部 Updater 与安装流程持有。</span>
    </div>
    <section class="card">
      <div class="card-head">升级检查矩阵</div>
      <div class="empty">
        签名、哈希、Schema 兼容性与自检结果由 Updater 校验并审计；当前 Updater 仅实现 initialize（FT-008
        边界）。
      </div>
    </section>
    <section class="card">
      <div class="card-head">回滚点</div>
      <div class="empty">回滚点损坏/恢复语义由 RollbackCoordinator 持有；HMI 只读，不参与执行。</div>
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

.banner {
  margin-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 10px 12px;
  background: var(--dps-surface-2);
  border-left: 3px solid var(--dps-warning);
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
