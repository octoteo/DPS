<script setup lang="ts">
import { computed, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
import type {
  AutoLayoutCandidate,
  Material,
  RecipeLifecycle,
  RecipePublication,
  RecipeSaveDraftPayload,
  RecipeVersion,
} from '@/contracts/domain'
import type { CommandGateDecision } from '@/security/command-gates'

const props = defineProps<{
  form: RecipeSaveDraftPayload
  detail: RecipeVersion | null
  editable: boolean
  submitting: boolean
  dirty: boolean
  finishedMaterials: Material[]
  packagingMaterials: Material[]
  activePatternKey: string
  selectedPlacementId: string | null
  totalBoxes: number
  currentEvaluation: RecipePublication | null
  validationIssues: Array<{ code: string; path: string; severity: string; message: string }>
  layoutCandidates: AutoLayoutCandidate[]
  draftGate: CommandGateDecision
  revisionGate: CommandGateDecision
}>()

const emit = defineEmits<{
  'update:selectedPlacementId': [id: string | null]
  'set-rule-kind': [kind: 'SinglePatternRepeat' | 'Alternating']
  'update-field': [field: 'code' | 'name' | 'finishedMaterialId' | 'packagingMaterialId', value: string]
  'update-layer-count': [value: number]
  'update-nominal-weight': [value: number | null]
  'update-placement': [
    placementId: string,
    patch: { xMm?: number; yMm?: number; rotation?: string; labelFace?: string },
  ]
  'move-box': [placementId: string, offset: -1 | 1]
  'remove-box': [placementId: string]
  'apply-candidate': [candidate: AutoLayoutCandidate]
  'save-as': [lifecycle: RecipeLifecycle]
  'create-revision': [reason: string]
}>()

const activePattern = computed(() => props.form.patterns.find((p) => p.key === props.activePatternKey))
const revisionReason = ref('')

function handleCreateRevision(): void {
  if (!revisionReason.value.trim()) return
  emit('create-revision', revisionReason.value.trim())
  revisionReason.value = ''
}
</script>

<template>
  <aside class="recipe-inspector">
    <div class="panel-title">Definition / Validation</div>
    <div class="form-grid">
      <label
        >Recipe Code<input
          :value="form.code"
          :disabled="!editable"
          maxlength="64"
          @input="emit('update-field', 'code', ($event.target as HTMLInputElement).value)"
      /></label>
      <label
        >Name<input
          :value="form.name"
          :disabled="!editable"
          maxlength="128"
          @input="emit('update-field', 'name', ($event.target as HTMLInputElement).value)"
      /></label>
      <label
        >Finished Material<select
          :value="form.finishedMaterialId"
          :disabled="!editable"
          @change="emit('update-field', 'finishedMaterialId', ($event.target as HTMLSelectElement).value)"
        >
          <option value="" disabled>请选择</option>
          <option v-for="material in finishedMaterials" :key="material.id" :value="material.id">
            {{ material.code }} · {{ material.name }}
          </option>
        </select></label
      >
      <label
        >Packaging Material<select
          :value="form.packagingMaterialId"
          :disabled="!editable"
          @change="emit('update-field', 'packagingMaterialId', ($event.target as HTMLSelectElement).value)"
        >
          <option value="" disabled>请选择 Eligible Packaging</option>
          <option v-for="material in packagingMaterials" :key="material.id" :value="material.id">
            {{ material.code }} · {{ material.name }}
          </option>
        </select></label
      >
      <label
        >层数<NumericKeypadInput
          :model-value="form.layerRule.layerCount"
          :disabled="!editable"
          :min="1"
          :max="100"
          unit="层"
          @update:model-value="emit('update-layer-count', $event ?? 1)"
      /></label>
      <label
        >Layer Rule<select
          :value="form.layerRule.kind"
          aria-label="Layer Rule"
          :disabled="!editable"
          @change="
            emit(
              'set-rule-kind',
              ($event.target as HTMLSelectElement).value as 'SinglePatternRepeat' | 'Alternating',
            )
          "
        >
          <option value="SinglePatternRepeat">SinglePatternRepeat</option>
          <option value="Alternating">Alternating</option>
        </select></label
      >
      <label
        >标称单重 kg<NumericKeypadInput
          :model-value="form.nominalPackedUnitWeightKg"
          :disabled="!editable"
          :min="0.001"
          :max="10000"
          unit="kg"
          @update:model-value="emit('update-nominal-weight', $event)"
      /></label>
    </div>
    <dl class="facts">
      <dt>Lifecycle</dt>
      <dd>{{ detail?.lifecycle ?? 'New' }}</dd>
      <dt>Revision / Version</dt>
      <dd>r{{ detail?.revision ?? '—' }} / v{{ detail?.version ?? '—' }}</dd>
      <dt>每层 / 总箱数</dt>
      <dd>{{ activePattern?.placements.length ?? 0 }} / {{ totalBoxes }}</dd>
      <dt>Production Eligibility</dt>
      <dd>
        {{
          dirty
            ? 'PendingServerValidation'
            : (currentEvaluation?.productionEligibility.status ?? 'NotEvaluated')
        }}
      </dd>
      <dt>Content Hash</dt>
      <dd class="mono hash">{{ detail?.publication?.contentHash ?? 'Unpublished' }}</dd>
    </dl>
    <div class="placement-list">
      <div
        v-for="box in activePattern?.placements ?? []"
        :key="box.placementId"
        :class="{ selected: selectedPlacementId === box.placementId }"
        @click="emit('update:selectedPlacementId', box.placementId)"
      >
        <span class="mono">#{{ box.sequence }}</span>
        <label
          >X<input
            :value="box.xMm"
            :disabled="!editable"
            type="number"
            min="0"
            step="0.1"
            @input="
              emit('update-placement', box.placementId, {
                xMm: Number(($event.target as HTMLInputElement).value),
              })
            "
        /></label>
        <label
          >Y<input
            :value="box.yMm"
            :disabled="!editable"
            type="number"
            min="0"
            step="0.1"
            @input="
              emit('update-placement', box.placementId, {
                yMm: Number(($event.target as HTMLInputElement).value),
              })
            "
        /></label>
        <select
          :value="box.rotation"
          :disabled="!editable"
          aria-label="纸箱旋转"
          @change="
            emit('update-placement', box.placementId, {
              rotation: ($event.target as HTMLSelectElement).value,
            })
          "
        >
          <option value="Deg0">0°</option>
          <option value="Deg90">90°</option>
          <option value="Deg180">180°</option>
          <option value="Deg270">270°</option>
        </select>
        <input
          :value="box.labelFace"
          :disabled="!editable"
          maxlength="32"
          aria-label="Label Face"
          @input="
            emit('update-placement', box.placementId, {
              labelFace: ($event.target as HTMLInputElement).value,
            })
          "
        />
        <button
          type="button"
          :disabled="!editable || box.sequence === 1"
          @click="emit('move-box', box.placementId, -1)"
        >
          ↑
        </button>
        <button
          type="button"
          :disabled="!editable || box.sequence === (activePattern?.placements.length ?? 0)"
          @click="emit('move-box', box.placementId, 1)"
        >
          ↓
        </button>
        <button type="button" :disabled="!editable" @click="emit('remove-box', box.placementId)">删除</button>
      </div>
    </div>
    <div v-if="layoutCandidates.length" class="candidate-list" aria-label="确定性布局候选">
      <button
        v-for="candidate in layoutCandidates"
        :key="candidate.key"
        type="button"
        :disabled="!editable"
        @click="emit('apply-candidate', candidate)"
      >
        <b>{{ candidate.key }}</b
        ><span class="candidate-meta">{{ candidate.boxCount }} 箱/层</span>
      </button>
    </div>
    <p v-if="dirty" class="pending-validation">
      当前编辑内容尚未由 Server Validation；保存后才会更新几何、Capability 与 Production Eligibility。
    </p>
    <div v-if="validationIssues.length" class="validation-list">
      <p
        v-for="issue in validationIssues"
        :key="`${issue.code}-${issue.path}`"
        :class="issue.severity.toLowerCase()"
      >
        <b>{{ issue.code }} · {{ issue.severity }}</b
        ><span class="validation-message">{{ issue.message }}</span>
      </p>
    </div>
    <div class="editor-actions">
      <IndustrialButton
        :busy="submitting"
        :disabled="!editable || !draftGate.allowed"
        :disabled-reason="draftGate.disabledReason"
        @click="emit('save-as', 'Draft')"
        >保存 Draft</IndustrialButton
      >
      <IndustrialButton
        v-if="detail?.lifecycle === 'Draft'"
        :disabled="!draftGate.allowed"
        :disabled-reason="draftGate.disabledReason"
        @click="emit('save-as', 'ReviewReady')"
        >提交 Review</IndustrialButton
      >
      <IndustrialButton
        v-if="detail?.lifecycle === 'ReviewReady'"
        :disabled="!draftGate.allowed"
        :disabled-reason="draftGate.disabledReason"
        @click="emit('save-as', 'Approved')"
        >批准</IndustrialButton
      >
    </div>
    <div
      v-if="detail && ['Published', 'NeedsRevalidation', 'Disabled'].includes(detail.lifecycle)"
      class="revision-box"
    >
      <textarea
        v-model="revisionReason"
        rows="2"
        maxlength="240"
        placeholder="创建 Revision 的工程原因"
      />
      <IndustrialButton
        :disabled="!revisionGate.allowed || !revisionReason.trim()"
        :disabled-reason="revisionGate.disabledReason ?? '必须填写 Revision 原因。'"
        @click="handleCreateRevision"
        >创建 Revision</IndustrialButton
      >
    </div>
  </aside>
</template>

<style scoped>
.recipe-inspector {
  overflow: auto;
  background: var(--dps-surface);
}

.panel-title {
  min-height: 43px;
  display: flex;
  align-items: center;
  padding: 0 12px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
  font-weight: 750;
}

.form-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
  padding: 12px;
}

.form-grid label {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-muted);
}

.form-grid input,
.form-grid select {
  padding: 6px 8px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  font-size: 13px;
}

.facts {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 6px 12px;
  padding: 12px;
  border-top: 1px solid var(--dps-border);
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
  font-size: 12px;
}

.facts dt {
  color: var(--dps-muted);
}

.facts dd {
  margin: 0;
  font-weight: 600;
  text-align: right;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.hash {
  font-size: 11px;
  word-break: break-all;
}

.placement-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 12px;
  max-height: 220px;
  overflow-y: auto;
}

.placement-list > div {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  font-size: 12px;
}

.placement-list > div.selected {
  border-color: var(--dps-primary);
  background: #fff7df;
}

.placement-list label {
  display: flex;
  align-items: center;
  gap: 2px;
}

.placement-list input[type='number'] {
  width: 52px;
  padding: 2px 4px;
  border: 1px solid var(--dps-border);
  border-radius: 3px;
}

.placement-list select,
.placement-list input[type='text'] {
  padding: 2px 4px;
  border: 1px solid var(--dps-border);
  border-radius: 3px;
}

.placement-list button {
  padding: 2px 6px;
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  background: var(--dps-surface-2);
  cursor: pointer;
}

.candidate-list {
  display: flex;
  gap: 6px;
  padding: 8px 12px;
  overflow-x: auto;
  border-top: 1px solid var(--dps-border);
}

.candidate-list button {
  padding: 6px 10px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface-2);
  cursor: pointer;
  text-align: left;
}

.candidate-meta {
  display: block;
  font-size: 10px;
  color: var(--dps-muted);
}

.pending-validation {
  margin: 8px 12px;
  padding: 6px 8px;
  border-radius: 4px;
  background: #fef3c7;
  color: #92400e;
  font-size: 11px;
}

.validation-list {
  padding: 8px 12px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.validation-list p {
  margin: 0;
  padding: 6px 8px;
  border-radius: 4px;
  font-size: 11px;
}

.validation-list p.error {
  background: #fee2e2;
  color: #991b1b;
}

.validation-list p.warning {
  background: #fef3c7;
  color: #92400e;
}

.validation-message {
  margin-left: 6px;
}

.editor-actions {
  display: flex;
  gap: 8px;
  padding: 12px;
  border-top: 1px solid var(--dps-border);
}

.revision-box {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 12px;
  border-top: 1px solid var(--dps-border);
}

.revision-box textarea {
  padding: 6px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 12px;
  resize: vertical;
}
</style>
