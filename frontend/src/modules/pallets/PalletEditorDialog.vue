<script setup lang="ts">
import { computed, reactive, watch } from 'vue'
import DictSelect from '@/components/DictSelect.vue'
import DictTag from '@/components/DictTag.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { Pallet, PalletSavePayload } from '@/contracts/domain'

const props = defineProps<{
  open: boolean
  pallet: Pallet | null
  busy: boolean
  error: string | null
}>()

const emit = defineEmits<{
  close: []
  save: [payload: PalletSavePayload, reason: string]
}>()

const CODE_REGEX = /^[A-Za-z0-9_-]{1,32}$/

const form = reactive<PalletSavePayload>(empty())

watch(
  () => [props.open, props.pallet] as const,
  ([open, pallet]) => {
    if (!open) return
    Object.assign(form, pallet ? fromPallet(pallet) : empty())
  },
  { immediate: true },
)

const isEditing = computed(() => Boolean(props.pallet))

/**
 * 校验表单输入：
 * - 停用态（Inactive）允许尺寸与最大载重留空，但若录入尺寸则长宽高必须同时为正数
 * - 启用态（Active）强制要求长、宽、高与最大载重全部为有效正数
 */
const validationError = computed<string | null>(() => {
  const code = form.code.trim()
  if (!code) return '托盘编码不能为空。'
  if (!CODE_REGEX.test(code)) {
    return '托盘编码仅允许字母、数字、下划线或连字符，长度不超过 32 位。'
  }
  if (!form.name.trim()) return '托盘名称不能为空。'
  if (!form.area.trim()) return '请选择所属区域。'

  const dims = [form.lengthMm, form.widthMm, form.heightMm]
  const anyDimNull = dims.some((v) => v === null)
  const allDimNull = dims.every((v) => v === null)

  if (!allDimNull && anyDimNull) {
    return '托盘长、宽、高尺寸必须同时录入或同时留空。'
  }

  if (form.lengthMm !== null && (form.lengthMm < 100 || form.lengthMm > 5000)) {
    return '托盘长度必须在 100～5000 毫米之间。'
  }
  if (form.widthMm !== null && (form.widthMm < 100 || form.widthMm > 5000)) {
    return '托盘宽度必须在 100～5000 毫米之间。'
  }
  if (form.heightMm !== null && (form.heightMm < 10 || form.heightMm > 1000)) {
    return '托盘高度必须在 10～1000 毫米之间。'
  }
  if (form.maxStackHeightMm !== null && (form.maxStackHeightMm < 500 || form.maxStackHeightMm > 5000)) {
    return '码垛限高必须在 500～5000 毫米之间。'
  }
  if (form.maxLoadKg !== null && (form.maxLoadKg < 1 || form.maxLoadKg > 10000)) {
    return '托盘最大载重必须在 1～10000 千克之间。'
  }

  if (form.status === 'Active') {
    if (anyDimNull) {
      return '启用托盘前必须补齐完整的正数长、宽、高尺寸。'
    }
    // 码垛限高与尺寸/载重同等重要：启用态必须齐备，否则配方编译将 fail-closed。
    if (form.maxStackHeightMm === null || form.maxStackHeightMm <= 0) {
      return '启用托盘前必须补齐正数码垛限高。'
    }
    if (form.maxLoadKg === null || form.maxLoadKg <= 0) {
      return '启用托盘前必须补齐正数最大载重。'
    }
  }

  return null
})

function resolveAuditReason(): string {
  if (!props.pallet) {
    return form.status === 'Active' ? '新建并启用托盘' : '新建托盘'
  }
  if (props.pallet.status !== form.status) {
    return form.status === 'Active' ? '修改并启用托盘' : '修改并停用托盘'
  }
  return '修改托盘基础资料'
}

function submit(): void {
  if (props.busy || validationError.value) return
  emit(
    'save',
    {
      palletId: form.palletId,
      code: form.code.trim().toUpperCase(),
      name: form.name.trim(),
      area: form.area.trim().toUpperCase(),
      status: form.status,
      lengthMm: form.lengthMm,
      widthMm: form.widthMm,
      heightMm: form.heightMm,
      maxStackHeightMm: form.maxStackHeightMm,
      maxLoadKg: form.maxLoadKg,
      notes: form.notes?.trim() || null,
    },
    resolveAuditReason(),
  )
}

function empty(): PalletSavePayload {
  return {
    palletId: null,
    code: '',
    name: '',
    area: 'A',
    status: 'Inactive',
    lengthMm: null,
    widthMm: null,
    heightMm: null,
    maxStackHeightMm: null,
    maxLoadKg: null,
    notes: null,
  }
}

function fromPallet(pallet: Pallet): PalletSavePayload {
  return {
    palletId: pallet.id,
    code: pallet.code,
    name: pallet.name,
    area: pallet.area,
    status: pallet.status,
    lengthMm: pallet.lengthMm,
    widthMm: pallet.widthMm,
    heightMm: pallet.heightMm,
    maxStackHeightMm: pallet.maxStackHeightMm,
    maxLoadKg: pallet.maxLoadKg,
    notes: pallet.notes,
  }
}
</script>

<template>
  <div v-if="open" class="dialog-backdrop" role="presentation" @click.self="emit('close')">
    <section class="pallet-editor" role="dialog" aria-modal="true" aria-label="托盘资料编辑">
      <header>
        <div>
          <strong>{{ pallet ? '编辑托盘资料' : '新建托盘资料' }}</strong>
          <small>托盘基础资料维护 · 启用前须补齐完整尺寸与最大载重</small>
        </div>
        <DictTag v-if="pallet" type-code="PalletStatus" :value="pallet.status" />
        <StatusTag v-else tone="info" label="新建资料" />
      </header>

      <div class="editor-body">
        <label>
          <span>托盘编码</span>
          <input
            v-model="form.code"
            name="pallet-code"
            maxlength="32"
            autocomplete="off"
            placeholder="例如 A01、B01"
            :disabled="isEditing"
            :title="isEditing ? '托盘编码创建后不可修改' : undefined"
          />
        </label>

        <label>
          <span>托盘名称</span>
          <input
            v-model="form.name"
            name="pallet-name"
            maxlength="64"
            autocomplete="off"
            placeholder="例如 A区01号托盘"
          />
        </label>

        <label>
          <span>所属区域</span>
          <DictSelect v-model="form.area" type-code="PalletArea" placeholder="请选择所属区域" />
        </label>

        <label>
          <span>状态</span>
          <DictSelect v-model="form.status" type-code="PalletStatus" placeholder="请选择状态" />
        </label>

        <div class="full geometry">
          <span>托盘尺寸规格（长 × 宽 × 高）</span>
          <div>
            <NumericKeypadInput
              v-model="form.lengthMm"
              :min="100"
              :max="5000"
              unit="长 (毫米)"
              placeholder="100～5000"
            />
            <NumericKeypadInput
              v-model="form.widthMm"
              :min="100"
              :max="5000"
              unit="宽 (毫米)"
              placeholder="100～5000"
            />
            <NumericKeypadInput
              v-model="form.heightMm"
              :min="10"
              :max="1000"
              unit="高 (毫米)"
              placeholder="10～1000"
            />
          </div>
          <small>停用状态下允许留空待现场补齐；启用状态下必须录入完整正数长、宽、高。</small>
        </div>

        <div class="field-block full">
          <span>码垛限高</span>
          <NumericKeypadInput
            v-model="form.maxStackHeightMm"
            :min="500"
            :max="5000"
            unit="毫米 (mm)"
            placeholder="500～5000"
          />
          <small>托盘与全部箱体的总高上限，用于配方编译校验；与上方「高」（托盘本体厚度）语义不同。</small>
        </div>

        <div class="field-block full">
          <span>最大载重</span>
          <NumericKeypadInput
            v-model="form.maxLoadKg"
            :min="1"
            :max="10000"
            unit="千克 (kg)"
            placeholder="1～10000"
          />
        </div>

        <label class="full">
          <span>备注</span>
          <textarea
            v-model="form.notes"
            name="pallet-notes"
            maxlength="512"
            rows="3"
            placeholder="选填，记录现场托盘材质或补充说明"
          />
        </label>

        <p v-if="validationError" class="editor-error" role="alert">
          {{ validationError }}
        </p>
        <p v-else-if="error" class="editor-error" role="alert">{{ error }}</p>
      </div>

      <footer>
        <IndustrialButton @click="emit('close')">取消</IndustrialButton>
        <IndustrialButton
          variant="primary"
          :busy="busy"
          :disabled="Boolean(validationError)"
          :disabled-reason="validationError"
          @click="submit"
        >
          保存托盘资料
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
  background: rgb(20 17 13 / 52%);
}

.pallet-editor {
  width: min(820px, calc(100vw - 28px));
  max-height: calc(100vh - 28px);
  overflow: auto;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 7px;
  box-shadow: var(--dps-shadow);
}

header,
footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 13px 15px;
  border-bottom: 1px solid var(--dps-border);
}

header strong,
header small {
  display: block;
}

header small {
  margin-top: 3px;
  color: var(--dps-muted);
}

.editor-body {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
  padding: 15px;
}

label,
.field-block {
  display: grid;
  gap: 5px;
}

input,
select,
textarea {
  width: 100%;
  min-height: 42px;
  padding: 8px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.full {
  grid-column: 1 / -1;
}

.geometry {
  padding: 11px;
  border: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.geometry > div {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  margin-top: 9px;
}

.geometry small {
  display: block;
  margin-top: 6px;
  color: var(--dps-muted);
}

.editor-error {
  grid-column: 1 / -1;
  margin: 0;
  padding: 9px;
  color: var(--dps-danger);
  border: 1px solid currentcolor;
}

footer {
  justify-content: flex-end;
  border-top: 1px solid var(--dps-border);
  border-bottom: 0;
  background: var(--dps-surface-2);
}

@media (width <= 760px) {
  .editor-body {
    grid-template-columns: 1fr;
  }

  .full {
    grid-column: auto;
  }
}
</style>
