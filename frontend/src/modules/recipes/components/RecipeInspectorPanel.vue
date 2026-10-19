<script setup lang="ts">
import { computed, ref } from 'vue'
import DictTag from '@/components/DictTag.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
import StatusTag from '@/components/StatusTag.vue'
import type {
  AutoLayoutCandidate,
  Material,
  RecipeLifecycle,
  RecipePublication,
  RecipeSaveDraftPayload,
  RecipeVersion,
} from '@/contracts/domain'
import type { CommandGateDecision } from '@/security/command-gates'
import {
  type GeometryValidationResult,
  getBoxLabelWorldDirection,
  type WorldLabelDirection,
  type PalletDimensions,
} from '../geometry-rules'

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
  geometryValidation?: GeometryValidationResult
  layoutWarnings?: string[]
  layoutStatistics?: string[]
  palletDimensions?: PalletDimensions
  layoutCandidates: AutoLayoutCandidate[]
  draftGate: CommandGateDecision
  revisionGate: CommandGateDecision
  hasMaterialConflict?: boolean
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
  'clear-placements': []
  'apply-candidate': [candidate: AutoLayoutCandidate]
  'auto-layout': [targetBoxes?: number]
  'save-as': [lifecycle: RecipeLifecycle]
  'create-revision': [reason: string]
  'update:activePatternKey': [key: string]
}>()

const targetBoxesInput = ref<number | null>(null)

function handleTriggerAutoLayout(): void {
  emit('auto-layout', targetBoxesInput.value ?? undefined)
}

function onCandidateClick(cand: AutoLayoutCandidate): void {
  emit('apply-candidate', cand)
}

function isCandidateActive(cand: AutoLayoutCandidate): boolean {
  const current = activePattern.value
  if (!current) return false
  if (current.placements.length === 0 && cand.boxCount === 0) return true
  const matches = (target: typeof cand.placements) => {
    if (current.placements.length !== target.length) return false
    return target.every((cp, i) => {
      const cur = current.placements[i]
      if (!cur) return false
      return Math.abs(cp.xMm - cur.xMm) < 1 && Math.abs(cp.yMm - cur.yMm) < 1 && cp.rotation === cur.rotation
    })
  }
  if (matches(cand.placements)) return true
  if (cand.alternatePlacements && matches(cand.alternatePlacements)) return true
  return false
}

function formatCandidateName(cand: AutoLayoutCandidate): string {
  if (cand.displayName && cand.displayName.trim().length > 0) {
    return cand.displayName
  }
  const keyMap: Record<string, string> = {
    'GRID-0': '整齐正交网格 (0°)',
    'GRID-90': '整齐正交网格 (90°)',
    'ORTHO-ROWS-0-90': '横向二分正交',
    'ORTHO-COLUMNS-0-90': '纵向二分正交',
    'GUILLOTINE-SPLIT-H': '分块对拼互锁 (横切)',
    'GUILLOTINE-SPLIT-V': '分块对拼互锁 (纵切)',
    'PINWHEEL-4Q': '四方回转风车',
    'PINWHEEL-4QUADRANT': '四方回转风车',
    'PINWHEEL-DIAGONAL': '对角交错回转',
    'PERIMETER-ROWS': '工字外周环绕',
    'PERIMETER-FRAME-H': '工字横向环绕',
    'PERIMETER-COLUMNS': '双侧外周环绕',
    'PERIMETER-FRAME': '回字包围外框',
  }
  return keyMap[cand.key] ?? cand.key
}

const activePattern = computed(() => props.form.patterns.find((p) => p.key === props.activePatternKey))

const selectedBox = computed(() =>
  activePattern.value?.placements.find((p) => p.placementId === props.selectedPlacementId),
)

const revisionReason = ref('')

function handleCreateRevision(): void {
  if (!revisionReason.value.trim()) return
  emit('create-revision', revisionReason.value.trim())
  revisionReason.value = ''
}

// 选中包装物料的尺寸详情
const selectedPackaging = computed(() =>
  props.packagingMaterials.find((m) => m.id === props.form.packagingMaterialId),
)

// 派生理论整托高度 (mm)
const theoreticalHeightMm = computed(() => {
  const boxHeight = selectedPackaging.value?.dimensionsMm?.height ?? 0
  return boxHeight * props.form.layerRule.layerCount
})

const palletL = computed(() => props.palletDimensions?.length ?? 1400)
const palletW = computed(() => props.palletDimensions?.width ?? 1200)

// 托盘面积利用率预估
const palletUtilizationPct = computed(() => {
  if (!selectedPackaging.value?.dimensionsMm || !activePattern.value) return 0
  const boxArea = selectedPackaging.value.dimensionsMm.length * selectedPackaging.value.dimensionsMm.width
  const totalBoxArea = boxArea * activePattern.value.placements.length
  const palletArea = palletL.value * palletW.value // 动态基准面积
  return Math.min(100, Math.round((totalBoxArea / palletArea) * 1000) / 10)
})

// 格式化生产资格标签
function formatEligibility(status: string | undefined): {
  label: string
  tone: 'success' | 'danger' | 'warning'
} {
  if (status === 'Eligible') return { label: '符合生产资格', tone: 'success' }
  if (status === 'Ineligible') return { label: '暂不可用于生产', tone: 'danger' }
  return { label: '待服务端评估', tone: 'warning' }
}

// 派生选定箱位在整托坐标系下的实际标签朝向与合规状态
const selectedBoxWorldDirection = computed(() => {
  if (!selectedBox.value) return null
  const dir = getBoxLabelWorldDirection(selectedBox.value.rotation, selectedBox.value.labelFace)
  const dirMap: Record<WorldLabelDirection, string> = {
    Down: '面向托盘前沿 (-Y)',
    Up: '面向托盘后沿 (+Y)',
    Left: '面向托盘左侧 (-X)',
    Right: '面向托盘右侧 (+X)',
  }
  const isInwardWarn = props.geometryValidation?.inwardLabelIds.has(selectedBox.value.placementId) ?? false
  return {
    dir,
    label: dirMap[dir],
    isInwardWarn,
  }
})

// 派生即时几何与物理防呆诊断警示列表（拖拽与编辑时毫秒级响应）
const immediateGeometryWarnings = computed(() => {
  const g = props.geometryValidation
  if (!g) return []
  const list: string[] = [...(props.layoutWarnings ?? [])]
  if (g.outOfBoundsIds.size > 0) {
    list.push(
      `存在 ${String(g.outOfBoundsIds.size)} 个箱位超出托盘 ${String(palletL.value)}×${String(palletW.value)}mm 物理承载边界。`,
    )
  }
  if (g.overlappingIds.size > 0) {
    list.push(
      `存在 ${String(g.overlappingIds.size)} 个箱位发生物理干涉与重叠碰撞（${g.overlapDescriptions.join('；')}）。`,
    )
  }
  if (g.isHeightExceeded) {
    list.push(`整托堆码高度（${String(g.totalHeightMm)}mm）超过当前校验采用的高度上限。`)
  }
  if (g.isWeightExceeded && g.totalWeightKg !== null) {
    list.push(
      `整托堆码总重（${String(Math.round(g.totalWeightKg * 10) / 10)}kg）超过当前校验采用的载荷上限。`,
    )
  }
  if (g.inwardLabelDescriptions.length > 0) {
    list.push(
      `存在 ${String(g.inwardLabelDescriptions.length)} 个外周箱位标签未朝外（${g.inwardLabelDescriptions.join('；')}）。`,
    )
  }
  return list
})

function validationMessage(issue: { code: string; message: string }): string {
  const messages: Record<string, string> = {
    'SITE-008': '抓具、标签、支撑率或重心约束尚未确认。',
    'SITE-009': '托盘有效区域、高度或载荷约束尚未确认。',
    'SITE-022': '箱间间隙及抓具释放、退出空间尚未确认。',
    PlacementOverlap: '存在箱体重叠，请调整箱位。',
    PlacementOutsideNominalPallet: '箱位超出当前托盘有效区域。',
    LabelFaceInconsistentWithMaterial: '箱位贴标面与包装物料不一致，旋转时应保留固有贴标面。',
  }
  return (
    messages[issue.code] ??
    (/\p{Script=Han}/u.test(issue.message) ? issue.message : '配方校验未通过，请完善资料并重新提交。')
  )
}

const validationStatus = computed(() => {
  if (
    immediateGeometryWarnings.value.length ||
    props.validationIssues.some((issue) => issue.severity === 'Blocking')
  )
    return '存在阻断项'
  if (props.dirty) return '待服务端校验'
  if (!props.currentEvaluation) return '尚未获得服务端校验结果'
  return props.currentEvaluation.productionEligibility.status === 'Eligible'
    ? '服务端几何校验通过'
    : '待现场确认'
})
</script>

<template>
  <aside class="recipe-inspector">
    <!-- 1. 顶部面板标题 -->
    <div class="panel-header">
      <span class="header-title">配方参数与发布校验</span>
      <span class="status-summary">
        <DictTag v-if="detail" type-code="RecipeLifecycle" :value="detail.lifecycle" />
        <span v-else class="new-draft-tag">新建草稿</span>
      </span>
    </div>

    <!-- 2. 基础信息配置表单 -->
    <section class="section-card">
      <div class="section-title">基础工艺资料</div>
      <div class="form-grid">
        <label class="form-field">
          <span class="field-label">配方编码 <span class="required">*</span></span>
          <input
            :value="form.code"
            :disabled="!editable"
            placeholder="例如 RCP-450-24"
            maxlength="64"
            @input="emit('update-field', 'code', ($event.target as HTMLInputElement).value)"
          />
        </label>

        <label class="form-field">
          <span class="field-label">配方名称 <span class="required">*</span></span>
          <input
            :value="form.name"
            :disabled="!editable"
            placeholder="例如 450D 井字垛"
            maxlength="128"
            @input="emit('update-field', 'name', ($event.target as HTMLInputElement).value)"
          />
        </label>

        <label class="form-field">
          <span class="field-label">成品物料 <span class="required">*</span></span>
          <select
            :value="form.finishedMaterialId"
            :disabled="!editable"
            @change="emit('update-field', 'finishedMaterialId', ($event.target as HTMLSelectElement).value)"
          >
            <option value="" disabled>请选择成品物料</option>
            <option v-for="item in finishedMaterials" :key="item.id" :value="item.id">
              {{ item.code }} · {{ item.name }}
            </option>
          </select>
        </label>

        <label class="form-field">
          <span class="field-label">包装纸箱规格 <span class="required">*</span></span>
          <select
            :value="form.packagingMaterialId"
            :disabled="!editable"
            @change="emit('update-field', 'packagingMaterialId', ($event.target as HTMLSelectElement).value)"
          >
            <option value="" disabled>请选择纸箱包装物料</option>
            <option v-for="item in packagingMaterials" :key="item.id" :value="item.id">
              {{ item.code }} · {{ item.name }}
              <template v-if="item.dimensionsMm">
                ({{ item.dimensionsMm.length }}×{{ item.dimensionsMm.width }}×{{ item.dimensionsMm.height }})
              </template>
            </option>
          </select>
        </label>

        <!-- 物料规格干涉防呆预警 (收敛于右侧参数面板，保持主工作区与2D画布尺寸恒定稳定) -->
        <div v-if="hasMaterialConflict" class="material-conflict-banner" role="alert">
          <div class="banner-body">
            <span class="banner-icon">⚠️</span>
            <div class="banner-desc">
              <strong class="banner-title">物料规格变更：已有箱位存在物理干涉或越界</strong>
              <span class="banner-detail"
                >检测到当前包装物料规格已变更，已有箱位产生物理碰撞或超出托盘范围。</span
              >
            </div>
          </div>
          <div class="banner-actions">
            <button type="button" class="banner-action-btn primary" @click="emit('auto-layout')">
              一键推荐排布
            </button>
            <button type="button" class="banner-action-btn" @click="emit('clear-placements')">
              清空当前层
            </button>
          </div>
        </div>

        <label class="form-field">
          <span class="field-label">码垛总层数 <span class="required">*</span></span>
          <NumericKeypadInput
            density="compact"
            :model-value="form.layerRule.layerCount"
            :disabled="!editable"
            :min="1"
            :max="100"
            unit="层"
            @update:model-value="emit('update-layer-count', $event ?? 1)"
          />
        </label>

        <label class="form-field">
          <span class="field-label">层排布规则</span>
          <select
            :value="form.layerRule.kind"
            :disabled="!editable"
            aria-label="Layer Rule"
            @change="
              emit(
                'set-rule-kind',
                ($event.target as HTMLSelectElement).value as 'SinglePatternRepeat' | 'Alternating',
              )
            "
          >
            <option value="SinglePatternRepeat">单层重复</option>
            <option value="Alternating">奇偶层交替</option>
          </select>
        </label>

        <label class="form-field">
          <span class="field-label">当前编辑层型</span>
          <select
            :value="activePatternKey"
            :disabled="!editable"
            aria-label="Active Pattern"
            @change="emit('update:activePatternKey', ($event.target as HTMLSelectElement).value)"
          >
            <option :value="form.layerRule.primaryPatternKey">
              主层（{{ form.layerRule.primaryPatternKey }}）
            </option>
            <option
              v-if="form.layerRule.kind === 'Alternating'"
              :value="form.layerRule.alternatePatternKey ?? 'ALTERNATE'"
            >
              交替层（{{ form.layerRule.alternatePatternKey ?? 'ALTERNATE' }}）
            </option>
          </select>
        </label>

        <label class="form-field full-row">
          <span class="field-label">标称单箱重量 (kg)</span>
          <NumericKeypadInput
            density="compact"
            :model-value="form.nominalPackedUnitWeightKg"
            :disabled="!editable"
            :min="0.001"
            :max="10000"
            unit="kg"
            @update:model-value="emit('update-nominal-weight', $event)"
          />
        </label>
      </div>
    </section>

    <!-- 3. 工艺统计与派生指标 -->
    <section class="section-card facts-card">
      <div class="section-title">工艺派生指标</div>
      <div class="facts-grid">
        <div class="fact-item">
          <span class="fact-label">每层箱数</span>
          <span class="fact-val">
            {{ activePattern?.placements.length ?? 0 }}
            <template v-if="geometryValidation"> / {{ geometryValidation.maxBoxesPerLayer }}</template> 箱
          </span>
        </div>
        <div class="fact-item">
          <span class="fact-label">整托总箱数</span>
          <span class="fact-val highlight">{{ totalBoxes }} 箱</span>
        </div>
        <div class="fact-item">
          <span class="fact-label">理论总高</span>
          <span class="fact-val" :class="{ 'danger-val': geometryValidation?.isHeightExceeded }">
            {{ theoreticalHeightMm }} mm
            <span v-if="geometryValidation?.isHeightExceeded" class="tag-warn">超限</span>
          </span>
        </div>
        <div class="fact-item">
          <span class="fact-label">托盘利用率</span>
          <span class="fact-val">{{ palletUtilizationPct }}%</span>
        </div>
        <div class="fact-item full-row">
          <span class="fact-label">生产资格状态</span>
          <span class="fact-val">
            <StatusTag
              :tone="formatEligibility(currentEvaluation?.productionEligibility.status).tone"
              :label="formatEligibility(currentEvaluation?.productionEligibility.status).label"
            />
          </span>
        </div>
        <div v-if="detail?.publication?.contentHash" class="fact-item full-row">
          <span class="fact-label">配方内容指纹</span>
          <span class="fact-val mono text-xs">{{ detail.publication.contentHash }}</span>
        </div>
      </div>
    </section>

    <!-- 4. 箱位清单与微调 -->
    <section v-if="(activePattern?.placements.length ?? 0) > 0" class="section-card placement-section">
      <div class="section-title">
        <span>当前层箱位清单 ({{ activePattern?.placements.length ?? 0 }})</span>
      </div>
      <div class="placement-list">
        <div
          v-for="item in activePattern?.placements ?? []"
          :key="item.placementId"
          class="placement-list-item"
          :class="{ active: selectedPlacementId === item.placementId }"
          @click="emit('update:selectedPlacementId', item.placementId)"
        >
          <div class="placement-item-header">
            <span class="box-tag">#{{ item.sequence }}</span>
            <span class="box-coords">X: {{ item.xMm }}mm · Y: {{ item.yMm }}mm</span>
          </div>
          <div v-if="selectedPlacementId === item.placementId" class="placement-inline-edit" @click.stop>
            <label>
              <span>X</span>
              <input
                :value="item.xMm"
                :disabled="!editable"
                type="number"
                step="1"
                @input="
                  emit('update-placement', item.placementId, {
                    xMm: Number(($event.target as HTMLInputElement).value),
                  })
                "
              />
            </label>
            <label>
              <span>Y</span>
              <input
                :value="item.yMm"
                :disabled="!editable"
                type="number"
                step="1"
                @input="
                  emit('update-placement', item.placementId, {
                    yMm: Number(($event.target as HTMLInputElement).value),
                  })
                "
              />
            </label>
          </div>
        </div>
      </div>
    </section>

    <!-- 5. 选中箱位微调器（对标 RC3 原型【纸箱与参数】） -->
    <section v-if="selectedBox" class="section-card">
      <div class="section-title">
        <span>当前选定箱位 (B{{ String(selectedBox.sequence).padStart(2, '0') }})</span>
        <button
          type="button"
          class="btn-link-danger"
          :disabled="!editable"
          @click="emit('remove-box', selectedBox.placementId)"
        >
          删除
        </button>
      </div>

      <div class="box-detail-form">
        <div class="box-form-row">
          <label>
            <span>基准坐标 X (mm)</span>
            <input
              :value="selectedBox.xMm"
              :disabled="!editable"
              type="number"
              step="1"
              @input="
                emit('update-placement', selectedBox.placementId, {
                  xMm: Number(($event.target as HTMLInputElement).value),
                })
              "
            />
          </label>
          <label>
            <span>基准坐标 Y (mm)</span>
            <input
              :value="selectedBox.yMm"
              :disabled="!editable"
              type="number"
              step="1"
              @input="
                emit('update-placement', selectedBox.placementId, {
                  yMm: Number(($event.target as HTMLInputElement).value),
                })
              "
            />
          </label>
        </div>

        <div class="box-form-row">
          <label>
            <span>旋转角度 (R)</span>
            <select
              :value="selectedBox.rotation"
              :disabled="!editable"
              aria-label="纸箱旋转角"
              @change="
                emit('update-placement', selectedBox.placementId, {
                  rotation: ($event.target as HTMLSelectElement).value,
                })
              "
            >
              <option value="Deg0">0°</option>
              <option value="Deg90">90°</option>
              <option value="Deg180">180°</option>
              <option value="Deg270">270°</option>
            </select>
          </label>
          <label>
            <span>出厂贴标面</span>
            <input
              type="text"
              :value="`继承自物料：${selectedBox.labelFace === 'Right' ? '右侧面' : selectedBox.labelFace === 'Front' ? '正面' : selectedBox.labelFace === 'Back' ? '背面' : '左侧面'}`"
              disabled
              class="readonly-input"
              title="自动化流水线同一批次纸箱物理贴标面唯一固定，继承自包装物料主数据"
            />
          </label>
        </div>

        <div v-if="selectedBoxWorldDirection" class="box-world-status-row">
          <span class="world-status-label">实际贴标朝向：</span>
          <span class="world-status-val">{{ selectedBoxWorldDirection.label }}</span>
          <span v-if="selectedBoxWorldDirection.isInwardWarn" class="world-tag-warn">⚠ 外周标签未朝外</span>
          <span v-else class="world-tag-ok">✓ 标签朝向外周</span>
        </div>

        <div v-if="editable" class="box-seq-actions">
          <span class="seq-label">抓取序号：#{{ selectedBox.sequence }}</span>
          <button
            type="button"
            class="seq-btn"
            :disabled="selectedBox.sequence <= 1"
            title="提升抓取优先级"
            @click="emit('move-box', selectedBox.placementId, -1)"
          >
            ↑ 提前抓取
          </button>
          <button
            type="button"
            class="seq-btn"
            :disabled="selectedBox.sequence >= (activePattern?.placements.length ?? 0)"
            title="延后抓取优先级"
            @click="emit('move-box', selectedBox.placementId, 1)"
          >
            ↓ 延后抓取
          </button>
        </div>
      </div>
    </section>

    <!-- 6. 自动排布候选方案列表 -->
    <section v-if="layoutCandidates.length || editable" class="section-card">
      <div class="section-title">
        <span>智能自动排布方案</span>
        <span v-if="layoutCandidates.length" class="candidate-count-tag"
          >{{ layoutCandidates.length }} 组方案</span
        >
      </div>

      <!-- 可选目标箱数与重新求解快捷条 -->
      <div v-if="editable" class="layout-solver-bar">
        <label class="solver-input-wrap">
          <span class="solver-label">指定箱数</span>
          <input
            v-model.number="targetBoxesInput"
            type="number"
            class="solver-input"
            placeholder="留空为自动最大化"
            min="1"
            :disabled="!editable || !form.packagingMaterialId"
          />
        </label>
        <button
          type="button"
          class="solver-btn"
          :disabled="!editable || !form.packagingMaterialId"
          @click="handleTriggerAutoLayout"
        >
          智能求解
        </button>
      </div>

      <div v-if="layoutCandidates.length" class="candidates-grid candidate-list">
        <button
          v-for="cand in layoutCandidates"
          :key="cand.key"
          type="button"
          class="candidate-btn"
          :class="{ active: isCandidateActive(cand) }"
          :disabled="!editable"
          @click="onCandidateClick(cand)"
        >
          <div class="cand-header">
            <b class="cand-name">{{ formatCandidateName(cand) }}</b>
            <span class="cand-badge">{{ cand.boxCount }} 箱/层</span>
          </div>
          <div class="cand-metrics">
            <span v-if="cand.areaUtilizationRatio != null" class="cand-util">
              利用率 {{ (cand.areaUtilizationRatio * 100).toFixed(1) }}%
            </span>
            <span v-if="cand.centerOfMassOffsetMm != null" class="cand-offset">
              偏心 {{ cand.centerOfMassOffsetMm.toFixed(0) }}mm
            </span>
            <span
              v-if="cand.interlockingRatio != null"
              class="cand-interlock"
              :class="{
                'seam-warning': cand.interlockingRatio <= 0,
                'weak-warning': cand.interlockingRatio > 0 && cand.interlockingRatio < 0.3,
              }"
            >
              {{
                cand.interlockingRatio <= 0
                  ? '直立通缝 0.0%'
                  : cand.interlockingRatio < 0.3
                    ? `弱搭接 ${(cand.interlockingRatio * 100).toFixed(1)}%`
                    : `错缝互锁 ${(cand.interlockingRatio * 100).toFixed(1)}%`
              }}
            </span>
          </div>
          <div v-if="cand.interlockingDescription" class="cand-interlock-desc">
            {{ cand.interlockingDescription }}
          </div>
          <div v-if="cand.diagnostics && cand.diagnostics.length" class="cand-diagnostics">
            <span v-for="(diag, idx) in cand.diagnostics" :key="idx" class="diag-item">{{ diag }}</span>
          </div>
        </button>
      </div>
      <div v-else class="empty-candidate-hint">点击上方“智能自动布局”或“智能求解”生成排布方案</div>
    </section>

    <!-- 7. 发布校验反馈卡片（对标 RC3 原型【发布校验】） -->
    <section class="section-card validation-card">
      <div class="section-title">
        <span>发布校验结果</span>
        <span
          class="validation-status-badge"
          :class="{ error: validationIssues.length > 0 || immediateGeometryWarnings.length > 0 }"
        >
          {{ validationStatus }}
        </span>
      </div>

      <p v-for="statistic in layoutStatistics ?? []" :key="statistic" class="dirty-hint">{{ statistic }}</p>
      <p v-if="dirty" class="dirty-hint">
        当前编辑内容有未提交的改动，保存后将触发服务端完整几何、重叠与稳定性校验。<span class="sr-only"
          >PendingServerValidation</span
        >
      </p>

      <!-- 编辑态即时几何干涉与物理防呆诊断警示 -->
      <div v-if="immediateGeometryWarnings.length" class="geometry-warnings-list">
        <div
          v-for="(warn, idx) in immediateGeometryWarnings"
          :key="`geom-warn-${idx}`"
          class="issue-item blocking"
        >
          <span class="issue-tag">物理几何与工艺校验需调整</span>
          <span class="issue-msg">{{ warn }}</span>
        </div>
      </div>

      <div v-if="validationIssues.length" class="validation-issues-list">
        <div
          v-for="issue in validationIssues"
          :key="`${issue.code}-${issue.path}`"
          class="issue-item"
          :class="issue.severity.toLowerCase()"
        >
          <span class="issue-tag">{{
            issue.severity === 'Blocking' ? '阻断' : issue.severity === 'NotEvaluated' ? '待评估' : '提示'
          }}</span>
          <span class="issue-msg">{{ validationMessage(issue) }}</span>
        </div>
      </div>

      <div
        v-else-if="
          !dirty &&
          currentEvaluation?.productionEligibility.status === 'Eligible' &&
          immediateGeometryWarnings.length === 0
        "
        class="validation-pass-box"
      >
        <div class="check-row"><span>✓ 托盘边界容差校验</span><b>符合要求</b></div>
        <div class="check-row"><span>✓ 箱体间距干涉评估</span><b>按已确认阈值校验</b></div>
        <div class="check-row"><span>✓ 标签外贴朝向校验</span><b>已满足</b></div>
        <div class="check-row"><span>✓ 抓取顺序连续编号</span><b>连续完整</b></div>
        <div class="check-row"><span>✓ 码垛层间承托评估</span><b>几何校验通过</b></div>
      </div>

      <div
        v-else-if="
          dirty && immediateGeometryWarnings.length === 0 && (activePattern?.placements.length ?? 0) > 0
        "
        class="geometry-pass-status"
      >
        <div class="check-row">
          <span>✓ 托盘边界（零外悬）与箱间零重叠校验</span>
          <b>即时通过</b>
        </div>
        <div class="check-row">
          <span>✓ 外周纸箱标签朝外工艺校验</span>
          <b>即时通过</b>
        </div>
      </div>
    </section>

    <!-- 7. 审批与生命周期操作流按钮组 -->
    <footer class="inspector-actions">
      <!-- 草稿态 -->
      <template v-if="!detail || detail.lifecycle === 'Draft'">
        <IndustrialButton
          variant="primary"
          :busy="submitting"
          :disabled="!editable || !draftGate.allowed"
          :disabled-reason="draftGate.disabledReason"
          @click="emit('save-as', 'Draft')"
        >
          保存草稿
        </IndustrialButton>
        <IndustrialButton
          variant="ghost"
          :disabled="!draftGate.allowed || !form.code || !form.name"
          :disabled-reason="draftGate.disabledReason ?? '请完善必填参数。'"
          @click="emit('save-as', 'ReviewReady')"
        >
          提交复核
        </IndustrialButton>
      </template>

      <!-- 待复核态 -->
      <template v-else-if="detail.lifecycle === 'ReviewReady'">
        <IndustrialButton
          variant="ghost"
          :disabled="!draftGate.allowed"
          :disabled-reason="draftGate.disabledReason"
          @click="emit('save-as', 'Draft')"
        >
          退回草稿
        </IndustrialButton>
        <IndustrialButton
          variant="primary"
          :disabled="!draftGate.allowed"
          :disabled-reason="draftGate.disabledReason"
          @click="emit('save-as', 'Approved')"
        >
          批准配方
        </IndustrialButton>
      </template>

      <!-- 已批准态（在主头部或此处触发发布） -->
      <template v-else-if="detail.lifecycle === 'Approved'">
        <IndustrialButton
          variant="primary"
          :disabled="!draftGate.allowed"
          :disabled-reason="draftGate.disabledReason"
          @click="emit('save-as', 'Draft')"
        >
          重新编辑
        </IndustrialButton>
      </template>

      <!-- 已发布 / 历史版本态：创建新修订 -->
      <div
        v-if="detail && ['Published', 'NeedsRevalidation', 'Disabled'].includes(detail.lifecycle)"
        class="revision-action-box"
      >
        <textarea
          v-model="revisionReason"
          rows="2"
          maxlength="240"
          placeholder="请填写创建新修订版本的工程原因…"
        />
        <IndustrialButton
          variant="primary"
          :disabled="!revisionGate.allowed || !revisionReason.trim()"
          :disabled-reason="revisionGate.disabledReason ?? '必须填写修订原因。'"
          @click="handleCreateRevision"
        >
          基于此版本创建新修订 (r{{ detail.revision + 1 }})
        </IndustrialButton>
      </div>
    </footer>
  </aside>
</template>

<style scoped>
.recipe-inspector {
  display: flex;
  flex-direction: column;
  height: 100%;
  background: var(--dps-surface);
  overflow-y: auto;
  border-left: 1px solid var(--dps-border);
}

.panel-header {
  min-height: 44px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 0 12px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
}

.header-title {
  font-size: 13px;
  font-weight: 750;
  color: var(--dps-text);
}

.new-draft-tag {
  font-size: 11px;
  padding: 2px 6px;
  border-radius: 4px;
  background: #fef3c7;
  color: #b45309;
  font-weight: 600;
}

.section-card {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.section-title {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 12px;
  font-weight: 700;
  color: var(--dps-text);
}

.form-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 8px;
}

.form-field {
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.form-field.full-row {
  grid-column: span 2;
}

.field-label {
  font-size: 11px;
  color: var(--dps-muted);
  font-weight: 600;
}

.required {
  color: #dc2626;
}

.form-field input,
.form-field select {
  width: 100%;
  min-width: 0;
  min-height: 36px;
  padding: 5px 8px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  font-size: 12px;
  color: var(--dps-text);
  outline: none;
}

/* 派生指标网格 */
.facts-card {
  background: var(--dps-surface-2);
}

.facts-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 6px 10px;
}

.fact-item {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.fact-item.full-row {
  grid-column: span 2;
}

.fact-label {
  font-size: 10px;
  color: var(--dps-muted);
}

.fact-val {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
}

.fact-val.highlight {
  color: #b45309;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.text-xs {
  font-size: 10px;
  word-break: break-all;
}

/* 箱位清单样式 */
.placement-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
  max-height: 140px;
  overflow-y: auto;
}

.placement-list-item {
  display: flex;
  flex-direction: column;
  padding: 4px 6px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  font-size: 11px;
}

.placement-list-item.active {
  background: #fef3c7;
  border-color: #d97706;
}

.placement-item-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.box-tag {
  font-weight: 700;
  color: #b45309;
}

.box-coords {
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-muted);
}

.placement-inline-edit {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 4px;
  margin-top: 4px;
  padding-top: 4px;
  border-top: 1px dashed #cbd5e1;
}

.placement-inline-edit label {
  display: flex;
  align-items: center;
  gap: 2px;
  font-size: 10px;
}

.placement-inline-edit input {
  width: 100%;
  padding: 2px 4px;
  font-size: 11px;
  border: 1px solid var(--dps-border);
  border-radius: 3px;
}

/* 选中箱位微调 */
.btn-link-danger {
  font-size: 11px;
  color: #dc2626;
  background: transparent;
  border: 0;
  cursor: pointer;
}

.box-detail-form {
  display: flex;
  flex-direction: column;
  gap: 6px;
  background: #f8fafc;
  padding: 8px;
  border-radius: 4px;
  border: 1px solid #e2e8f0;
}

.box-form-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 6px;
}

.box-form-row label {
  display: flex;
  flex-direction: column;
  gap: 2px;
  font-size: 10px;
  color: var(--dps-muted);
}

.box-form-row input,
.box-form-row select {
  padding: 4px 6px;
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  font-size: 11px;
}

.form-field input:focus,
.form-field select:focus {
  border-color: var(--dps-primary);
}

.box-world-status-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 4px 6px;
  background: var(--dps-surface);
  border-radius: 3px;
  border: 1px solid #e2e8f0;
  font-size: 10px;
}

.world-status-label {
  color: var(--dps-muted);
}

.world-status-val {
  font-weight: 600;
  color: var(--dps-text);
  font-family: var(--dps-font-mono, monospace);
}

.world-tag-warn {
  margin-left: auto;
  padding: 1px 4px;
  font-size: 9px;
  font-weight: 700;
  background: #fef2f2;
  color: #dc2626;
  border-radius: 3px;
  border: 1px solid #fecaca;
}

.world-tag-ok {
  margin-left: auto;
  padding: 1px 4px;
  font-size: 9px;
  font-weight: 700;
  background: #f0fdf4;
  color: #16a34a;
  border-radius: 3px;
  border: 1px solid #bbf7d0;
}

.box-seq-actions {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-top: 4px;
  font-size: 11px;
}

.seq-label {
  font-weight: 700;
  color: var(--dps-text);
}

.seq-btn {
  padding: 2px 6px;
  font-size: 10px;
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  background: var(--dps-surface);
  cursor: pointer;
}

/* 自动排布候选 */
.candidate-count-tag {
  font-size: 11px;
  font-weight: 500;
  color: var(--dps-primary);
  background: var(--dps-primary-subtle, #f0f7ff);
  padding: 1px 6px;
  border-radius: 10px;
}

.layout-solver-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 8px;
}

.solver-input-wrap {
  display: flex;
  align-items: center;
  gap: 6px;
  flex: 1;
  min-width: 0;
}

.solver-label {
  font-size: 11px;
  color: var(--dps-muted);
  white-space: nowrap;
}

.solver-input {
  width: 100%;
  height: 36px;
  padding: 0 8px;
  font-size: 12px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  color: var(--dps-text);
  box-sizing: border-box;
}

.solver-btn {
  height: 36px;
  padding: 0 12px;
  font-size: 12px;
  font-weight: 500;
  color: #fff;
  background: var(--dps-primary);
  border: none;
  border-radius: 4px;
  cursor: pointer;
  white-space: nowrap;
  box-sizing: border-box;
  transition: opacity 0.15s;
}

.solver-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.candidates-grid {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.candidate-btn {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 8px 10px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  text-align: left;
  cursor: pointer;
  transition: all 0.15s;
  min-width: 0;
  box-sizing: border-box;
}

.candidate-btn:hover:not(:disabled) {
  border-color: var(--dps-primary);
  background: var(--dps-primary-subtle, rgb(184 134 11 / 8%));
}

.candidate-btn.active {
  border-color: var(--dps-primary);
  background: var(--dps-primary-subtle, rgb(184 134 11 / 12%));
  box-shadow: 0 0 0 1px var(--dps-primary);
}

.cand-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.cand-name {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  min-width: 0;
}

.cand-badge {
  font-size: 11px;
  font-weight: 500;
  color: var(--dps-primary);
  background: var(--dps-primary-subtle, rgb(184 134 11 / 12%));
  padding: 1px 6px;
  border-radius: 3px;
}

.cand-metrics {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 10px;
  font-size: 11px;
  color: var(--dps-muted);
  min-width: 0;
}

.cand-util {
  color: #107c41;
  font-weight: 500;
}

.cand-offset {
  color: var(--dps-muted);
}

.cand-interlock {
  color: #0369a1;
  font-weight: 500;
}

.cand-interlock.seam-warning {
  color: #dc2626;
  font-weight: 600;
}

.cand-interlock.weak-warning {
  color: #d97706;
  font-weight: 600;
}

.cand-interlock-desc {
  font-size: 10px;
  color: var(--dps-muted);
  margin-top: 2px;
  line-height: 1.3;
  overflow-wrap: break-word;
}

.cand-diagnostics {
  margin-top: 2px;
}

.diag-item {
  display: inline-block;
  font-size: 10px;
  color: #d97706;
  background: #fffbeb;
  border: 1px solid #fef3c7;
  padding: 1px 4px;
  border-radius: 2px;
}

.empty-candidate-hint {
  font-size: 11px;
  color: var(--dps-muted);
  text-align: center;
  padding: 10px 0;
}

/* 发布校验卡片 */
.validation-card {
  background: var(--dps-surface);
}

.validation-status-badge {
  font-size: 11px;
  font-weight: 600;
  color: #16a34a;
}

.validation-status-badge.error {
  color: #dc2626;
}

.dirty-hint {
  font-size: 11px;
  color: #b45309;
  background: #fef3c7;
  padding: 6px 8px;
  border-radius: 4px;
  margin: 0;
  line-height: 1.4;
}

.validation-pass-box {
  display: flex;
  flex-direction: column;
  gap: 4px;
  background: #f0fdf4;
  padding: 8px 10px;
  border-radius: 4px;
  border: 1px solid #bbf7d0;
  font-size: 11px;
}

.check-row {
  display: flex;
  justify-content: space-between;
  color: #166534;
}

.validation-issues-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.issue-item {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 5px 8px;
  border-radius: 4px;
  font-size: 11px;
}

.issue-item.blocking {
  background: #fef2f2;
  border-left: 3px solid #dc2626;
  color: #991b1b;
}

.issue-item.warning {
  background: #fffbeb;
  border-left: 3px solid #d97706;
  color: #92400e;
}

.issue-tag {
  font-weight: 700;
  font-size: 10px;
}

/* 底部操作区 */
.inspector-actions {
  padding: 12px;
  display: flex;
  gap: 8px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
  margin-top: auto;
}

.revision-action-box {
  width: 100%;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.revision-action-box textarea {
  width: 100%;
  padding: 6px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 12px;
  outline: none;
  resize: vertical;
}

/* 即时几何校验与超限防呆样式 */
.danger-val {
  color: #dc2626 !important;
  font-weight: 700;
}

.tag-warn {
  display: inline-block;
  padding: 1px 4px;
  margin-left: 4px;
  font-size: 10px;
  font-weight: 700;
  background: #fef2f2;
  color: #dc2626;
  border-radius: 3px;
  border: 1px solid #fecaca;
}

.geometry-warnings-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.geometry-pass-status {
  padding: 6px 8px;
  background: #f0fdf4;
  border-radius: 4px;
  border: 1px solid #bbf7d0;
  font-size: 11px;
}

/* 物料规格干涉防呆预警卡片 (内嵌于右侧参数面板，消除顶层横幅挤压工作区高度) */
.material-conflict-banner {
  grid-column: 1 / -1;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 12px;
  background: color-mix(in srgb, var(--dps-warning, #f0a04b) 12%, transparent);
  border: 1px solid color-mix(in srgb, var(--dps-warning, #f0a04b) 35%, transparent);
  border-radius: 4px;
  box-sizing: border-box;
}

.banner-body {
  display: flex;
  align-items: flex-start;
  gap: 8px;
}

.banner-icon {
  font-size: 16px;
  line-height: 1.2;
}

.banner-desc {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.banner-title {
  font-size: 12px;
  font-weight: 700;
  color: #b45309;
}

.banner-detail {
  font-size: 11px;
  color: var(--dps-text-secondary);
  line-height: 1.4;
}

.banner-actions {
  display: flex;
  gap: 8px;
  justify-content: flex-end;
}

.banner-action-btn {
  height: 32px;
  padding: 0 10px;
  font-size: 11px;
  font-weight: 600;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  color: var(--dps-text);
  cursor: pointer;
  white-space: nowrap;
  transition: all 0.15s;
}

.banner-action-btn:hover {
  border-color: #d97706;
  color: #b45309;
}

.banner-action-btn.primary {
  background: #d97706;
  border-color: #d97706;
  color: #fff;
}

.banner-action-btn.primary:hover {
  background: #b45309;
  border-color: #b45309;
}
</style>
