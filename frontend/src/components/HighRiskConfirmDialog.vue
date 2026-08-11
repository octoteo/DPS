<script setup lang="ts">
import { ref, watch } from 'vue'
import IndustrialButton from './IndustrialButton.vue'

const props = defineProps<{
  open: boolean
  title: string
  target: string
  currentState: string
  impact: string
  requiresReason?: boolean
  requiresReauthentication?: boolean
}>()
const emit = defineEmits<{ close: []; confirm: [reason: string, password: string] }>()
const reason = ref('')
const password = ref('')

watch(
  () => props.open,
  (open) => {
    if (open) {
      reason.value = ''
      password.value = ''
    }
  },
)
</script>

<template>
  <div v-if="open" class="dialog-backdrop" role="presentation" @click.self="emit('close')">
    <section class="confirm-dialog" role="dialog" aria-modal="true" :aria-label="title">
      <header>
        <span class="confirm-dialog__mark">!</span>
        <div>
          <strong>{{ title }}</strong
          ><small>高风险命令 · Server 将重新验证全部门禁</small>
        </div>
      </header>
      <dl>
        <dt>影响对象</dt>
        <dd>{{ target }}</dd>
        <dt>当前状态</dt>
        <dd>{{ currentState }}</dd>
        <dt>预计动作</dt>
        <dd>{{ impact }}</dd>
      </dl>
      <label v-if="requiresReason"
        ><span>操作原因</span><textarea v-model="reason" rows="3" maxlength="240" />
      </label>
      <label v-if="requiresReauthentication"
        ><span>当前用户密码（再认证）</span
        ><input v-model="password" type="password" autocomplete="current-password"
      /></label>
      <footer>
        <IndustrialButton @click="emit('close')"> 取消 </IndustrialButton>
        <IndustrialButton
          variant="danger"
          :disabled="
            Boolean(requiresReason && !reason.trim()) || Boolean(requiresReauthentication && !password)
          "
          disabled-reason="必须填写原因并完成再认证"
          @click="emit('confirm', reason.trim(), password)"
        >
          确认提交命令
        </IndustrialButton>
      </footer>
    </section>
  </div>
</template>

<style scoped>
.dialog-backdrop {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: grid;
  place-items: center;
  background: rgb(20 17 13 / 48%);
  backdrop-filter: blur(2px);
}

.confirm-dialog {
  width: min(520px, calc(100vw - 32px));
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 7px;
  box-shadow: var(--dps-shadow);
}

header {
  display: flex;
  gap: 12px;
  align-items: center;
  padding: 15px;
  border-bottom: 1px solid var(--dps-border);
}

header strong,
header small {
  display: block;
}

header small {
  margin-top: 4px;
  color: var(--dps-muted);
}

.confirm-dialog__mark {
  display: grid;
  place-items: center;
  width: 34px;
  height: 34px;
  color: #fff;
  background: var(--dps-danger);
  border-radius: 50%;
  font-weight: 800;
}

dl {
  display: grid;
  grid-template-columns: 100px 1fr;
  margin: 0;
  padding: 14px;
  gap: 8px;
}

dt {
  color: var(--dps-muted);
}

dd {
  margin: 0;
  font-weight: 650;
}

label {
  display: grid;
  gap: 6px;
  margin: 0 14px 12px;
}

textarea,
input {
  width: 100%;
  padding: 9px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

footer {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  padding: 12px 14px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
}
</style>
