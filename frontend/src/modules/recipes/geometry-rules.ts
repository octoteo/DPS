/**
 * 码垛配方二维几何物理校验与防呆规则引擎
 * 遵循 DPS-PRD-CARTON-SPEC 规范：
 * 1. 托盘边界约束 (无外悬 0mm)
 * 2. 箱间干涉与零重叠约束
 * 3. 单层物理容量上限防呆 (严禁无限增加纸箱)
 * 4. 智能排布空位寻址
 * 5. 整托总高度与总重量安全校验
 */

import type { BoxPlacement, LayerPattern } from '@/contracts/domain'

export interface BoxDimensions {
  length: number
  width: number
  height?: number
}

export interface PalletDimensions {
  length: number
  width: number
}

export interface BoxFootprint {
  placementId: string
  sequence: number
  xMm: number
  yMm: number
  rotation: string
  labelFace: string
  left: number
  right: number
  bottom: number
  top: number
  width: number
  length: number
}

export interface GeometryValidationResult {
  // 越界的箱位 ID 集合
  outOfBoundsIds: Set<string>
  // 相互碰撞重叠的箱位 ID 集合
  overlappingIds: Set<string>
  // 重叠对描述 (例如 ["#1 与 #2 重叠"])
  overlapDescriptions: string[]
  // 外周但标签未朝外的箱位 ID 集合
  inwardLabelIds: Set<string>
  // 标签未朝外描述列表
  inwardLabelDescriptions: string[]
  // 单层最大理论容纳箱数
  maxBoxesPerLayer: number
  // 是否达到单层物理容量上限
  isAtCapacity: boolean
  // 总高预警 (mm)
  totalHeightMm: number
  isHeightExceeded: boolean
  // 总重预警 (kg)
  totalWeightKg: number | null
  isWeightExceeded: boolean
}

export const DEFAULT_PALLET: PalletDimensions = {
  length: 1400,
  width: 1200,
}

// 标准工业托盘安全高度上限 (mm)
export const MAX_SAFE_STACK_HEIGHT_MM = 2000

// 标准工业木托盘额定载荷上限 (kg)
export const MAX_SAFE_PALLET_PAYLOAD_KG = 1500

/**
 * 动态工艺基准与容差配置
 */
export interface ProcessBenchmarkConfig {
  pallet: PalletDimensions
  maxStackHeightMm?: number | undefined
  maxPayloadKg?: number | undefined
  overhangToleranceMm?: number | undefined
  boxGapMm?: number | undefined
  enforceLabelOutward?: boolean | undefined
  blockOverlap?: boolean | undefined
}

export const DEFAULT_PROCESS_BENCHMARK: ProcessBenchmarkConfig = {
  pallet: DEFAULT_PALLET,
  maxStackHeightMm: MAX_SAFE_STACK_HEIGHT_MM,
  maxPayloadKg: MAX_SAFE_PALLET_PAYLOAD_KG,
  overhangToleranceMm: 0,
  boxGapMm: 0,
  enforceLabelOutward: true,
  blockOverlap: true,
}

/**
 * 计算单个箱位在当前旋转角度下的实际包围盒 (AABB)
 */
export function calculateBoxFootprint(
  placement: BoxPlacement,
  dimensions: BoxDimensions,
): BoxFootprint {
  const isRotated = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
  const footprintLength = isRotated ? dimensions.width : dimensions.length
  const footprintWidth = isRotated ? dimensions.length : dimensions.width

  return {
    placementId: placement.placementId,
    sequence: placement.sequence,
    xMm: placement.xMm,
    yMm: placement.yMm,
    rotation: placement.rotation,
    labelFace: placement.labelFace,
    width: footprintWidth,
    length: footprintLength,
    left: placement.xMm - footprintLength / 2,
    right: placement.xMm + footprintLength / 2,
    bottom: placement.yMm - footprintWidth / 2,
    top: placement.yMm + footprintWidth / 2,
  }
}

export type WorldLabelDirection = 'Down' | 'Up' | 'Left' | 'Right'

/**
 * 计算纸箱在世界托盘坐标系下的实际标签朝向
 */
export function getBoxLabelWorldDirection(
  rotation: string,
  labelFace: string,
): WorldLabelDirection {
  let baseAngle = 180 // Front 向下 (-Y)
  if (labelFace === 'Back') baseAngle = 0 // Back 向上 (+Y)
  else if (labelFace === 'Left') baseAngle = 270 // Left 向左 (-X)
  else if (labelFace === 'Right') baseAngle = 90 // Right 向右 (+X)

  let rotOffset = 0
  if (rotation === 'Deg90') rotOffset = 90
  else if (rotation === 'Deg180') rotOffset = 180
  else if (rotation === 'Deg270') rotOffset = 270

  const finalAngle = (baseAngle + rotOffset) % 360
  if (finalAngle >= 315 || finalAngle < 45) return 'Up'
  if (finalAngle >= 45 && finalAngle < 135) return 'Right'
  if (finalAngle >= 135 && finalAngle < 225) return 'Down'
  return 'Left'
}

/**
 * 根据纸箱出厂物理贴标面与期望的世界外周朝向，推导将标签旋转到该方向所需的最优 BoxRotation
 * 遵循刚体运动学：
 * - 当出厂贴标面为 Right (长边右侧面 / baseAngle = 90):
 *   - 目标朝右 (Right, 90°) -> Deg0
 *   - 目标朝下 (Down, 180°) -> Deg90
 *   - 目标朝左 (Left, 270°) -> Deg180
 *   - 目标朝上 (Up, 0°)     -> Deg270
 */
export function deriveRotationForWorldDirection(
  labelFace: string,
  desiredWorldDir: WorldLabelDirection,
): 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270' {
  let baseAngle = 90 // 默认 Right
  if (labelFace === 'Back') baseAngle = 0
  else if (labelFace === 'Left') baseAngle = 270
  else if (labelFace === 'Front') baseAngle = 180
  else if (labelFace === 'Right') baseAngle = 90

  let targetAngle = 90
  if (desiredWorldDir === 'Up') targetAngle = 0
  else if (desiredWorldDir === 'Right') targetAngle = 90
  else if (desiredWorldDir === 'Down') targetAngle = 180
  else if (desiredWorldDir === 'Left') targetAngle = 270

  const rotOffset = (targetAngle - baseAngle + 360) % 360
  if (rotOffset >= 45 && rotOffset < 135) return 'Deg90'
  if (rotOffset >= 135 && rotOffset < 225) return 'Deg180'
  if (rotOffset >= 225 && rotOffset < 315) return 'Deg270'
  return 'Deg0'
}

/**
 * 根据纸箱当前旋转角与期望的世界朝向，逆向推导纸箱所需要的 labelFace (兼容单测与辅助计算)
 */
export function deriveLabelFaceForWorldDirection(
  rotation: string,
  desiredWorldDir: WorldLabelDirection,
): 'Front' | 'Back' | 'Left' | 'Right' {
  let targetAngle = 180
  if (desiredWorldDir === 'Up') targetAngle = 0
  else if (desiredWorldDir === 'Right') targetAngle = 90
  else if (desiredWorldDir === 'Left') targetAngle = 270

  let rotOffset = 0
  if (rotation === 'Deg90') rotOffset = 90
  else if (rotation === 'Deg180') rotOffset = 180
  else if (rotation === 'Deg270') rotOffset = 270

  const baseAngle = (targetAngle - rotOffset + 360) % 360
  if (baseAngle >= 315 || baseAngle < 45) return 'Back'
  if (baseAngle >= 45 && baseAngle < 135) return 'Right'
  if (baseAngle >= 135 && baseAngle < 225) return 'Front'
  return 'Left'
}

/**
 * 判定纸箱在托盘承载面上的外周暴露方向列表
 * 托盘坐标系物理几何映射：
 * - 托盘后沿 (屏幕上方): Y 较小 (靠近 Y=0), 对应世界方向 'Up'
 * - 托盘前沿 (屏幕下方): Y 较大 (靠近 Y=palletWidth), 对应世界方向 'Down'
 * - 托盘左沿 (屏幕左侧): X 较小 (靠近 X=0), 对应世界方向 'Left'
 * - 托盘右沿 (屏幕右侧): X 较大 (靠近 X=palletLength), 对应世界方向 'Right'
 */
export function getExposedPerimeterDirections(
  box: BoxFootprint,
  allFootprints: BoxFootprint[],
  _pallet: PalletDimensions = DEFAULT_PALLET,
): WorldLabelDirection[] {
  const exposed: WorldLabelDirection[] = []

  // 1. 上方 (SVG 顶部 / 托盘后沿, -Y, Up) 是否暴露 (检查是否有邻箱在 box 的上方遮挡)
  let blockedUp = false
  for (const other of allFootprints) {
    if (other.placementId === box.placementId) continue
    // 若 other 的下边缘位于 box 的上边缘上方或齐平，且 X 轴存在重叠投影
    if (other.top <= box.bottom + 1 && other.bottom < box.bottom && other.right > box.left + 1 && other.left < box.right - 1) {
      blockedUp = true
      break
    }
  }
  if (!blockedUp) exposed.push('Up')

  // 2. 下方 (SVG 底部 / 托盘前沿, +Y, Down) 是否暴露 (检查是否有邻箱在 box 的下方遮挡)
  let blockedDown = false
  for (const other of allFootprints) {
    if (other.placementId === box.placementId) continue
    // 若 other 的上边缘位于 box 的下边缘下方或齐平，且 X 轴存在重叠投影
    if (other.bottom >= box.top - 1 && other.top > box.top && other.right > box.left + 1 && other.left < box.right - 1) {
      blockedDown = true
      break
    }
  }
  if (!blockedDown) exposed.push('Down')

  // 3. 左侧 (SVG 左侧 / 托盘左沿, -X, Left) 是否暴露 (检查是否有邻箱在 box 的左侧遮挡)
  let blockedLeft = false
  for (const other of allFootprints) {
    if (other.placementId === box.placementId) continue
    if (other.right <= box.left + 1 && other.left < box.left && other.top > box.bottom + 1 && other.bottom < box.top - 1) {
      blockedLeft = true
      break
    }
  }
  if (!blockedLeft) exposed.push('Left')

  // 4. 右侧 (SVG 右侧 / 托盘右沿, +X, Right) 是否暴露 (检查是否有邻箱在 box 的右侧遮挡)
  let blockedRight = false
  for (const other of allFootprints) {
    if (other.placementId === box.placementId) continue
    if (other.left >= box.right - 1 && other.right > box.right && other.top > box.bottom + 1 && other.bottom < box.top - 1) {
      blockedRight = true
      break
    }
  }
  if (!blockedRight) exposed.push('Right')

  return exposed
}

/**
 * 一键将所有外周箱位优化为姿态旋转朝外 (保持出厂物理贴标面 100% 物理一致，仅调整刚体旋转角)
 */
export function optimizeLabelsOutward(
  placements: BoxPlacement[],
  boxDimensions: BoxDimensions,
  pallet: PalletDimensions = DEFAULT_PALLET,
): BoxPlacement[] {
  const footprints = placements.map((p) => calculateBoxFootprint(p, boxDimensions))
  return placements.map((p) => {
    const fp = footprints.find((f) => f.placementId === p.placementId)
    if (!fp) return p
    const exposed = getExposedPerimeterDirections(fp, footprints, pallet)
    if (exposed.length === 0) return p // 内部箱位

    // 当前朝向是否已经朝外
    const currentWorldDir = getBoxLabelWorldDirection(p.rotation, p.labelFace)
    if (exposed.includes(currentWorldDir)) return p

    // 优先选择与托盘边界最近的外边缘方向
    const distUp = fp.bottom // 距离托盘上沿 (Y=0) 的距离
    const distDown = pallet.width - fp.top // 距离托盘下沿 (Y=pallet.width) 的距离
    const distLeft = fp.left // 距离托盘左沿 (X=0) 的距离
    const distRight = pallet.length - fp.right // 距离托盘右沿 (X=pallet.length) 的距离

    // 优先选择保持相同包围盒长宽比的方向 (即 0<->180 或 90<->270，不改变包围盒外形，零碰撞风险)
    const isCurrentHorizontal = p.rotation === 'Deg0' || p.rotation === 'Deg180'
    const sameAspectDirections = exposed.filter((dir) => {
      const rot = deriveRotationForWorldDirection(p.labelFace, dir)
      const isCandidateHorizontal = rot === 'Deg0' || rot === 'Deg180'
      return isCandidateHorizontal === isCurrentHorizontal
    })

    const candidatePool = sameAspectDirections.length > 0 ? sameAspectDirections : exposed

    let bestDir = candidatePool[0]!
    let minDist = Infinity
    for (const dir of candidatePool) {
      let d = Infinity
      if (dir === 'Down') d = distDown
      else if (dir === 'Up') d = distUp
      else if (dir === 'Left') d = distLeft
      else if (dir === 'Right') d = distRight
      if (d < minDist) {
        minDist = d
        bestDir = dir
      }
    }

    const optimalRotation = deriveRotationForWorldDirection(p.labelFace, bestDir)
    return {
      ...p,
      rotation: optimalRotation,
    }
  })
}

/**
 * 判断两个包围盒是否相交重叠 (间隙小于 gapMm)
 */
export function checkFootprintOverlap(
  boxA: BoxFootprint,
  boxB: BoxFootprint,
  gapMm = 0,
): boolean {
  // AABB 相交判定: 两轴投影重叠且间隙小于安全阈值
  const xOverlap = boxA.left < boxB.right + gapMm && boxA.right > boxB.left - gapMm
  const yOverlap = boxA.bottom < boxB.top + gapMm && boxA.top > boxB.bottom - gapMm
  return xOverlap && yOverlap
}

/**
 * 计算单层托盘基于几何面积的理论最大容纳箱数
 */
export function calculateMaxBoxesPerLayer(
  boxDimensions: BoxDimensions | null,
  pallet: PalletDimensions = DEFAULT_PALLET,
): number {
  if (!boxDimensions || boxDimensions.length <= 0 || boxDimensions.width <= 0) {
    return 60 // 默认保底上限
  }
  const palletArea = pallet.length * pallet.width
  const boxArea = boxDimensions.length * boxDimensions.width
  if (boxArea <= 0) return 60

  // 面积上限并允许最多 15% 的容差余量，硬上限 100 箱
  const theoretical = Math.floor((palletArea / boxArea) * 1.15)
  return Math.min(100, Math.max(1, theoretical))
}

/**
 * 执行全量几何与物理防呆校验
 */
export function validateLayerGeometry(
  pattern: LayerPattern | undefined,
  boxDimensions: BoxDimensions | null,
  layerCount = 1,
  nominalWeightKg: number | null = null,
  palletOrBenchmark: PalletDimensions | ProcessBenchmarkConfig = DEFAULT_PALLET,
): GeometryValidationResult {
  const benchmark: ProcessBenchmarkConfig =
    'pallet' in palletOrBenchmark
      ? palletOrBenchmark
      : {
          pallet: palletOrBenchmark,
          maxStackHeightMm: MAX_SAFE_STACK_HEIGHT_MM,
          maxPayloadKg: MAX_SAFE_PALLET_PAYLOAD_KG,
          overhangToleranceMm: 0,
          boxGapMm: 0,
          enforceLabelOutward: true,
          blockOverlap: true,
        }

  const pallet = benchmark.pallet
  const maxStackHeightMm = benchmark.maxStackHeightMm ?? MAX_SAFE_STACK_HEIGHT_MM
  const maxPayloadKg = benchmark.maxPayloadKg ?? MAX_SAFE_PALLET_PAYLOAD_KG
  const overhangToleranceMm = benchmark.overhangToleranceMm ?? 0
  const enforceLabelOutward = benchmark.enforceLabelOutward ?? true
  const blockOverlap = benchmark.blockOverlap ?? true

  const outOfBoundsIds = new Set<string>()
  const overlappingIds = new Set<string>()
  const overlapDescriptions: string[] = []
  const inwardLabelIds = new Set<string>()
  const inwardLabelDescriptions: string[] = []

  const maxBoxes = calculateMaxBoxesPerLayer(boxDimensions, pallet)
  const currentBoxesCount = pattern?.placements.length ?? 0
  const isAtCapacity = currentBoxesCount >= maxBoxes

  if (!pattern || !boxDimensions || currentBoxesCount === 0) {
    const boxHeight = boxDimensions?.height ?? 0
    const totalHeight = boxHeight * layerCount
    return {
      outOfBoundsIds,
      overlappingIds,
      overlapDescriptions,
      inwardLabelIds,
      inwardLabelDescriptions,
      maxBoxesPerLayer: maxBoxes,
      isAtCapacity,
      totalHeightMm: totalHeight,
      isHeightExceeded: totalHeight > maxStackHeightMm,
      totalWeightKg: null,
      isWeightExceeded: false,
    }
  }

  // 1. 构建包围盒
  const footprints = pattern.placements.map((p) => calculateBoxFootprint(p, boxDimensions))

  // 2. 检查边界越界 (支持边缘外悬容差 overhangToleranceMm)
  for (const fp of footprints) {
    const tolerance = 0.5 + overhangToleranceMm
    if (
      fp.left < -tolerance ||
      fp.right > pallet.length + tolerance ||
      fp.bottom < -tolerance ||
      fp.top > pallet.width + tolerance
    ) {
      outOfBoundsIds.add(fp.placementId)
    }
  }

  // 3. 检查箱体间碰撞重叠 (如果启用了 blockOverlap)
  if (blockOverlap) {
    const gapThreshold = -0.5 - (benchmark.boxGapMm ?? 0)
    for (let i = 0; i < footprints.length; i++) {
      for (let j = i + 1; j < footprints.length; j++) {
        const a = footprints[i]!
        const b = footprints[j]!
        if (checkFootprintOverlap(a, b, gapThreshold)) {
          overlappingIds.add(a.placementId)
          overlappingIds.add(b.placementId)
          overlapDescriptions.push(`箱位 #${a.sequence} 与 #${b.sequence} 发生重叠碰撞`)
        }
      }
    }
  }

  // 4. 检查外周纸箱标签朝向是否朝外 (如果启用了 enforceLabelOutward)
  if (enforceLabelOutward) {
    for (const fp of footprints) {
      const exposed = getExposedPerimeterDirections(fp, footprints, pallet)
      if (exposed.length === 0) continue // 内部箱位豁免

      const worldDir = getBoxLabelWorldDirection(fp.rotation, fp.labelFace)
      if (!exposed.includes(worldDir)) {
        inwardLabelIds.add(fp.placementId)
        inwardLabelDescriptions.push(`箱位 #${fp.sequence} 处于托盘外周，但标签未朝外（朝向了垛内接触面）`)
      }
    }
  }

  // 5. 总高与总重安全计算 (采用动态 maxStackHeightMm 与 maxPayloadKg)
  const boxHeight = boxDimensions.height ?? 0
  const totalHeightMm = boxHeight * layerCount
  const isHeightExceeded = totalHeightMm > maxStackHeightMm

  const totalBoxes = currentBoxesCount * layerCount
  const totalWeightKg = nominalWeightKg !== null ? nominalWeightKg * totalBoxes : null
  const isWeightExceeded = totalWeightKg !== null && totalWeightKg > maxPayloadKg

  return {
    outOfBoundsIds,
    overlappingIds,
    overlapDescriptions,
    inwardLabelIds,
    inwardLabelDescriptions,
    maxBoxesPerLayer: maxBoxes,
    isAtCapacity,
    totalHeightMm,
    isHeightExceeded,
    totalWeightKg,
    isWeightExceeded,
  }
}

/**
 * 智能寻空位算法：在托盘上寻找下一个能够容纳当前纸箱且不发生重叠的有效可用坐标
 */
export function findNextAvailablePosition(
  existingPlacements: BoxPlacement[],
  boxDimensions: BoxDimensions,
  pallet: PalletDimensions = DEFAULT_PALLET,
  gridStepMm = 10,
): { xMm: number; yMm: number; rotation: 'Deg0' | 'Deg90' } | null {
  const existingFootprints = existingPlacements.map((p) =>
    calculateBoxFootprint(p, boxDimensions),
  )

  // 优先尝试 0° 正向摆放
  const testCandidate = (
    centerX: number,
    centerY: number,
    rotation: 'Deg0' | 'Deg90',
  ): boolean => {
    const isRot = rotation === 'Deg90'
    const len = isRot ? boxDimensions.width : boxDimensions.length
    const wid = isRot ? boxDimensions.length : boxDimensions.width

    // 边界检查
    if (
      centerX - len / 2 < 0 ||
      centerX + len / 2 > pallet.length ||
      centerY - wid / 2 < 0 ||
      centerY + wid / 2 > pallet.width
    ) {
      return false
    }

    const candidateFp: BoxFootprint = {
      placementId: 'temp',
      sequence: 0,
      xMm: centerX,
      yMm: centerY,
      rotation,
      labelFace: 'Front',
      length: len,
      width: wid,
      left: centerX - len / 2,
      right: centerX + len / 2,
      bottom: centerY - wid / 2,
      top: centerY + wid / 2,
    }

    // 重叠碰撞检查
    for (const existing of existingFootprints) {
      if (checkFootprintOverlap(candidateFp, existing, -0.5)) {
        return false
      }
    }

    return true
  }

  // 1. 尝试按网格步长扫描空位 (从左下角往右上角扫描)
  const len0 = boxDimensions.length
  const wid0 = boxDimensions.width

  // 优先沿行扫描
  for (let y = wid0 / 2; y <= pallet.width - wid0 / 2; y += gridStepMm) {
    for (let x = len0 / 2; x <= pallet.length - len0 / 2; x += gridStepMm) {
      if (testCandidate(x, y, 'Deg0')) {
        return { xMm: Math.round(x), yMm: Math.round(y), rotation: 'Deg0' }
      }
    }
  }

  // 2. 若 0° 放不下，尝试 90° 旋转摆放寻找空位
  const len90 = boxDimensions.width
  const wid90 = boxDimensions.length
  for (let y = wid90 / 2; y <= pallet.width - wid90 / 2; y += gridStepMm) {
    for (let x = len90 / 2; x <= pallet.length - len90 / 2; x += gridStepMm) {
      if (testCandidate(x, y, 'Deg90')) {
        return { xMm: Math.round(x), yMm: Math.round(y), rotation: 'Deg90' }
      }
    }
  }

  return null
}

/**
 * 将整层纸箱包围盒对称居中平移对齐至托盘几何中心
 * 遵循工业码垛重心居中与防侧翻第一性原理
 */
export function centerPatternPlacements(
  placements: BoxPlacement[],
  dimensions: BoxDimensions | null,
  pallet: PalletDimensions = DEFAULT_PALLET,
): BoxPlacement[] {
  if (!placements || placements.length === 0 || !dimensions) return placements ?? []

  const footprints = placements.map((p) => calculateBoxFootprint(p, dimensions))
  const minX = Math.min(...footprints.map((f) => f.left))
  const maxX = Math.max(...footprints.map((f) => f.right))
  const minY = Math.min(...footprints.map((f) => f.bottom))
  const maxY = Math.max(...footprints.map((f) => f.top))

  const spanX = maxX - minX
  const spanY = maxY - minY
  const offsetX = (pallet.length - spanX) / 2 - minX
  const offsetY = (pallet.width - spanY) / 2 - minY

  return placements.map((p) => ({
    ...p,
    xMm: Math.round((p.xMm + offsetX) * 10) / 10,
    yMm: Math.round((p.yMm + offsetY) * 10) / 10,
  }))
}
