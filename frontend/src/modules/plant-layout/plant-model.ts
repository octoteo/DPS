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
    s2: { x: 625, y: 215, w: 48, h: 48 },
    camera02: { x: 631, y: 226, w: 36, h: 22 },
    mainLift: { x: 673, y: 226, w: 52, h: 60 },
  },
  mainCell: {
    frame: { x: 725, y: 130, w: 796, h: 243 },
    conveyor: { x: 724, y: 236, w: 1005, h: 48 },
    pick1: { x: 758, y: 240, w: 52, h: 36 },
    pick2: { x: 1130, y: 240, w: 52, h: 36 },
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
    { id: 'ROBOT-B', index: 1, x: 1339, label: 'Robot 2' },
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
 * 动态托盘综合业务实体 (聚合基础主数据与实时生产运行态)
 */
export interface DynamicPalletItem {
  id: string // 统一标识符 (如 A01, B01, P01 等)
  code: string // 基础资料托盘编码
  name: string // 托盘名称
  area: string // 所属区域 (如 A区, B区, 人工码垛区)
  status: string // 基础资料主数据状态 (如 Active / Inactive)
  lengthMm: number | null // 物理长度 mm
  widthMm: number | null // 物理宽度 mm
  heightMm: number | null // 物理高度 mm
  maxLoadKg: number | null // 最大载重 kg
  notes: string | null // 备注信息
  // 生产运行态数据
  stationId: string | null // 关联物理工位 ID (如 P01..P20，未绑定为 null)
  state: string // 运行状态 (Empty, Active, Full, Blocked, Unconfigured 等)
  placedCount: number // 当前已码放箱数
  targetCount: number // 目标箱数
  layer: number // 当前层数
  recipeCode: string | null // 绑定配方编码
  recipeName: string | null // 绑定配方名称
  finishedMaterial: string | null // 当前托盘成品
  // 空间几何映射
  geom2d: RectBounds
  world3d: { x: number; y: number; z: number }
}

/**
 * 格式化托盘详情面板数据 (供 2D 与 3D 统一消费，杜绝字段不一致)
 */
export function formatPalletDetailPayload(item: DynamicPalletItem): SelectedObjectPayload {
  const isRunning = item.state === 'Active' || item.state === '码垛中' || item.state === 'Stacking'
  const isFull = item.state === 'Full' || item.state === '满托待取'
  const isFault = item.state === 'Blocked' || item.state === 'Faulted' || item.state === '故障'

  let tone: 'success' | 'warning' | 'danger' | 'info' = 'info'
  let stateText = '空闲就绪'

  if (isFault) {
    tone = 'danger'
    stateText = '故障'
  } else if (isFull) {
    tone = 'success'
    stateText = '满托待取'
  } else if (isRunning) {
    tone = 'warning'
    stateText = '码垛中'
  } else if (!item.stationId || item.state === 'Offline' || item.state === 'Unconfigured') {
    stateText = '未分配工位'
  }

  const dimensions =
    item.lengthMm && item.widthMm && item.heightMm
      ? `${String(item.lengthMm)} × ${String(item.widthMm)} × ${String(item.heightMm)} mm`
      : '未配置规格'
  const maxLoad = item.maxLoadKg ? `${String(item.maxLoadKg)} kg` : '未配置载重'

  const zone =
    item.area.includes('A') || item.code.startsWith('A')
      ? 'A区 (第1~5列 · 1号机械手负责二层)'
      : item.area.includes('B') || item.code.startsWith('B')
        ? 'B区 (第6~10列 · 2号机械手负责一层)'
        : `${item.area || '扩展区'} (人工码垛 / 辅助区)`

  const stationLabel =
    item.name && item.name !== item.code ? `托盘 ${item.code} (${item.name})` : `托盘 ${item.code}`

  return {
    id: item.code,
    kind: 'station',
    label: stationLabel,
    stateTone: tone,
    stateText,
    data: {
      code: item.code,
      stationId: item.stationId || '未分配工位',
      name: item.name,
      area: item.area,
      status: item.status,
      dimensions,
      maxLoad,
      placedCount: item.placedCount,
      targetCount: item.targetCount,
      layer: item.layer,
      recipeCode: item.recipeCode,
      recipeName: item.recipeName,
      finishedMaterial: item.finishedMaterial,
      zone,
    },
  }
}

/**
 * 计算动态托盘在 2D CAD 与 3D 物理空间中的自适应排布坐标
 *
 * 物理与工艺不变量：
 * - A 区 (由 1 号机械手负责，服务二层物流，红框内第 1~5 列上下两排共 10 个工位)：
 *   - 上排 (第 1~5 列)：A01, A02, A03, A04, A05 (CAD P01~P05)
 *   - 下排 (第 1~5 列)：A06, A07, A08, A09, A10 (CAD P11~P15)
 * - B 区 (由 2 号机械手负责，服务一层物流，第 6~10 列上下两排共 10 个工位)：
 *   - 上排 (第 6~10 列)：B01, B02, B03, B04, B05 (CAD P06~P10)
 *   - 下排 (第 6~10 列)：B06, B07, B08, B09, B10 (CAD P16~P20)
 *
 * @param code 托盘编码 (如 A01, A06, B01, B06, C01 等)
 * @param area 所属区域 (A / B / 人工 / 其他)
 * @param index 区域内序号 (0-based)
 * @param globalExtensionIndex 全局扩展区序号，用于彻底杜绝多个不同扩展区首项重叠 (0-based)
 */
export function calculatePalletSpatialLayout(
  code: string,
  area: string,
  index: number,
  globalExtensionIndex = 0,
): { geom2d: RectBounds; world3d: { x: number; y: number; z: number } } {
  const normArea = (area || '').toUpperCase().trim()
  const normCode = (code || '').toUpperCase().trim()
  const cfg = PLANT_CAD_CONFIG.pallet

  // 判断是否属于 A区 (1 号机械手服务域 · 红框内第 1~5 列)
  let pNum: number | null = null
  if (normCode.startsWith('P')) {
    const parsed = Number(normCode.replace(/\D/g, ''))
    if (!Number.isNaN(parsed) && parsed >= 1) pNum = parsed
  }

  const isAreaA =
    normArea === 'A' ||
    normArea === 'A区' ||
    (normCode.startsWith('A') && !normCode.startsWith('A_')) ||
    (pNum !== null && ((pNum >= 1 && pNum <= 5) || (pNum >= 11 && pNum <= 15)))

  // 判断是否属于 B区 (2 号机械手服务域 · 第 6~10 列)
  const isAreaB =
    normArea === 'B' ||
    normArea === 'B区' ||
    (normCode.startsWith('B') && !normCode.startsWith('B_')) ||
    (pNum !== null && ((pNum >= 6 && pNum <= 10) || (pNum >= 16 && pNum <= 20)))

  if (isAreaA) {
    let num = index + 1
    if (normCode.startsWith('A') && !normCode.startsWith('A_')) {
      const parsed = Number(normCode.replace(/\D/g, ''))
      if (!Number.isNaN(parsed) && parsed >= 1) num = parsed
    } else if (pNum !== null) {
      if (pNum >= 1 && pNum <= 5) num = pNum
      else if (pNum >= 11 && pNum <= 15) num = pNum - 5 // P11 -> 6, P15 -> 10
    }

    if (num <= 10) {
      const isTop = num <= 5
      const col = isTop ? num - 1 : num - 6 // 0..4 (第 1~5 列)
      const x2d = cfg.startX + col * cfg.pitchX
      const y2d = isTop ? cfg.topY : cfg.bottomY
      // 3D 坐标：上排 x = -6.4, 下排 x = +6.4; Z 轴在 [-18, -2] (1 号机械手行程区间)
      const x3d = isTop ? -6.4 : 6.4
      const z3d = -18 + col * 4
      return {
        geom2d: { x: x2d, y: y2d, w: cfg.w, h: cfg.h },
        world3d: { x: x3d, y: 0.05, z: z3d },
      }
    }
  }

  if (isAreaB) {
    let num = index + 1
    if (normCode.startsWith('B') && !normCode.startsWith('B_')) {
      const parsed = Number(normCode.replace(/\D/g, ''))
      if (!Number.isNaN(parsed) && parsed >= 1) num = parsed
    } else if (pNum !== null) {
      if (pNum >= 6 && pNum <= 10)
        num = pNum - 5 // P06 -> 1, P10 -> 5
      else if (pNum >= 16 && pNum <= 20) num = pNum - 10 // P16 -> 6, P20 -> 10
    }

    if (num <= 10) {
      const isTop = num <= 5
      const col = isTop ? num - 1 + 5 : num - 6 + 5 // 5..9 (第 6~10 列)
      const x2d = cfg.startX + col * cfg.pitchX
      const y2d = isTop ? cfg.topY : cfg.bottomY
      // 3D 坐标：上排 x = -6.4, 下排 x = +6.4; Z 轴在 [2, 18] (2 号机械手行程区间)
      const x3d = isTop ? -6.4 : 6.4
      const z3d = -18 + col * 4
      return {
        geom2d: { x: x2d, y: y2d, w: cfg.w, h: cfg.h },
        world3d: { x: x3d, y: 0.05, z: z3d },
      }
    }
  }

  // 属于其他扩展区域 (如预留的人工码垛区、C区、D区扩展区，或超过10个的标准托盘如 A11)
  // 采用全局扩展序号排布，彻底消除不同区域首个托盘重叠穿模
  const extCol = globalExtensionIndex % 4
  const extRow = Math.floor(globalExtensionIndex / 4)
  const x2d = 1570 + extCol * 95
  const y2d = 120 + extRow * 90
  // 3D 放置在右翼扩展通道 (x = 11.8)
  const z3d = -16 + globalExtensionIndex * 4.2
  return {
    geom2d: { x: x2d, y: y2d, w: cfg.w, h: cfg.h },
    world3d: { x: 11.8, y: 0.05, z: z3d },
  }
}

/**
 * 计算托盘在 1973×532 CAD 坐标系下的精确几何矩形 (兼容旧接口)
 * @param indexOrId 0..19 (P01..P20) 或编码字符串
 */
export function getPalletGeometry(indexOrId: number | string): RectBounds {
  let num = 1
  if (typeof indexOrId === 'number') {
    num = indexOrId + 1
  } else {
    const parsed = Number(indexOrId.replace(/\D/g, ''))
    if (!Number.isNaN(parsed) && parsed >= 1) {
      num = parsed
    }
  }
  const isTop = num <= 10
  const col = (num - 1) % 10
  const cfg = PLANT_CAD_CONFIG.pallet
  return {
    x: cfg.startX + col * cfg.pitchX,
    y: isTop ? cfg.topY : cfg.bottomY,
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
export type SelectedObjectKind = 'station' | 'equipment' | 'pick' | 'robot' | 'zone' | 'conveyor'

export interface SelectedObjectPayload {
  id: string
  kind: SelectedObjectKind
  label: string
  stateTone?: 'success' | 'warning' | 'danger' | 'info' | undefined
  stateText?: string | undefined
  data?: Record<string, unknown> | undefined
}
