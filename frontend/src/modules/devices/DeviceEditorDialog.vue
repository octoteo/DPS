<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import type { DeviceLedgerItem, DeviceLedgerSavePayload, DeviceProfileTemplate } from '@/contracts/production'

const props = defineProps<{
  open: boolean
  device: DeviceLedgerItem | null
  profiles: DeviceProfileTemplate[]
  saving: boolean
  error: string | null
}>()

const emit = defineEmits<{
  (e: 'close'): void
  (e: 'save', payload: { payload: DeviceLedgerSavePayload; reason: string }): void
}>()

const deviceId = ref('')
const name = ref('')
const deviceType = ref('Robot')
const deviceProfile = ref('')
const protocol = ref('OpcUa')
const host = ref('127.0.0.1')
const port = ref(4840)
const endpointUrl = ref('')
const enabled = ref(true)
const criticality = ref<'Normal' | 'Critical'>('Normal')
const reason = ref('更新设备通信与参数配置')

// 存储原始的额外 JSON 字段以实现无损保留
const extraConnectionOptions = ref<Record<string, unknown>>({})
const rawBindingJson = ref<string>('{}')
const rawTimingJson = ref<string | null>(null)

const validationError = ref<string | null>(null)

const isEdit = computed(() => props.device !== null)

const selectedProfile = computed(
  () => props.profiles.find((p) => p.profileId === deviceProfile.value) ?? null,
)

const availableProtocols = computed(() => {
  if (selectedProfile.value && selectedProfile.value.supportedProtocols.length > 0) {
    return selectedProfile.value.supportedProtocols
  }
  return ['OpcUa', 'CustomTcp', 'ModbusTcp']
})

function formatProtocolName(p: string): string {
  switch (p) {
    case 'OpcUa':
      return 'OPC UA 工业协议'
    case 'CustomTcp':
      return '自定义 TCP 协议'
    case 'ModbusTcp':
      return 'Modbus TCP 协议'
    default:
      return p
  }
}

watch(
  () => props.open,
  (newOpen) => {
    if (!newOpen) return
    validationError.value = null

    if (props.device) {
      deviceId.value = props.device.deviceId
      name.value = props.device.name
      deviceType.value = props.device.deviceType
      deviceProfile.value = props.device.deviceProfile
      protocol.value = props.device.protocol
      enabled.value = props.device.enabled
      criticality.value = props.device.criticality
      reason.value = '更新设备台账与连接配置'

      // 解析连接配置
      try {
        const connObj = JSON.parse(props.device.connectionProfile) as Record<string, unknown>
        if (typeof connObj.host === 'string') {
          host.value = connObj.host
        } else {
          host.value = '127.0.0.1'
        }
        if (typeof connObj.port === 'number') {
          port.value = connObj.port
        } else if (typeof connObj.port === 'string') {
          port.value = Number(connObj.port) || 4840
        } else {
          port.value = 4840
        }

        if (connObj.extraOptions && typeof connObj.extraOptions === 'object') {
          const extra = connObj.extraOptions as Record<string, unknown>
          if (typeof extra.endpointUrl === 'string') {
            endpointUrl.value = extra.endpointUrl
          } else {
            endpointUrl.value = ''
          }
          const restOptions: Record<string, unknown> = {}
          for (const [k, v] of Object.entries(extra)) {
            if (k !== 'endpointUrl') {
              restOptions[k] = v
            }
          }
          extraConnectionOptions.value = restOptions
        } else {
          endpointUrl.value = ''
          extraConnectionOptions.value = {}
        }
      } catch {
        host.value = '127.0.0.1'
        port.value = 4840
        endpointUrl.value = ''
        extraConnectionOptions.value = {}
      }

      rawBindingJson.value = props.device.bindingProfile
      rawTimingJson.value = props.device.timingProfile
    } else {
      deviceId.value = ''
      name.value = ''
      deviceType.value = 'Robot'
      deviceProfile.value = props.profiles[0]?.profileId ?? 'GantryRobot.V1'
      protocol.value = props.profiles[0]?.supportedProtocols[0] ?? 'OpcUa'
      host.value = '127.0.0.1'
      port.value = 4840
      endpointUrl.value = 'opc.tcp://127.0.0.1:4840/'
      enabled.value = true
      criticality.value = 'Normal'
      reason.value = '录入新设备台账与通信参数'
      extraConnectionOptions.value = {}
      rawBindingJson.value = props.profiles[0]?.defaultBindingProfileJson ?? '{}'
      rawTimingJson.value = null
    }
  },
  { immediate: true },
)

// 变更 Profile 时自动联动默认协议和模板
function onProfileChange(): void {
  const prof = selectedProfile.value
  if (!prof) return
  if (!prof.supportedProtocols.includes(protocol.value)) {
    protocol.value = prof.supportedProtocols[0] ?? 'OpcUa'
  }
  try {
    const defaultConn = JSON.parse(prof.defaultConnectionProfileJson) as Record<string, unknown>
    if (typeof defaultConn.host === 'string') {
      host.value = defaultConn.host
    }
    if (typeof defaultConn.port === 'number') {
      port.value = defaultConn.port
    } else if (typeof defaultConn.port === 'string') {
      port.value = Number(defaultConn.port) || port.value
    }
    if (defaultConn.extraOptions && typeof defaultConn.extraOptions === 'object') {
      const extra = defaultConn.extraOptions as Record<string, unknown>
      if (typeof extra.endpointUrl === 'string') {
        endpointUrl.value = extra.endpointUrl
      }
    }
  } catch {
    // 忽略模板解析异常
  }
  rawBindingJson.value = prof.defaultBindingProfileJson
  rawTimingJson.value = prof.defaultTimingProfileJson
}

// 地址与终结点同步建议
function syncOpcUaEndpoint(): void {
  if (protocol.value === 'OpcUa') {
    endpointUrl.value = `opc.tcp://${host.value.trim()}:${String(port.value)}/`
  }
}

function handleSave(): void {
  validationError.value = null

  const trimmedId = deviceId.value.trim()
  const trimmedName = name.value.trim()
  const trimmedHost = host.value.trim()
  const trimmedReason = reason.value.trim()

  if (!trimmedId) {
    validationError.value = '设备编号不能为空。'
    return
  }
  if (!/^[a-zA-Z0-9_-]+$/.test(trimmedId)) {
    validationError.value = '设备编号仅允许字母、数字、下划线及连字符。'
    return
  }
  if (!trimmedName) {
    validationError.value = '设备名称不能为空。'
    return
  }
  if (!deviceType.value) {
    validationError.value = '请选择设备分类。'
    return
  }
  if (!deviceProfile.value) {
    validationError.value = '请选择设备描述模板。'
    return
  }
  if (!trimmedHost) {
    validationError.value = '主机地址不能为空。'
    return
  }
  if (enabled.value && trimmedHost.toUpperCase() === 'TODO_SITE_CONFIRMATION') {
    validationError.value = '已启用的设备禁止填写占位主机地址（TODO_SITE_CONFIRMATION）。'
    return
  }
  if (port.value < 1 || port.value > 65535) {
    validationError.value = '端口号必须在 1～65535 之间。'
    return
  }

  // OPC UA 校验
  if (protocol.value === 'OpcUa' && endpointUrl.value) {
    try {
      const uri = new URL(endpointUrl.value)
      if (uri.hostname.toLowerCase() !== trimmedHost.toLowerCase()) {
        validationError.value = `终结点主机（${uri.hostname}）与配置主机（${trimmedHost}）不一致。`
        return
      }
      if (uri.port && Number(uri.port) !== port.value) {
        validationError.value = `终结点端口（${uri.port}）与配置端口（${String(port.value)}）不一致。`
        return
      }
    } catch {
      validationError.value = 'OPC UA 终结点 URL 格式不合法。'
      return
    }
  }

  if (!trimmedReason) {
    validationError.value = '请填写本次设备配置变更原因。'
    return
  }

  // 构造连接 Profile
  const connectionProfile: Record<string, unknown> = {
    host: trimmedHost,
    port: port.value,
  }
  if (protocol.value === 'OpcUa') {
    connectionProfile.extraOptions = {
      ...extraConnectionOptions.value,
      endpointUrl: endpointUrl.value.trim() || `opc.tcp://${trimmedHost}:${String(port.value)}/`,
    }
  } else if (Object.keys(extraConnectionOptions.value).length > 0) {
    connectionProfile.extraOptions = extraConnectionOptions.value
  }

  let bindingObj: Record<string, unknown> = {}
  try {
    bindingObj = JSON.parse(rawBindingJson.value) as Record<string, unknown>
  } catch {
    validationError.value = '底层绑定配置文件（Binding Profile）格式错误，非有效 JSON。'
    return
  }

  let timingObj: Record<string, unknown> | null = null
  if (rawTimingJson.value) {
    try {
      timingObj = JSON.parse(rawTimingJson.value) as Record<string, unknown>
    } catch {
      // 忽略
    }
  }

  const payload: DeviceLedgerSavePayload = {
    deviceId: trimmedId,
    name: trimmedName,
    deviceType: deviceType.value,
    deviceProfile: deviceProfile.value,
    protocol: protocol.value,
    connectionProfile,
    bindingProfile: bindingObj,
    timingProfile: timingObj,
    enabled: enabled.value,
    criticality: criticality.value,
  }

  emit('save', { payload, reason: trimmedReason })
}
</script>

<template>
  <div v-if="open" class="dialog-mask" role="dialog" aria-modal="true" aria-labelledby="dialog-title">
    <div class="dialog-container">
      <header class="dialog-header">
        <h2 id="dialog-title">{{ isEdit ? '编辑设备配置草稿' : '新建设备台账' }}</h2>
        <button class="dialog-close" type="button" @click="$emit('close')">×</button>
      </header>

      <div class="dialog-body">
        <article v-if="validationError || error" class="card form-error" role="alert">
          {{ validationError || error }}
        </article>

        <section class="form-grid">
          <div class="form-item">
            <label for="deviceId">设备编号 <span class="required">*</span></label>
            <input
              id="deviceId"
              v-model="deviceId"
              class="dps-input"
              :disabled="isEdit"
              placeholder="例如 ROBOT-01"
            />
          </div>

          <div class="form-item">
            <label for="name">设备名称 <span class="required">*</span></label>
            <input id="name" v-model="name" class="dps-input" placeholder="例如 1号码垛机器人" />
          </div>

          <div class="form-item">
            <label for="deviceType">设备分类 <span class="required">*</span></label>
            <select id="deviceType" v-model="deviceType" class="dps-select">
              <option value="Robot">码垛机器人</option>
              <option value="Conveyor">输送线系统</option>
              <option value="Camera">工业条码相机</option>
              <option value="BarcodeScanner">条码扫码器</option>
              <option value="Scale">在线称重机</option>
              <option value="Plc">PLC控制器</option>
            </select>
          </div>

          <div class="form-item">
            <label for="deviceProfile">描述模板 <span class="required">*</span></label>
            <select id="deviceProfile" v-model="deviceProfile" class="dps-select" @change="onProfileChange">
              <option v-for="prof in profiles" :key="prof.profileId" :value="prof.profileId">
                {{ prof.displayName }}
              </option>
            </select>
          </div>

          <div class="form-item">
            <label for="protocol">通信协议 <span class="required">*</span></label>
            <select id="protocol" v-model="protocol" class="dps-select">
              <option v-for="p in availableProtocols" :key="p" :value="p">
                {{ formatProtocolName(p) }}
              </option>
            </select>
          </div>

          <div class="form-item">
            <label for="criticality">关键度等级</label>
            <select id="criticality" v-model="criticality" class="dps-select">
              <option value="Normal">普通设备</option>
              <option value="Critical">关键核心设备</option>
            </select>
          </div>

          <div v-if="protocol === 'ModbusTcp'" class="form-item form-item--full modbus-tbc-warning">
            <div class="warning-banner">
              ⚠️ 现场点表未签署（BLOCKED_TBC）：物理 Modbus 设备在生产环境下将严格阻断激活，仅允许模拟器联调。
            </div>
          </div>

          <div class="form-item form-item--full">
            <fieldset class="connection-fieldset">
              <legend>通信连接参数</legend>
              <div class="connection-grid">
                <div class="form-item">
                  <label for="host">主机 IP / 域名 <span class="required">*</span></label>
                  <input
                    id="host"
                    v-model="host"
                    class="dps-input"
                    placeholder="192.168.1.10"
                    @blur="syncOpcUaEndpoint"
                  />
                </div>
                <div class="form-item">
                  <label for="port">端口号 <span class="required">*</span></label>
                  <input
                    id="port"
                    v-model.number="port"
                    type="number"
                    class="dps-input"
                    @blur="syncOpcUaEndpoint"
                  />
                </div>
                <div v-if="protocol === 'OpcUa'" class="form-item form-item--full">
                  <label for="endpointUrl">OPC UA 终结点 URI</label>
                  <div class="endpoint-input-row">
                    <input
                      id="endpointUrl"
                      v-model="endpointUrl"
                      class="dps-input"
                      placeholder="opc.tcp://192.168.1.10:4840/"
                    />
                    <IndustrialButton type="button" @click="syncOpcUaEndpoint">自动对齐</IndustrialButton>
                  </div>
                  <small class="form-tip">终结点的主机与端口必须与上方配置完全保持一致。</small>
                </div>
              </div>
            </fieldset>
          </div>

          <div class="form-item">
            <label class="checkbox-label">
              <input v-model="enabled" type="checkbox" />
              <span>启用此设备连接</span>
            </label>
          </div>

          <div class="form-item form-item--full">
            <label for="reason">变更原因说明 <span class="required">*</span></label>
            <input
              id="reason"
              v-model="reason"
              class="dps-input"
              placeholder="请说明本次修改原因（用于安全审计）"
            />
          </div>
        </section>
      </div>

      <footer class="dialog-footer">
        <IndustrialButton type="button" @click="$emit('close')">取消</IndustrialButton>
        <IndustrialButton tone="primary" :busy="saving" type="button" @click="handleSave">
          保存草稿
        </IndustrialButton>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.dialog-mask {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(0 0 0 / 65%);
}

.dialog-container {
  width: min(720px, 94vw);
  max-height: 90vh;
  display: flex;
  flex-direction: column;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  overflow: hidden;
}

.dialog-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 18px;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.dialog-header h2 {
  margin: 0;
  font-size: 16px;
}

.dialog-close {
  background: transparent;
  border: none;
  font-size: 20px;
  cursor: pointer;
  color: var(--dps-muted);
}

.dialog-body {
  padding: 18px;
  overflow-y: auto;
}

.dialog-footer {
  display: flex;
  justify-content: flex-end;
  gap: 12px;
  padding: 12px 18px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.form-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 14px;
}

.form-item {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.form-item--full {
  grid-column: 1 / -1;
}

.required {
  color: var(--dps-danger);
}

.dps-input,
.dps-select {
  height: 34px;
  padding: 0 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  font: inherit;
}

.dps-input:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.connection-fieldset {
  margin: 4px 0;
  padding: 12px;
  border: 1px dashed var(--dps-border-strong);
  border-radius: 4px;
}

.connection-fieldset legend {
  padding: 0 6px;
  font-size: 13px;
  font-weight: bold;
}

.connection-grid {
  display: grid;
  grid-template-columns: 2fr 1fr;
  gap: 12px;
}

.endpoint-input-row {
  display: flex;
  gap: 8px;
}

.endpoint-input-row .dps-input {
  flex: 1;
}

.form-tip {
  font-size: 11px;
  color: var(--dps-muted);
}

.checkbox-label {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-top: 24px;
  cursor: pointer;
}

.form-error {
  margin-bottom: 14px;
  padding: 8px 12px;
  background: rgb(239 68 68 / 10%);
  border-left: 3px solid var(--dps-danger);
  color: var(--dps-danger);
  font-size: 13px;
}

.warning-banner {
  padding: 8px 12px;
  background: rgb(245 158 11 / 12%);
  border-left: 3px solid #f59e0b;
  color: #b45309;
  font-size: 13px;
  border-radius: 2px;
}
</style>
