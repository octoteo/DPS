<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useSafeI18n } from '@/i18n'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useSessionStore } from '@/stores/session.store'
import { formatProblemCode, toSupportedLocale } from '@/utils/formatters'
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
  /** 外部命令执行或业务对账错误，用于在弹窗内直接反馈给用户 */
  externalError?: string | null
}>()
const emit = defineEmits<{ close: []; confirm: [reason: string] }>()
const services = useServices()
const session = useSessionStore()
const { t, locale } = useSafeI18n()
const reason = ref('')
const password = ref('')
const busy = ref(false)
const rawError = ref<unknown>(null)
const error = computed(() => {
  if (!rawError.value) return null
  const cause = rawError.value
  if (cause instanceof ApplicationError) {
    return formatProblemCode(cause.problem, toSupportedLocale(locale.value))
  }
  return cause instanceof Error ? cause.message : t('dialog.reauthFailed')
})
const displayedError = computed(() => props.externalError || error.value)
const reauthenticationClock = ref(Date.now())
let clockTimer: number | null = null
const needsPassword = computed(
  () => props.requiresReauthentication && !session.hasRecentReauthentication(reauthenticationClock.value),
)
const blockedReason = computed(() => {
  if (busy.value) return t('dialog.reauthenticating')
  if (props.extraBlockedReason) return props.extraBlockedReason
  if (props.requiresReason && !reason.value.trim()) return t('dialog.mustInputReason')
  if (needsPassword.value && !password.value) return t('dialog.mustInputPassword')
  return null
})

watch(
  () => props.open,
  (open) => {
    if (open) {
      reason.value = props.defaultReason ?? ''
      password.value = ''
      rawError.value = null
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
  rawError.value = null
  try {
    if (needsPassword.value) {
      const response = await services.auth.reauthenticate({ password: password.value })
      session.markReauthenticated(response.validUntil)
    }
    await services.auth.refreshAntiforgery()
    password.value = ''
    emit('confirm', reason.value.trim())
  } catch (cause) {
    rawError.value = cause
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
          ><small>{{ t('dialog.highRiskNotice') }}</small>
        </div>
      </header>
      <dl>
        <dt>{{ t('dialog.target') }}</dt>
        <dd>{{ target }}</dd>
        <dt>{{ t('dialog.currentState') }}</dt>
        <dd>{{ currentState }}</dd>
        <dt>{{ t('dialog.impact') }}</dt>
        <dd>{{ impact }}</dd>
      </dl>
      <slot />
      <label v-if="requiresReason" class="reason-field">
        <span>{{ t('dialog.reason') }} <span class="required-star">*</span></span>
        <textarea v-model="reason" rows="2" maxlength="240" :placeholder="t('dialog.reasonPlaceholder')" />
      </label>
      <p v-if="requiresReauthentication && !needsPassword" class="reauth-status" role="status">
        {{ t('dialog.reauthActive') }}
      </p>
      <label v-if="needsPassword" class="reauth-field">
        <span class="reauth-label">
          {{ t('dialog.adminPassword') }} [{{
            session.user?.displayName || session.user?.userName || 'Admin'
          }}]
          <span class="required-star">*</span>
        </span>
        <input
          v-model="password"
          type="password"
          autocomplete="current-password"
          :placeholder="t('dialog.adminPasswordPlaceholder')"
        />
        <small class="reauth-tip">{{ t('dialog.adminPasswordTip') }}</small>
      </label>
      <p v-if="displayedError" class="confirm-error" role="alert">{{ displayedError }}</p>
      <p v-else-if="blockedReason" class="blocked-tip" role="status">
        {{ t('dialog.blockedPrefix') }}{{ blockedReason }}
      </p>
      <footer>
        <IndustrialButton @click="emit('close')"> {{ t('common.cancel') }} </IndustrialButton>
        <IndustrialButton
          variant="danger"
          :busy="busy"
          :disabled="Boolean(blockedReason)"
          :disabled-reason="blockedReason"
          @click="confirm"
        >
          {{ t('dialog.confirmSubmit') }}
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
  max-height: calc(100vh - 32px);
  overflow-y: auto;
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
