/**
 * 产线数字化统一 CAD 物理锚点模型与几何变换定义
 * 
 * 严格基于 1973 × 532 px 现场图纸数字化锚点 (CAD_ANCHOR_MAP)
 * 2D SVG 与 3D Three.js 场景严格共享同源坐标系，保证图纸与孪生 100% 贴合
 */

export interface RectBounds {
  x: number
  y: number
  w: number
  h: number
}

export const PLANT_CAD_CONFIG = {
  ref: {
    width: 1973,
    height: 532,
    asset: '/assets/plant-layout-reference.png',
  },
  upstream: {
    ng: { x: 118, y: 130, w: 154, h: 45 },
    left: { x: 271, y: 126, w: 47, h: 250 },
    top: { x: 324, y: 49, w: 349, h: 48 },
    right: { x: 624, y: 82, w: 48, h: 199 },
    turn: { x: 271, y: 244, w: 47, h: 38 },
    descLift: { x: 259, y: 290, w: 68, h: 72 },
    infeed: { x: 271, y: 369, w: 47, h: 163 },
    packBuffer: { x: 341, y: 53, w: 55, h: 41 },
    caseSealer: { x: 410, y: 51, w: 91, h: 43 },
    packer: { x: 531, y: 48, w: 71, h: 49 },
    s1: { x: 269, y: 174, w: 50, h: 72 },
    scale01: { x: 276, y: 220, w: 36, h: 20 },
    camera01: { x: 321, y: 201, w: 49, h: 23 },
  },
  diversion: {
    s2: { x: 618, y: 226, w: 58, h: 56 },
    camera02: { x: 626, y: 237, w: 44, h: 24 },
    mainLift: { x: 659, y: 226, w: 65, h: 60 },
  },
  mainCell: {
    frame: { x: 725, y: 130, w: 796, h: 243 },
    conveyor: { x: 724, y: 236, w: 1005, h: 48 },
    pick1: { x: 1138, y: 237, w: 84, h: 21 },
    pick2: { x: 1138, y: 261, w: 84, h: 21 },
    manual: { x: 1558, y: 107, w: 415, h: 238 },
  },
  pallet: {
    startX: 754,
    pitchX: 74.5,
    w: 60,
    h: 72,
    topY: 151,
    bottomY: 288,
    count: 20,
  },
  robots: [
    { id: 'ROBOT-A', index: 0, x: 966, label: 'Robot 1' },
    { id: 'ROBOT-B', index: 1, x: 1375, label: 'Robot 2' },
  ],
} as const

/**
 * 2D 视口聚焦区域定义
 */
export type FocusZone = 'all' | 's1' | 's2' | 'core'

export const FOCUS_VIEWBOX: Record<FocusZone, string> = {
  all: '0 0 1973 532',
  s1: '78 28 650 430',
  s2: '540 170 310 230',
  core: '690 72 1283 330',
}

/**
 * 计算托盘在 1973×532 CAD 坐标系下的精确几何矩形
 * @param index 0..19 (P01..P20)
 */
export function getPalletGeometry(indexOrId: number | string): RectBounds {
  let num = 1
  if (typeof indexOrId === 'number') {
    num = indexOrId + 1
  } else {
    const parsed = Number(indexOrId.replace(/\D/g, ''))
    if (!Number.isNaN(parsed) && parsed >= 1 && parsed <= 20) {
      num = parsed
    }
  }
  const top = num <= 10
  const col = (num - 1) % 10
  const cfg = PLANT_CAD_CONFIG.pallet
  return {
    x: cfg.startX + col * cfg.pitchX,
    y: top ? cfg.topY : cfg.bottomY,
    w: cfg.w,
    h: cfg.h,
  }
}

/**
 * CAD 坐标转 Three.js 世界坐标 (单位: 米/标准化比例)
 */
export function cadToWorldX(cadX: number): number {
  return (cadX - 986.5) / 48
}

export function cadToWorldZ(cadY: number): number {
  return (266 - cadY) / 48
}

export function cadScale(pixelVal: number): number {
  return pixelVal / 48
}

/**
 * 设备对象统一类型
 */
export type SelectedObjectKind =
  | 'station'
  | 'equipment'
  | 'pick'
  | 'robot'
  | 'zone'
  | 'conveyor'

export interface SelectedObjectPayload {
  id: string
  kind: SelectedObjectKind
  label: string
  stateTone?: 'success' | 'warning' | 'danger' | 'info' | undefined
  stateText?: string | undefined
  data?: Record<string, unknown> | undefined
}
