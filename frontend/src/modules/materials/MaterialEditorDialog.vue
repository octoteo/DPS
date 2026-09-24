<script setup lang="ts">
import { computed, reactive, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { Material, MaterialSavePayload } from '@/contracts/domain'

const props = defineProps<{ open: boolean; material: Material | null; busy: boolean; error: string | null }>()
const emit = defineEmits<{ close: []; save: [payload: MaterialSavePayload] }>()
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
const isCodeImmutable = computed(() =>
  Boolean(props.material && (props.material.status === 'Active' || props.material.status === 'Inactive')),
)
const isDimensionsLocked = computed(() => Boolean(props.material && props.material.status === 'Inactive'))
const canRollbackToDraft = computed(() => !props.material || props.material.status === 'NeedsMapping')

const validation = computed(() => {
  if (!form.code.trim()) return '物料编码不能为空。'
  if (!form.name.trim()) return '物料名称不能为空。'
  if (!form.unitOfMeasure.trim()) return '计量单位不能为空。'
  if (packaging.value) {
    if (form.status !== 'NeedsMapping') {
      if ([form.lengthMm, form.widthMm, form.heightMm].some((value) => value === null || value <= 0)) {
        return '在役或停用 Packaging 必须维护完整正数 Length / Width / Height。'
      }
    } else {
      if ([form.lengthMm, form.widthMm, form.heightMm].some((value) => value !== null && value <= 0)) {
        return 'Packaging 尺寸若录入必须为正数。'
      }
    }
  }
  return null
})

function submit(): void {
  if (validation.value || props.busy) return
  emit('save', {
    materialId: form.materialId,
    code: form.code.trim(),
    name: form.name.trim(),
    spec: form.spec ? form.spec.trim() : null,
    kind: form.kind,
    status: form.status,
    lengthMm: form.lengthMm,
    widthMm: form.widthMm,
    heightMm: form.heightMm,
    unitOfMeasure: form.unitOfMeasure.trim(),
    barcode: form.barcode?.trim() || null,
    gtin: form.gtin?.trim() || null,
    tareWeightKg: form.kind === 'Packaging' ? form.tareWeightKg : null,
    enabledForPalletizing: form.enabledForPalletizing,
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
  }
}
</script>

<template>
  <div v-if="open" class="dialog-backdrop" role="presentation" @click.self="emit('close')">
    <section class="material-editor" role="dialog" aria-modal="true" aria-label="Material Editor">
      <header>
        <div>
          <strong>{{ material ? '编辑物料' : '新建物料' }}</strong
          ><small>Server Versioned Master Data</small>
        </div>
        <StatusTag tone="info" :label="material ? `Version ${String(material.version)}` : 'Create'" />
      </header>
      <div class="editor-body">
        <label
          ><span>物料编码</span
          ><input
            v-model="form.code"
            maxlength="64"
            autocomplete="off"
            :disabled="isCodeImmutable"
            :title="isCodeImmutable ? '在役或停用物料编码不可修改' : undefined"
        /></label>
        <label><span>物料名称</span><input v-model="form.name" maxlength="128" autocomplete="off" /></label>
        <label
          ><span>规格型号</span
          ><input v-model="form.spec" maxlength="128" autocomplete="off" placeholder="选填，如 500ml*24"
        /></label>
        <label
          ><span>业务类型</span
          ><select v-model="form.kind" :disabled="isEditing">
            <option value="FinishedGoods">FinishedGoods</option>
            <option value="Packaging">Packaging</option>
          </select></label
        >
        <label
          ><span>状态</span
          ><select v-model="form.status">
            <option v-if="canRollbackToDraft" value="NeedsMapping">NeedsMapping</option>
            <option value="Active">Active</option>
            <option value="Inactive">Inactive</option>
          </select></label
        >
        <label><span>计量单位</span><input v-model="form.unitOfMeasure" maxlength="16" /></label>
        <label
          ><span>Barcode</span
          ><input v-model="form.barcode" maxlength="128" placeholder="不默认等于 MaterialCode"
        /></label>
        <label><span>GTIN</span><input v-model="form.gtin" maxlength="32" /></label>
        <div class="full geometry" :class="{ disabled: !packaging || isDimensionsLocked }">
          <span>Packaging Geometry · 唯一尺寸主数据源</span>
          <div>
            <NumericKeypadInput
              v-model="form.lengthMm"
              :min="0.001"
              :max="100000"
              :disabled="!packaging || isDimensionsLocked"
              unit="L mm"
            /><NumericKeypadInput
              v-model="form.widthMm"
              :min="0.001"
              :max="100000"
              :disabled="!packaging || isDimensionsLocked"
              unit="W mm"
            /><NumericKeypadInput
              v-model="form.heightMm"
              :min="0.001"
              :max="100000"
              :disabled="!packaging || isDimensionsLocked"
              unit="H mm"
            />
          </div>
          <small v-if="!packaging">FinishedGoods 不允许维护包装尺寸。</small>
          <small v-else-if="isDimensionsLocked">停用物料尺寸已锁定，重新启用为在役前不可修改尺寸。</small>
        </div>
        <label v-if="packaging"
          ><span>空包装自重</span
          ><NumericKeypadInput v-model="form.tareWeightKg" :min="0.001" :max="100000" unit="kg"
        /></label>
        <label class="full"
          ><span>备注</span><textarea v-model="form.notes" maxlength="512" rows="3" />
        </label>
        <div v-if="material" class="full capability-block">
          <StatusTag
            :tone="material.palletizingEligibility.eligible ? 'success' : 'danger'"
            :label="material.palletizingEligibility.eligible ? 'Eligible' : 'Ineligible'"
          /><span>{{
            material.palletizingEligibility.disabledReason ??
            `Validated by Capability revision ${String(material.palletizingEligibility.capabilityRevision)}`
          }}</span>
        </div>
        <div v-else class="full capability-block">
          <StatusTag tone="neutral" label="Server Validation Required" /><span
            >提交后由 Server 使用当前 Active Operational Profile 验证；HMI 不自行决定资格。</span
          >
        </div>
        <p v-if="validation" class="editor-error" role="alert">{{ validation }}</p>
        <p v-if="error" class="editor-error" role="alert">{{ error }}</p>
      </div>
      <footer>
        <IndustrialButton @click="emit('close')">取消</IndustrialButton
        ><IndustrialButton
          variant="primary"
          :busy="busy"
          :disabled="Boolean(validation)"
          :disabled-reason="validation"
          @click="submit"
          >提交 Command</IndustrialButton
        >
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

.capability-block {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px;
  border-left: 3px solid var(--dps-warning);
  background: var(--dps-surface-2);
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
