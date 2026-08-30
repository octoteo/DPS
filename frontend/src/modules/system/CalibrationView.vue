<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
</script>

<template>
  <div class="page calibration-page">
    <header class="page-head">
      <div>
        <h1>标定</h1>
        <p class="page-sub">
          内部统一存储 mm + degree；示教与偏移保存需要手动模式、安全回路与设备命令 Contract。
        </p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled disabled-reason="标定导出（受审计导出）Contract 尚未冻结。"
          >导出标定</IndustrialButton
        >
        <IndustrialButton
          disabled
          disabled-reason="示教需要手动设备命令（Jog/Teach）Contract；v2.2 未冻结，且要求手动模式 + 安全回路闭合。"
          >示教当前点</IndustrialButton
        >
        <IndustrialButton disabled disabled-reason="偏移保存需要标定写 Contract；v2.2 未冻结。"
          >保存偏移</IndustrialButton
        >
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <div class="danger-box">
      标定涉及机器人坐标事实：在标定 Contract 冻结前，任何示教/保存动作保持 fail-closed，不得以演示值填充。
    </div>
    <section class="card">
      <div class="card-head">标定点投影</div>
      <div class="empty">
        标定点清单来自 PlantGeometry/标定 Contract，当前为 Unconfigured（TODO_SITE_CONFIRMATION）。
      </div>
    </section>
    <section class="card">
      <div class="card-head">坐标编辑器</div>
      <div class="empty">
        X/Y/Z/R 坐标编辑器在标定 Contract 冻结后启用；二维与三维共用同一 PlantGeometry 坐标模型。
      </div>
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
