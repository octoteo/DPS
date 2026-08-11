<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ApplicationError } from '@/api/http-client'
import { terminateSession } from '@/app/terminate-session'
import { unlockWorkstation } from '@/app/workstation-lock'
import { useServices } from '@/app/use-services'
import { hmiReleaseId } from '@/build/release'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import IndustrialButton from './IndustrialButton.vue'

const services = useServices()
const router = useRouter()
const session = useSessionStore()
const runtime = useRuntimeStore()
const password = ref('')
const passwordInput = ref<HTMLInputElement | null>(null)
const busy = ref(false)
const logoutBusy = ref(false)
const message = ref('输入当前用户密码以恢复 Bootstrap、Snapshot 与 SignalR。')
const canUnlock = computed(() => password.value.length > 0 && !busy.value && !logoutBusy.value)
const operator = computed(() => session.user?.displayName ?? session.user?.userName ?? 'Unknown User')
const roles = computed(() => session.user?.roles.join(', ') || 'Unknown Role')

watch(
  () => session.locked,
  async (locked) => {
    if (!locked) return
    password.value = ''
    await nextTick()
    passwordInput.value?.focus()
  },
  { immediate: true },
)

async function submit(): Promise<void> {
  if (!canUnlock.value) return
  busy.value = true
  message.value = '正在由 Server 校验密码并重建安全 Session…'
  try {
    await unlockWorkstation(services.auth, services.coordinator, password.value)
    message.value = '工作站已解锁。'
  } catch (cause) {
    message.value =
      cause instanceof ApplicationError
        ? `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
        : cause instanceof Error
          ? cause.message
          : '工作站解锁失败。'
  } finally {
    password.value = ''
    busy.value = false
    await nextTick()
    if (session.locked) passwordInput.value?.focus()
  }
}

async function logout(): Promise<void> {
  if (logoutBusy.value) return
  logoutBusy.value = true
  message.value = '正在注销锁定的 Session…'
  try {
    const result = await terminateSession(services.auth, services.coordinator, router)
    if (result.error) message.value = 'Server 注销未确认；本地 Session 已安全清除。'
  } finally {
    logoutBusy.value = false
  }
}
</script>

<template>
  <section class="lock-screen" role="dialog" aria-modal="true" aria-labelledby="lock-title">
    <div class="lock-screen__safety-stripe" aria-hidden="true" />
    <article class="lock-panel">
      <header class="lock-panel__header">
        <img src="/assets/domec-logo-red.png" alt="DOMEC 多麦智能制造" />
        <span class="mono">HMI {{ hmiReleaseId }}</span>
      </header>

      <div class="lock-panel__body">
        <div class="lock-mark" aria-hidden="true"><span>LOCK</span><strong>■</strong></div>
        <div>
          <p class="eyebrow">SERVER-ENFORCED WORKSTATION LOCK</p>
          <h1 id="lock-title">工业工作站已锁定</h1>
          <p class="lock-panel__lead">
            当前 Cookie Session 已标记为 Locked。权限命令、Runtime Snapshot 与 SignalR Hub 均由 Server 阻断。
          </p>
        </div>

        <dl class="lock-evidence">
          <div>
            <dt>操作员</dt>
            <dd>{{ operator }}</dd>
          </div>
          <div>
            <dt>角色</dt>
            <dd>{{ roles }}</dd>
          </div>
          <div>
            <dt>Session</dt>
            <dd class="danger-text">Locked · Server confirmed</dd>
          </div>
          <div>
            <dt>Runtime Projection</dt>
            <dd>{{ runtime.clientState }} · 非 Live</dd>
          </div>
        </dl>

        <form @submit.prevent="submit">
          <input
            class="sr-only"
            name="username"
            type="text"
            autocomplete="username"
            :value="session.user?.userName ?? ''"
            readonly
            tabindex="-1"
            aria-hidden="true"
          />
          <label for="unlock-password">当前用户密码</label>
          <input
            id="unlock-password"
            ref="passwordInput"
            v-model="password"
            type="password"
            autocomplete="current-password"
            :disabled="busy || logoutBusy"
          />
          <p class="lock-message" role="status" aria-live="polite">{{ message }}</p>
          <div class="lock-actions">
            <IndustrialButton
              type="button"
              :busy="logoutBusy"
              :disabled="busy || logoutBusy"
              disabled-reason="解锁请求正在处理"
              @click="logout"
            >
              注销 Session
            </IndustrialButton>
            <IndustrialButton
              variant="primary"
              type="submit"
              :busy="busy"
              :disabled="!canUnlock"
              disabled-reason="必须输入当前用户密码"
            >
              验证并解锁
            </IndustrialButton>
          </div>
        </form>
      </div>
    </article>
    <p class="lock-screen__notice">生产 Runtime 继续由 Server/PLC 持有；锁屏不会停止机械流程。</p>
  </section>
</template>

<style scoped>
.lock-screen {
  position: fixed;
  inset: 0;
  z-index: 2000;
  display: grid;
  overflow: auto;
  place-items: center;
  padding: 34px;
  color: #f3f0e8;
  background:
    linear-gradient(90deg, rgb(255 255 255 / 3%) 1px, transparent 1px),
    linear-gradient(rgb(255 255 255 / 3%) 1px, transparent 1px),
    radial-gradient(circle at 50% 38%, #3b4143, #171a1b 68%);
  background-size:
    28px 28px,
    28px 28px,
    auto;
}

.lock-screen__safety-stripe {
  position: fixed;
  inset: 0 0 auto;
  height: 12px;
  background: repeating-linear-gradient(135deg, #e2ad25 0 18px, #242729 18px 36px);
}

.lock-panel {
  width: min(720px, calc(100vw - 40px));
  overflow: hidden;
  background: #252a2c;
  border: 1px solid #697174;
  border-top: 4px solid #c80012;
  border-radius: 5px;
  box-shadow: 0 32px 90px rgb(0 0 0 / 45%);
}

.lock-panel__header {
  display: flex;
  align-items: center;
  min-height: 50px;
  padding: 8px 16px;
  background: #ece7dc;
  border-bottom: 1px solid #6a7072;
  color: #36312b;
}

.lock-panel__header img {
  width: 100px;
}

.lock-panel__header span {
  margin-left: auto;
  font-size: 11px;
}

.lock-panel__body {
  display: grid;
  grid-template-columns: 86px 1fr;
  gap: 22px;
  padding: 30px 34px 32px;
}

.lock-mark {
  display: grid;
  width: 78px;
  height: 96px;
  place-items: center;
  align-content: center;
  border: 1px solid #ff6f7b;
  color: #ff7681;
  background: rgb(200 0 18 / 12%);
}

.lock-mark span {
  font: 700 10px var(--dps-font-display);
  letter-spacing: 0.18em;
}

.lock-mark strong {
  margin-top: 10px;
  font-size: 28px;
}

.eyebrow {
  margin: 0 0 7px;
  color: #ff7883;
  font: 700 10px var(--dps-font-display);
  letter-spacing: 0.14em;
}

h1 {
  margin: 0;
  font: 760 30px/1.1 var(--dps-font-display);
}

.lock-panel__lead {
  max-width: 570px;
  margin: 12px 0 0;
  color: #bec4c5;
  line-height: 1.65;
}

.lock-evidence,
form {
  grid-column: 2;
}

.lock-evidence {
  display: grid;
  grid-template-columns: 1fr 1fr;
  margin: 0;
  border: 1px solid #474e50;
}

.lock-evidence div {
  padding: 10px 12px;
  border-right: 1px solid #474e50;
  border-bottom: 1px solid #474e50;
}

.lock-evidence div:nth-child(2n) {
  border-right: 0;
}

.lock-evidence div:nth-last-child(-n + 2) {
  border-bottom: 0;
}

dt {
  color: #959ea0;
  font-size: 10px;
  letter-spacing: 0.08em;
}

dd {
  margin: 4px 0 0;
  font-weight: 700;
}

.danger-text {
  color: #ff7d87;
}

form {
  display: grid;
  gap: 8px;
}

label {
  color: #d9dddc;
  font-weight: 700;
}

input {
  min-height: 48px;
  padding: 0 13px;
  color: #f7f5ef;
  background: #171a1b;
  border: 1px solid #70787a;
  border-radius: 3px;
  font: 18px var(--dps-font-mono);
}

.lock-message {
  min-height: 18px;
  margin: 2px 0 0;
  color: #b8c0c1;
  font-size: 11px;
}

.lock-actions {
  --dps-button-text: #f2f0e9;
  --dps-button-background: #303638;
  --dps-button-border: #7a8385;
  --dps-button-hover-background: #3a4244;
  --dps-button-hover-border: #b0b8ba;
  --dps-button-primary-text: #211d14;
  --dps-button-primary-background: #d9a51f;
  --dps-button-primary-border: #f0c353;
  --dps-button-primary-hover-background: #efbb32;
  --dps-button-primary-hover-border: #f7d575;

  display: flex;
  justify-content: flex-end;
  gap: 10px;
  margin-top: 4px;
}

.lock-screen__notice {
  position: fixed;
  inset: auto 24px 16px;
  margin: 0;
  color: #9fa7a8;
  text-align: center;
  font: 11px var(--dps-font-mono);
}

@media (width <= 720px) {
  .lock-screen {
    padding: 18px;
  }

  .lock-panel__body {
    grid-template-columns: 1fr;
    padding: 24px;
  }

  .lock-mark {
    display: none;
  }

  .lock-evidence,
  form {
    grid-column: 1;
  }
}
</style>
