<script setup lang="ts">
import { computed, reactive, watch } from 'vue'
import DictSelect from '@/components/DictSelect.vue'
import DictTag from '@/components/DictTag.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { Material, MaterialSavePayload, MaterialStatus } from '@/contracts/domain'

const props = defineProps<{
  open: boolean
  material: Material | null
  busy: boolean
  error: string | null
}>()

const emit = defineEmits<{
  close: []
  save: [payload: MaterialSavePayload]
  deactivate: [material: Material]
}>()

const form = reactive<MaterialSavePayload>(empty())

watch(
  () => [props.open, props.material] as const,
  ([open, material]) => {
    if (!open) return
    Object.assign(form, material ? fromMaterial(material) : empty())
  },
  { immediate: true },
)

watch(
  () => form.kind,
  (kind) => {
    if (kind === 'FinishedGoods') {
      form.lengthMm = null
      form.widthMm = null
      form.heightMm = null
      form.tareWeightKg = null
    }
  },
)

const packaging = computed(() => form.kind === 'Packaging')
const isEditing = computed(() => Boolean(props.material))
const stage = computed<'Create' | 'NeedsMapping' | 'Active' | 'Inactive'>(() => {
  if (!props.material) return 'Create'
  return props.material.status
})

const isCodeImmutable = computed(() =>
  Boolean(props.material && (props.material.status === 'Active' || props.material.status === 'Inactive')),
)
const isDimensionsLocked = computed(() => Boolean(props.material && props.material.status === 'Inactive'))

// 基础非空校验
const baseValidation = computed(() => {
  if (!form.code.trim()) return '物料编码不能为空。'
  if (!form.name.trim()) return '物料名称不能为空。'
  if (!form.unitOfMeasure.trim()) return '计量单位不能为空。'
  if (packaging.value && form.tareWeightKg !== null) {
    if (form.tareWeightKg <= 0 || form.tareWeightKg > 100000) {
      return '空包装自重必须为正数（0..100000 kg）。'
    }
  }
  return null
})

// 草稿态校验：尺寸允许留空或部分录入，若录入必须为正数
const draftValidation = computed(() => {
  if (baseValidation.value) return baseValidation.value
  if (packaging.value) {
    if ([form.lengthMm, form.widthMm, form.heightMm].some((v) => v !== null && v <= 0)) {
      return '包装尺寸若录入必须为正数。'
    }
  }
  return null
})

// 在役/启用态校验：必须具备完整正数长宽高
const activeValidation = computed(() => {
  if (baseValidation.value) return baseValidation.value
  if (packaging.value) {
    if ([form.lengthMm, form.widthMm, form.heightMm].some((v) => v === null || v <= 0)) {
      return '在役包装物料必须维护完整正数长宽高。'
    }
  }
  return null
})

// 停用态保存校验
const inactiveValidation = computed(() => {
  return baseValidation.value
})

function submit(targetStatus: MaterialStatus): void {
  if (props.busy) return
  const validationError =
    targetStatus === 'NeedsMapping'
      ? draftValidation.value
      : targetStatus === 'Active'
        ? activeValidation.value
        : inactiveValidation.value
  if (validationError) return

  emit('save', {
    materialId: form.materialId,
    code: form.code.trim(),
    name: form.name.trim(),
    spec: form.spec ? form.spec.trim() : null,
    kind: form.kind,
    status: targetStatus,
    lengthMm: form.lengthMm,
    widthMm: form.widthMm,
    heightMm: form.heightMm,
    unitOfMeasure: form.unitOfMeasure.trim(),
    barcode: form.barcode?.trim() || null,
    gtin: form.gtin?.trim() || null,
    tareWeightKg: form.kind === 'Packaging' ? form.tareWeightKg : null,
    enabledForPalletizing: form.enabledForPalletizing,
    labelFace: form.kind === 'Packaging' ? (form.labelFace ?? 'Right') : null,
    notes: form.notes?.trim() || null,
  })
}

function empty(): MaterialSavePayload {
  return {
    materialId: null,
    code: '',
    name: '',
    spec: null,
    kind: 'FinishedGoods',
    status: 'NeedsMapping',
    lengthMm: null,
    widthMm: null,
    heightMm: null,
    unitOfMeasure: 'piece',
    barcode: null,
    gtin: null,
    tareWeightKg: null,
    enabledForPalletizing: false,
    notes: null,
    labelFace: 'Right',
  }
}

function fromMaterial(material: Material): MaterialSavePayload {
  return {
    materialId: material.id,
    code: material.code,
    name: material.name,
    spec: material.spec ?? null,
    kind: material.kind,
    status: material.status,
    lengthMm: material.dimensionsMm?.length ?? material.lengthMm ?? null,
    widthMm: material.dimensionsMm?.width ?? material.widthMm ?? null,
    heightMm: material.dimensionsMm?.height ?? material.heightMm ?? null,
    unitOfMeasure: material.unitOfMeasure,
    barcode: material.barcode,
    gtin: material.gtin,
    tareWeightKg: material.tareWeightKg,
    enabledForPalletizing: material.enabledForPalletizing,
    notes: material.notes,
    labelFace: material.labelFace ?? 'Right',
  }
}
</script>

<template>
  <div v-if="open" class="dialog-backdrop" role="presentation" @click.self="emit('close')">
    <section class="material-editor" role="dialog" aria-modal="true" aria-label="Material Editor">
      <header>
        <div>
          <strong>{{
            material
              ? stage === 'Active'
                ? '编辑物料 (在役)'
                : stage === 'Inactive'
                  ? '编辑物料 (已停用)'
                  : '编辑物料 (草稿)'
              : '新建物料'
          }}</strong>
          <small>主数据维护 · 四阶段生命周期受控</small>
        </div>
        <DictTag v-if="material" type-code="MaterialStatus" :value="material.status" />
        <StatusTag v-else tone="info" label="新建草稿" />
      </header>
      <div class="editor-body">
        <label>
          <span>物料编码</span>
          <input
            v-model="form.code"
            maxlength="64"
            autocomplete="off"
            :disabled="isCodeImmutable"
            :title="isCodeImmutable ? '在役或停用物料编码不可修改' : undefined"
          />
        </label>
        <label>
          <span>物料名称</span>
          <input v-model="form.name" maxlength="128" autocomplete="off" />
        </label>
        <label>
          <span>规格型号</span>
          <input v-model="form.spec" maxlength="128" autocomplete="off" placeholder="选填，如 500ml*24" />
        </label>
        <label>
          <span>物料类型</span>
          <DictSelect
            v-model="form.kind"
            type-code="MaterialKind"
            :disabled="isEditing"
            placeholder="请选择物料类型"
          />
        </label>
        <label>
          <span>计量单位</span>
          <DictSelect v-model="form.unitOfMeasure" type-code="UnitOfMeasure" placeholder="请选择计量单位" />
        </label>
        <div class="full geometry" :class="{ disabled: !packaging || isDimensionsLocked }">
          <span>包装尺寸规格 · 唯一几何尺寸数据源</span>
          <div>
            <NumericKeypadInput
              v-model="form.lengthMm"
              :min="0.001"
              :max="100000"
              :disabled="!packaging || isDimensionsLocked"
              unit="长 (mm)"
            /><NumericKeypadInput
              v-model="form.widthMm"
              :min="0.001"
              :max="100000"
              :disabled="!packaging || isDimensionsLocked"
              unit="宽 (mm)"
            /><NumericKeypadInput
              v-model="form.heightMm"
              :min="0.001"
              :max="100000"
              :disabled="!packaging || isDimensionsLocked"
              unit="高 (mm)"
            />
          </div>
          <small v-if="!packaging">成品物料不允许维护包装尺寸。</small>
          <small v-else-if="isDimensionsLocked">停用物料尺寸已锁定，重新启用为在役前不可修改尺寸。</small>
          <small v-else-if="stage === 'NeedsMapping' || stage === 'Create'"
            >草稿态允许留空或部分录入尺寸；发布启用前必须补齐完整正数长宽高。</small
          >
        </div>
        <label v-if="packaging">
          <span>空包装自重</span>
          <NumericKeypadInput v-model="form.tareWeightKg" :min="0.001" :max="100000" unit="千克 (kg)" />
        </label>
        <label v-if="packaging">
          <span>出厂物理贴标面 · 流水线唯一基准</span>
          <DictSelect
            v-model="form.labelFace"
            type-code="LabelFace"
            placeholder="请选择贴标面（默认右侧面）"
          />
          <small>自动化流水线同一批次纸箱物理贴标面唯一固定，配方自动继承并统一方向。</small>
        </label>
        <label class="full">
          <span>备注</span>
          <textarea v-model="form.notes" maxlength="512" rows="3" />
        </label>

        <p
          v-if="draftValidation && (stage === 'Create' || stage === 'NeedsMapping')"
          class="editor-error"
          role="alert"
        >
          {{ draftValidation }}
        </p>
        <p v-else-if="activeValidation && stage === 'Active'" class="editor-error" role="alert">
          {{ activeValidation }}
        </p>
        <p v-else-if="error" class="editor-error" role="alert">{{ error }}</p>
      </div>
      <footer>
        <IndustrialButton @click="emit('close')">取消</IndustrialButton>

        <!-- 1. 新建模式 -->
        <template v-if="stage === 'Create'">
          <IndustrialButton
            :busy="busy"
            :disabled="Boolean(draftValidation)"
            :disabled-reason="draftValidation"
            @click="submit('NeedsMapping')"
          >
            保存草稿
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            :busy="busy"
            :disabled="Boolean(activeValidation)"
            :disabled-reason="activeValidation"
            @click="submit('Active')"
          >
            保存并启用
          </IndustrialButton>
        </template>

        <!-- 2. 待配置/草稿模式 -->
        <template v-else-if="stage === 'NeedsMapping'">
          <IndustrialButton
            :busy="busy"
            :disabled="Boolean(draftValidation)"
            :disabled-reason="draftValidation"
            @click="submit('NeedsMapping')"
          >
            保存草稿
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            :busy="busy"
            :disabled="Boolean(activeValidation)"
            :disabled-reason="activeValidation"
            @click="submit('Active')"
          >
            发布启用
          </IndustrialButton>
        </template>

        <!-- 3. 在役模式 -->
        <template v-else-if="stage === 'Active'">
          <IndustrialButton variant="danger" :busy="busy" @click="emit('deactivate', props.material!)">
            停用物料
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            :busy="busy"
            :disabled="Boolean(activeValidation)"
            :disabled-reason="activeValidation"
            @click="submit('Active')"
          >
            保存修改
          </IndustrialButton>
        </template>

        <!-- 4. 停用模式 -->
        <template v-else-if="stage === 'Inactive'">
          <IndustrialButton
            :busy="busy"
            :disabled="Boolean(inactiveValidation)"
            :disabled-reason="inactiveValidation"
            @click="submit('Inactive')"
          >
            保存修改
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            :busy="busy"
            :disabled="Boolean(activeValidation)"
            :disabled-reason="activeValidation"
            @click="submit('Active')"
          >
            重新启用
          </IndustrialButton>
        </template>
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

.material-editor {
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

label {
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

.geometry.disabled {
  opacity: 0.55;
  pointer-events: none;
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
