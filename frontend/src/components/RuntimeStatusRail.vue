<script setup lang="ts">
import { computed } from 'vue'
import { toSupportedLocale, useSafeI18n, type SupportedLocale, type MessageKey } from '@/i18n'
import type {
  BootstrapResponse,
  ClientRuntimeState,
  DeviceHealth,
  RuntimeSnapshot,
} from '@/contracts/runtime'
import {
  formatOperatingMode,
  formatOperatingState,
  formatRailClientState,
  formatRailDeviceQuality,
  formatRailDeviceState,
  formatRailOperatingMode,
  formatRailOperatingState,
} from '@/utils/formatters'
import { formatDisplayVersion } from '@/build/release'

type StatusTone = 'success' | 'warning' | 'danger' | 'info' | 'neutral'

interface DeviceSlot {
  key: string
  labelKey: MessageKey
  fallbackLabel: string
  match: (deviceId: string) => boolean
}

const props = defineProps<{
  bootstrap: BootstrapResponse | null
  snapshot: RuntimeSnapshot | null
  clientState: ClientRuntimeState
  displayName: string
  roles: string[]
  now: Date
  locale: string
  hmiReleaseId: string
}>()

const { t: baseT } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(props.locale))

function t(key: MessageKey, ...args: unknown[]): string {
  try {
    return baseT(key, args[0] ?? {}, { locale: currentLocale.value })
  } catch {
    return baseT(key, ...args)
  }
}

const deviceSlots: DeviceSlot[] = [
  {
    key: 'robot-01',
    labelKey: 'rail.robot1',
    fallbackLabel: '机器人 1',
    match: (deviceId) => deviceId === 'ROBOT-01' || deviceId === 'ROBOT_01',
  },
  {
    key: 'robot-02',
    labelKey: 'rail.robot2',
    fallbackLabel: '机器人 2',
    match: (deviceId) => deviceId === 'ROBOT-02' || deviceId === 'ROBOT_02',
  },
  {
    key: 'conveyor-01',
    labelKey: 'rail.conveyor',
    fallbackLabel: '主输送线',
    match: (deviceId) => deviceId === 'CONVEYOR-01' || deviceId === 'CONVEYOR',
  },
  {
    key: 'cam-01',
    labelKey: 'rail.scanner1',
    fallbackLabel: '读码器 1',
    match: (deviceId) => deviceId === 'CAM-01' || deviceId === 'CAM',
  },
  {
    key: 'cam-02',
    labelKey: 'rail.scanner2',
    fallbackLabel: '读码器 2',
    match: (deviceId) => deviceId === 'CAM-02',
  },
  {
    key: 'scale-01',
    labelKey: 'rail.scale',
    fallbackLabel: '称重机',
    match: (deviceId) => deviceId === 'SCALE-01' || deviceId === 'SCALE',
  },
]

function slotLabel(slot: DeviceSlot): string {
  try {
    return t(slot.labelKey) || slot.fallbackLabel
  } catch {
    return slot.fallbackLabel
  }
}

const serviceReady = computed(() => props.bootstrap?.serviceReady ?? null)
const operationalReady = computed(
  () => props.snapshot?.operationalReady ?? props.bootstrap?.operationalReady ?? null,
)
const modeStateTitle = computed(() => {
  const modeFull = formatOperatingMode(props.snapshot?.operatingMode, currentLocale.value)
  const stateFull = formatOperatingState(props.snapshot?.runtimeState, currentLocale.value)
  return `${t('rail.modePrefix')}: ${modeFull} · ${t('rail.statePrefix')}: ${stateFull}`
})
const readinessTitle = computed(() => {
  const reasons =
    props.snapshot?.operationalDisabledReasons ?? props.bootstrap?.operationalDisabledReasons ?? []
  return reasons.length > 0 ? reasons.join('；') : t('rail.noBlockedReason')
})
const serverReleaseId = computed(() => props.bootstrap?.serverReleaseId ?? 'Unknown')
const releaseLabel = computed(() => `Server ${serverReleaseId.value}; HMI ${props.hmiReleaseId}`)
const displayVersion = computed(() => formatDisplayVersion(props.hmiReleaseId || serverReleaseId.value))
const userLabel = computed(() => {
  const roleLabel = props.roles.length > 0 ? props.roles.join(', ') : t('rail.noRole')
  return `${props.displayName} · ${roleLabel}`
})
const dateOnlyLabel = computed(() =>
  props.now.toLocaleDateString(props.locale, {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }),
)
const timeOnlyLabel = computed(() =>
  props.now.toLocaleTimeString(props.locale, {
    hour12: false,
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  }),
)
const timeLabel = computed(() => `${dateOnlyLabel.value} ${timeOnlyLabel.value}`)

function findDevice(slot: DeviceSlot): DeviceHealth | null {
  return props.snapshot?.devices.find((device) => slot.match(device.deviceId.toUpperCase())) ?? null
}

function booleanTone(value: boolean | null): StatusTone {
  if (value === null) return 'neutral'
  return value ? 'success' : 'danger'
}

function clientTone(state: ClientRuntimeState): StatusTone {
  if (state === 'Live') return 'success'
  if (state === 'Resyncing' || state === 'Reconnecting' || state === 'Bootstrapping') return 'info'
  return 'danger'
}

function deviceTone(device: DeviceHealth | null): StatusTone {
  if (!device) return 'neutral'
  if (
    device.quality === 'Bad' ||
    device.quality === 'Stale' ||
    device.quality === 'Unknown' ||
    device.freshness === 'Stale' ||
    device.freshness === 'Unknown'
  ) {
    return 'danger'
  }
  if (device.quality === 'Uncertain' || device.freshness === 'Aging') return 'warning'
  return 'success'
}

function deviceStatePart(device: DeviceHealth | null): string {
  if (!device) return currentLocale.value === 'en-US' ? 'Unknown' : '未知'
  return formatRailDeviceState(device.runtimeState, currentLocale.value)
}

function deviceQualityPart(device: DeviceHealth | null): string {
  if (!device) return currentLocale.value === 'en-US' ? 'Unknown' : '未知'
  return formatRailDeviceQuality(device.quality, device.freshness, currentLocale.value)
}

const emit = defineEmits<{
  (e: 'toggle-diagnostics'): void
}>()

function statusIcon(tone: StatusTone): string {
  const icons: Record<StatusTone, string> = {
    success: '●',
    warning: '◆',
    danger: '▲',
    info: '↻',
    neutral: '○',
  }
  return icons[tone]
}

const isBlocked = computed(() => operationalReady.value === false || serviceReady.value === false)
</script>

<template>
  <footer class="runtime-rail" :class="{ 'runtime-rail--blocked': isBlocked }" aria-label="DPS 持续运行状态">
    <div class="runtime-rail__cell runtime-rail__cell--mode" :title="modeStateTitle">
      <span class="runtime-rail__label">{{ t('rail.modeState') }}</span>
      <span class="runtime-rail__facts">
        <strong class="runtime-rail__value"
          >{{ t('rail.modePrefix') }}
          {{ formatRailOperatingMode(snapshot?.operatingMode, currentLocale) }}</strong
        >
        <strong class="runtime-rail__value"
          >{{ t('rail.statePrefix') }}
          {{ formatRailOperatingState(snapshot?.runtimeState, currentLocale) }}</strong
        >
      </span>
    </div>

    <div
      class="runtime-rail__cell runtime-rail__cell--readiness runtime-rail__cell--interactive"
      :title="`${readinessTitle} · 点击查看底层运行证据与诊断`"
      role="button"
      tabindex="0"
      @click="emit('toggle-diagnostics')"
      @keydown.enter="emit('toggle-diagnostics')"
      @keydown.space.prevent="emit('toggle-diagnostics')"
    >
      <span class="runtime-rail__label">
        <span>{{ t('rail.readiness') }}</span>
        <span class="runtime-rail__hint-icon" aria-hidden="true">⚙</span>
      </span>
      <span class="runtime-rail__readiness">
        <strong :class="`runtime-state--${booleanTone(serviceReady)}`">
          <span aria-hidden="true">{{ statusIcon(booleanTone(serviceReady)) }}</span>
          {{ t('rail.service') }}
          {{ serviceReady === null ? t('rail.unknown') : serviceReady ? t('rail.ready') : t('rail.blocked') }}
        </strong>
        <strong :class="`runtime-state--${booleanTone(operationalReady)}`">
          <span aria-hidden="true">{{ statusIcon(booleanTone(operationalReady)) }}</span>
          {{ t('rail.operational') }}
          {{
            operationalReady === null
              ? t('rail.unknown')
              : operationalReady
                ? t('rail.ready')
                : t('rail.blocked')
          }}
        </strong>
      </span>
    </div>

    <div
      v-for="slot in deviceSlots"
      :key="slot.key"
      class="runtime-rail__cell runtime-rail__cell--device runtime-rail__cell--interactive"
      :title="`${findDevice(slot)?.disabledReason ?? `${slotLabel(slot)}: ${t('rail.notProvided')}`} · 点击查看设备诊断`"
      role="button"
      tabindex="0"
      @click="emit('toggle-diagnostics')"
      @keydown.enter="emit('toggle-diagnostics')"
      @keydown.space.prevent="emit('toggle-diagnostics')"
    >
      <span class="runtime-rail__label">
        <span>{{ slotLabel(slot) }}</span>
        <span class="runtime-rail__hint-icon" aria-hidden="true">⚙</span>
      </span>
      <span class="runtime-rail__facts">
        <strong :class="`runtime-rail__value runtime-state--${deviceTone(findDevice(slot))}`">
          <span aria-hidden="true">{{ statusIcon(deviceTone(findDevice(slot))) }}</span>
          {{ deviceStatePart(findDevice(slot)) }}
        </strong>
        <strong class="runtime-rail__value mono runtime-rail__subvalue">
          <span class="runtime-rail__subsep">{{ ' · ' }}</span
          >{{ deviceQualityPart(findDevice(slot)) }}
        </strong>
      </span>
    </div>

    <div
      class="runtime-rail__cell runtime-rail__cell--comm runtime-rail__cell--interactive"
      :title="`${t('rail.signalr')}: ${formatRailClientState(clientState, currentLocale)} · 点击查看通信链路诊断`"
      role="button"
      tabindex="0"
      @click="emit('toggle-diagnostics')"
      @keydown.enter="emit('toggle-diagnostics')"
      @keydown.space.prevent="emit('toggle-diagnostics')"
    >
      <span class="runtime-rail__label">
        <span>{{ t('rail.signalr') }}</span>
        <span class="runtime-rail__hint-icon" aria-hidden="true">⚙</span>
      </span>
      <strong :class="`runtime-rail__value runtime-state--${clientTone(clientState)}`">
        <span aria-hidden="true">{{ statusIcon(clientTone(clientState)) }}</span>
        {{ formatRailClientState(clientState, currentLocale) }}
      </strong>
    </div>

    <div class="runtime-rail__cell runtime-rail__cell--release" :title="releaseLabel">
      <span class="runtime-rail__label">{{ t('rail.release') }}</span>
      <strong class="runtime-rail__value mono">{{ displayVersion }}</strong>
    </div>

    <div class="runtime-rail__cell runtime-rail__cell--operator" :title="userLabel">
      <span class="runtime-rail__label">{{ t('rail.operatorRole') }}</span>
      <span class="runtime-rail__facts">
        <strong class="runtime-rail__value">{{ displayName }}</strong>
        <strong class="runtime-rail__value">{{
          roles.length > 0 ? roles.join(', ') : t('rail.noRole')
        }}</strong>
      </span>
    </div>

    <time
      class="runtime-rail__cell runtime-rail__cell--time"
      :datetime="now.toISOString()"
      :title="timeLabel"
    >
      <span class="runtime-rail__label">{{ t('rail.localTime') }}</span>
      <span class="runtime-rail__facts mono">
        <strong class="runtime-rail__value">{{ dateOnlyLabel }}</strong>
        <strong class="runtime-rail__value">{{ timeOnlyLabel }}</strong>
      </span>
    </time>
  </footer>
</template>

<style scoped>
.runtime-rail {
  display: grid;
  grid-template-columns:
    minmax(0, 1.05fr) minmax(0, 1.25fr) repeat(6, minmax(0, 0.78fr))
    minmax(0, 0.75fr) minmax(0, 1fr) minmax(0, 1fr) minmax(0, 0.95fr);
  width: 100%;
  max-width: 100%;
  box-sizing: border-box;
  min-height: 48px;
  overflow: hidden;
  color: var(--dps-text, #2b2620);
  background: var(--dps-surface-2, #f7f4ec);
  border-top: 1px solid var(--dps-border-strong, #cfc4b0);
  box-shadow: 0 -2px 8px rgb(48 38 24 / 6%);
  transition:
    border-color 0.25s,
    box-shadow 0.25s,
    background 0.2s;
}

.runtime-rail--blocked {
  border-top: 2px solid var(--dps-danger, #c8000f);
  box-shadow: 0 -2px 10px color-mix(in srgb, var(--dps-danger, #c8000f) 20%, transparent);
}

.runtime-rail__cell {
  position: relative;
  display: flex;
  min-width: 0;
  flex-direction: column;
  justify-content: center;
  gap: 2px;
  padding: 5px 8px 4px;
  border-right: 1px solid var(--dps-border, #ded5c4);
  overflow: hidden;
  box-sizing: border-box;
  transition: background 0.15s ease;
}

.runtime-rail__cell--interactive {
  cursor: pointer;
}

.runtime-rail__cell--interactive:hover {
  background: color-mix(in srgb, var(--dps-primary, #b8860b) 9%, var(--dps-surface, #fffdf8));
}

.runtime-rail__cell--interactive:focus-visible {
  outline: 1px solid var(--dps-primary, #b8860b);
  outline-offset: -1px;
}

.runtime-rail__label {
  display: flex;
  align-items: center;
  justify-content: space-between;
  overflow: hidden;
  color: var(--dps-muted, #81796c);
  font: 700 9px/1 var(--dps-font-display);
  letter-spacing: 0.06em;
  text-overflow: ellipsis;
  white-space: nowrap;
  min-width: 0;
}

.runtime-rail__hint-icon {
  font-size: 9px;
  opacity: 0.45;
  transition:
    opacity 0.15s,
    color 0.15s;
}

.runtime-rail__cell--interactive:hover .runtime-rail__hint-icon {
  opacity: 1;
  color: var(--dps-primary, #b8860b);
}

.runtime-rail__value,
.runtime-rail__facts,
.runtime-rail__readiness strong {
  overflow: hidden;
  font-size: 11px;
  line-height: 1.25;
  text-overflow: ellipsis;
  white-space: nowrap;
  min-width: 0;
  color: var(--dps-text, #2b2620);
}

.runtime-rail__facts {
  display: grid;
  gap: 1px;
}

.runtime-rail__readiness {
  display: grid;
  gap: 1px;
}

.runtime-rail__readiness strong {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.runtime-state--success {
  color: var(--dps-success, #2f855a);
}

.runtime-state--warning {
  color: var(--dps-warning, #dd6b20);
}

.runtime-state--danger {
  color: var(--dps-danger, #c8000f);
}

.runtime-state--info {
  color: var(--dps-info, #3178b8);
}

.runtime-state--neutral {
  color: var(--dps-muted, #81796c);
}

.runtime-rail__cell--time {
  border-right: 0;
}

.runtime-rail__subvalue {
  font-size: 10px;
  color: var(--dps-muted, #81796c);
}

.runtime-rail__subsep {
  opacity: 0.6;
  margin-right: 2px;
}

/* 1024px ~ 1365px 工控机/触控平板防截断与流式收缩 */
@media (width <= 1365px) {
  .runtime-rail {
    grid-template-columns:
      minmax(0, 0.8fr) minmax(0, 0.98fr) repeat(6, minmax(0, 0.78fr))
      minmax(0, 0.95fr) minmax(0, 0.72fr) minmax(0, 0.66fr) minmax(0, 0.62fr);
    width: 100%;
    max-width: 100vw;
  }

  .runtime-rail__cell {
    padding: 4px 2px 3px;
  }

  .runtime-rail__label {
    font-size: 8px;
    letter-spacing: 0.01em;
  }

  .runtime-rail__value,
  .runtime-rail__facts,
  .runtime-rail__readiness strong {
    font-size: 8.5px;
    line-height: 1.15;
  }

  .runtime-rail__cell--release .runtime-rail__value {
    font-size: 8px;
    letter-spacing: -0.02em;
  }

  .runtime-rail__subvalue {
    font-family: var(--dps-font-sans, inherit);
    font-size: 7px;
    letter-spacing: -0.03em;
  }

  .runtime-rail__subsep {
    margin-right: 0;
  }
}
</style>
