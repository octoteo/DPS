<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useSessionStore } from '@/stores/session.store'
import IndustrialButton from './IndustrialButton.vue'

const props = defineProps<{
  open: boolean
  title: string
  target: string
  currentState: string
  impact: string
  requiresReason?: boolean
  requiresReauthentication?: boolean
  /** 默认操作原因（如“新增用户账号”），便于快速填报合规审计原因 */
  defaultReason?: string
  /** 视图插槽表单的额外阻断原因（如必填字段未填）；为空表示不阻断。 */
  extraBlockedReason?: string | null
}>()
const emit = defineEmits<{ close: []; confirm: [reason: string] }>()
const services = useServices()
const session = useSessionStore()
const reason = ref('')
const password = ref('')
const busy = ref(false)
const error = ref<string | null>(null)
const reauthenticationClock = ref(Date.now())
let clockTimer: number | null = null
const needsPassword = computed(
  () => props.requiresReauthentication && !session.hasRecentReauthentication(reauthenticationClock.value),
)
const blockedReason = computed(() => {
  if (busy.value) return '正在完成 Server 再认证'
  if (props.extraBlockedReason) return props.extraBlockedReason
  if (props.requiresReason && !reason.value.trim()) return '必须填写操作原因'
  if (needsPassword.value && !password.value) return '必须输入当前管理员密码完成再认证'
  return null
})

watch(
  () => props.open,
  (open) => {
    if (open) {
      reason.value = props.defaultReason ?? ''
      password.value = ''
      error.value = null
      busy.value = false
      reauthenticationClock.value = Date.now()
      if (clockTimer === null) {
        clockTimer = window.setInterval(() => {
          reauthenticationClock.value = Date.now()
        }, 1_000)
      }
    } else if (clockTimer !== null) {
      window.clearInterval(clockTimer)
      clockTimer = null
    }
  },
  { immediate: true },
)

onBeforeUnmount(() => {
  if (clockTimer !== null) window.clearInterval(clockTimer)
})

async function confirm(): Promise<void> {
  if (blockedReason.value) return
  busy.value = true
  error.value = null
  try {
    if (needsPassword.value) {
      const response = await services.auth.reauthenticate({ password: password.value })
      session.markReauthenticated(response.validUntil)
    }
    await services.auth.refreshAntiforgery()
    password.value = ''
    emit('confirm', reason.value.trim())
  } catch (cause) {
    error.value =
      cause instanceof ApplicationError
        ? `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
        : cause instanceof Error
          ? cause.message
          : '再认证失败'
  } finally {
    password.value = ''
    busy.value = false
  }
}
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
      <slot />
      <label v-if="requiresReason" class="reason-field">
        <span>操作原因 <span class="required-star">*</span></span>
        <textarea
          v-model="reason"
          rows="2"
          maxlength="240"
          placeholder="请输入合规审计要求的操作原因"
        />
      </label>
      <p v-if="requiresReauthentication && !needsPassword" class="reauth-status" role="status">
        ● 当前 Session 的近期再认证仍有效；Server 将在命令入口再次验证有效期。
      </p>
      <label v-if="needsPassword" class="reauth-field">
        <span class="reauth-label">
          当前登录管理员密码 [{{ session.user?.displayName || session.user?.userName || '当前管理员' }}]
          <span class="required-star">*</span>
        </span>
        <input
          v-model="password"
          type="password"
          autocomplete="current-password"
          :placeholder="`请输入您本人 (${session.user?.userName || 'admin'}) 的登录密码完成再认证`"
        />
        <small class="reauth-tip">⚠️ 操作提示：此处要求输入当前管理员登录密码进行安全提权，并非新用户的临时密码。</small>
      </label>
      <p v-if="error" class="confirm-error" role="alert">{{ error }}</p>
      <p v-else-if="blockedReason" class="blocked-tip" role="status">
        ⚠️ 提交前需要完成：{{ blockedReason }}
      </p>
      <footer>
        <IndustrialButton @click="emit('close')"> 取消 </IndustrialButton>
        <IndustrialButton
          variant="danger"
          :busy="busy"
          :disabled="Boolean(blockedReason)"
          :disabled-reason="blockedReason"
          @click="confirm"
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

.reauth-status,
.confirm-error {
  margin: 0 14px 12px;
  padding: 9px 10px;
  border: 1px solid currentcolor;
  border-radius: 3px;
  font-size: 11px;
}

.reauth-status {
  color: var(--dps-success);
  background: color-mix(in srgb, var(--dps-success) 8%, transparent);
}

.confirm-error {
  color: var(--dps-danger);
  background: color-mix(in srgb, var(--dps-danger) 7%, transparent);
}

.reauth-label {
  font-weight: 600;
  color: var(--dps-danger);
}

.reauth-tip {
  color: var(--dps-muted);
  font-size: 11px;
  line-height: 1.4;
}

.required-star {
  color: var(--dps-danger);
  font-weight: bold;
}

.reason-field {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.blocked-tip {
  margin: 0 14px 12px;
  padding: 8px 10px;
  border: 1px solid var(--dps-warning);
  border-radius: 3px;
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-warning);
  background: color-mix(in srgb, var(--dps-warning) 10%, transparent);
}
</style>
