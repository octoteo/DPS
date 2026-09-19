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
  formatRailOperatingMode,
  formatRailOperatingState,
} from '@/utils/formatters'

type StatusTone = 'success' | 'warning' | 'danger' | 'info' | 'neutral'

interface DeviceSlot {
  key: string
  label: string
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
    key: 'plc',
    label: 'PLC',
    match: (deviceId) => deviceId === 'PLC' || deviceId.startsWith('PLC-'),
  },
  { key: 'robot-01', label: 'ROBOT 1', match: (deviceId) => deviceId === 'ROBOT-01' },
  { key: 'robot-02', label: 'ROBOT 2', match: (deviceId) => deviceId === 'ROBOT-02' },
]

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
  if (!device) return 'Unknown'
  return device.runtimeState
}

function deviceQualityPart(device: DeviceHealth | null): string {
  if (!device) return 'Unknown'
  return `${device.quality}/${device.freshness}`
}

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
</script>

<template>
  <footer class="runtime-rail" aria-label="DPS 持续运行状态">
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

    <div class="runtime-rail__cell runtime-rail__cell--readiness" :title="readinessTitle">
      <span class="runtime-rail__label">{{ t('rail.readiness') }}</span>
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
      class="runtime-rail__cell runtime-rail__cell--device"
      :title="findDevice(slot)?.disabledReason ?? `${slot.label}: ${t('rail.notProvided')}`"
    >
      <span class="runtime-rail__label">{{ slot.label }}</span>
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

    <div class="runtime-rail__cell runtime-rail__cell--comm">
      <span class="runtime-rail__label">{{ t('rail.signalr') }}</span>
      <strong :class="`runtime-rail__value runtime-state--${clientTone(clientState)}`">
        <span aria-hidden="true">{{ statusIcon(clientTone(clientState)) }}</span>
        {{ formatRailClientState(clientState, currentLocale) }}
      </strong>
    </div>

    <div class="runtime-rail__cell runtime-rail__cell--release" :title="releaseLabel">
      <span class="runtime-rail__label">{{ t('rail.release') }}</span>
      <span class="runtime-rail__facts mono">
        <strong class="runtime-rail__value">S {{ serverReleaseId }}</strong>
        <strong class="runtime-rail__value">H {{ hmiReleaseId }}</strong>
      </span>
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
    minmax(0, 1.1fr) minmax(0, 1.35fr) repeat(3, minmax(0, 0.9fr))
    minmax(0, 0.8fr) minmax(0, 1.1fr) minmax(0, 1.1fr) minmax(0, 1fr);
  width: 100%;
  max-width: 100%;
  box-sizing: border-box;
  min-height: 56px;
  overflow: hidden;
  color: #f5f1e8;
  background:
    linear-gradient(90deg, rgb(255 255 255 / 3%) 1px, transparent 1px),
    linear-gradient(180deg, #2c3032, #1f2325);
  background-size:
    18px 100%,
    auto;
  border-top: 3px solid var(--dps-accent);
  box-shadow: 0 -8px 24px rgb(0 0 0 / 12%);
}

.runtime-rail__cell {
  position: relative;
  display: flex;
  min-width: 0;
  flex-direction: column;
  justify-content: center;
  gap: 3px;
  padding: 6px 8px 5px;
  border-right: 1px solid rgb(255 255 255 / 11%);
  overflow: hidden;
  box-sizing: border-box;
}

.runtime-rail__cell::before {
  position: absolute;
  inset: 0 auto 0 0;
  width: 2px;
  background: rgb(255 255 255 / 7%);
  content: '';
}

.runtime-rail__label {
  overflow: hidden;
  color: #aeb5b6;
  font: 600 9px/1 var(--dps-font-display);
  letter-spacing: 0.1em;
  text-overflow: ellipsis;
  white-space: nowrap;
  min-width: 0;
}

.runtime-rail__value,
.runtime-rail__facts,
.runtime-rail__readiness strong {
  overflow: hidden;
  font-size: 11px;
  line-height: 1.2;
  text-overflow: ellipsis;
  white-space: nowrap;
  min-width: 0;
}

.runtime-rail__facts {
  display: grid;
  gap: 2px;
}

.runtime-rail__readiness {
  display: grid;
  gap: 2px;
}

.runtime-rail__readiness strong {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.runtime-state--success {
  color: #78d8a5;
}

.runtime-state--warning {
  color: #f2bc62;
}

.runtime-state--danger {
  color: #ff7a84;
}

.runtime-state--info {
  color: #78bce9;
}

.runtime-state--neutral {
  color: #c0c4c4;
}

.runtime-rail__cell--time {
  border-right: 0;
}

.runtime-rail__subvalue {
  font-size: 10px;
  color: #aeb5b6;
}

.runtime-rail__subsep {
  opacity: 0.5;
  margin-right: 2px;
}

/* 1024px ~ 1365px 工控机/触控平板防截断与流式收缩 */
@media (width <= 1365px) {
  .runtime-rail {
    grid-template-columns:
      minmax(0, 0.85fr) minmax(0, 1.15fr) repeat(3, minmax(0, 0.85fr))
      minmax(0, 0.98fr) minmax(0, 1.15fr) minmax(0, 0.92fr) minmax(0, 0.75fr);
    width: 100%;
    max-width: 100vw;
  }

  .runtime-rail__cell {
    padding: 4px 3px 3px;
  }

  .runtime-rail__label {
    font-size: 8px;
    letter-spacing: 0.01em;
  }

  .runtime-rail__value,
  .runtime-rail__facts,
  .runtime-rail__readiness strong {
    font-size: 9px;
    line-height: 1.15;
  }

  .runtime-rail__cell--release .runtime-rail__value {
    font-size: 8.5px;
    letter-spacing: -0.01em;
  }

  .runtime-rail__subvalue {
    font-size: 8px;
    letter-spacing: -0.02em;
  }
}
</style>
