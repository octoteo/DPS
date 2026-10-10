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
  pallet: PalletDimensions = DEFAULT_PALLET,
): GeometryValidationResult {
  const outOfBoundsIds = new Set<string>()
  const overlappingIds = new Set<string>()
  const overlapDescriptions: string[] = []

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
      maxBoxesPerLayer: maxBoxes,
      isAtCapacity,
      totalHeightMm: totalHeight,
      isHeightExceeded: totalHeight > MAX_SAFE_STACK_HEIGHT_MM,
      totalWeightKg: null,
      isWeightExceeded: false,
    }
  }

  // 1. 构建包围盒
  const footprints = pattern.placements.map((p) => calculateBoxFootprint(p, boxDimensions))

  // 2. 检查边界越界
  for (const fp of footprints) {
    // 托盘物理承载区域为 [0, pallet.length] × [0, pallet.width]
    const tolerance = 0.5 // 0.5mm 浮点容差
    if (
      fp.left < -tolerance ||
      fp.right > pallet.length + tolerance ||
      fp.bottom < -tolerance ||
      fp.top > pallet.width + tolerance
    ) {
      outOfBoundsIds.add(fp.placementId)
    }
  }

  // 3. 检查箱体间碰撞重叠
  for (let i = 0; i < footprints.length; i++) {
    for (let j = i + 1; j < footprints.length; j++) {
      const a = footprints[i]!
      const b = footprints[j]!
      if (checkFootprintOverlap(a, b, -0.5)) {
        overlappingIds.add(a.placementId)
        overlappingIds.add(b.placementId)
        overlapDescriptions.push(`箱位 #${a.sequence} 与 #${b.sequence} 发生重叠碰撞`)
      }
    }
  }

  // 4. 总高与总重安全计算
  const boxHeight = boxDimensions.height ?? 0
  const totalHeightMm = boxHeight * layerCount
  const isHeightExceeded = totalHeightMm > MAX_SAFE_STACK_HEIGHT_MM

  const totalBoxes = currentBoxesCount * layerCount
  const totalWeightKg = nominalWeightKg !== null ? nominalWeightKg * totalBoxes : null
  const isWeightExceeded =
    totalWeightKg !== null && totalWeightKg > MAX_SAFE_PALLET_PAYLOAD_KG

  return {
    outOfBoundsIds,
    overlappingIds,
    overlapDescriptions,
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
