/**
 * 产线 3D 空间数字孪生实时监控引擎 (100% 严格参考原型 V2.6 机械建模版)
 *
 * 完全参考 DPS V2.6 工业级机械孪生建模与空间比例：
 * 1. 场景尺寸：30m × 50m 环氧地坪，两侧 2.1m 宽绿色安全人行通道标线；
 * 2. 中央主输送线：宽 2.9m，长 46m，暗色外框 + 黑色皮带 + 45 根高光圆柱不锈钢旋转滚筒群 + 支撑支腿与横向拉撑；
 * 3. 工业电气前处理：主控电柜 (带操作触控屏)、入口扫码器立柱与工业相机；
 * 4. 重型龙门主框架：两侧纵向导轨大梁 (长 46m，高 8.55m)、5 对承重金属大立柱与地脚法兰、前后联接大梁 (跨度 21.3m)；
 * 5. 20 个对称托盘工位：左侧 L01~L10 (对应 P01~P10)，右侧 R01~R10 (对应 P11~P20)；
 *    每个工位具备状态发光底板、3 根实木板条 (PALLET-SLAT)、3 根横垫块 (PALLET-BASE) 及堆叠瓦楞纸箱 (带明黄封箱胶带与白色条码贴纸)；
 * 6. 抓取位 1 与 2：分别位于 z = -4 与 z = 4，带有就绪抓取箱；
 * 7. 双龙门机器人机械臂机构：20.1m 黄色行进横梁、两端驱动电机、行走小车、精磨升降立轴、机械爪具基座与 6 橡胶吸盘阵列；
 * 8. 四周安全围栏与输送线上 4 个在途流动纸箱动画；
 * 9. 支持生产视角、顶视、前视、侧视及复位，支持深浅色工业主题热切换与对象拾取。
 */

import * as THREE from 'three'
import type { SelectedObjectKind, SelectedObjectPayload } from './plant-model'

export interface PlantScene3DOptions {
  theme?: 'dark' | 'light' | undefined
  onSelect?: ((target: SelectedObjectPayload | null) => void) | undefined
  onHover?: ((target: SelectedObjectPayload | null) => void) | undefined
}

export interface Station3DState {
  id: string
  state: string
  placedCount: number
  layer: number | null
}

/**
 * 3D 动态托盘实体接口 (支持基础资料尺寸与空间坐标)
 */
export interface DynamicPallet3D {
  id: string
  code: string
  name?: string | undefined
  area?: string | undefined
  lengthMm?: number | null | undefined
  widthMm?: number | null | undefined
  heightMm?: number | null | undefined
  maxLoadKg?: number | null | undefined
  status?: string | undefined
  state: string
  placedCount: number
  targetCount?: number | undefined
  layer: number | null
  recipeCode?: string | null | undefined
  recipeName?: string | null | undefined
  finishedMaterial?: string | null | undefined
  worldPosition?: [number, number, number] | undefined
  detailPayload?: SelectedObjectPayload | undefined
}

interface PalletNodeEntry {
  id: string
  stationMesh: THREE.Mesh
  slats: THREE.Mesh[]
  bases: THREE.Mesh[]
  boxGroup: THREE.Group
}

interface MeshUserData {
  id: string
  kind: SelectedObjectKind
  payload: SelectedObjectPayload
}

interface RobotMeshNodes {
  beam: THREE.Mesh
  motorL: THREE.Mesh
  motorR: THREE.Mesh
  car: THREE.Mesh
  mast: THREE.Mesh
  grip: THREE.Mesh
  cups: THREE.Mesh[]
  baseZ: number
  idx: number
}

interface FlowCartonNode {
  box: THREE.Mesh
  tape: THREE.Mesh
  z: number
}

export class PlantScene3D {
  public static isSupported(): boolean {
    try {
      const c = document.createElement('canvas')
      const gl = c.getContext('webgl') || c.getContext('experimental-webgl')
      return gl !== null
    } catch {
      return false
    }
  }

  private canvas: HTMLCanvasElement
  private renderer!: THREE.WebGLRenderer
  private scene!: THREE.Scene
  private camera!: THREE.PerspectiveCamera
  private raycaster = new THREE.Raycaster()
  private pointer = new THREE.Vector2()

  private interactiveObjects: THREE.Mesh[] = []
  private objectMap = new Map<string, { mesh: THREE.Mesh; payload: SelectedObjectPayload }>()
  private stationBoxGroups = new Map<string, THREE.Group>()
  private palletNodeMap = new Map<string, PalletNodeEntry>()
  private rollers: THREE.Mesh[] = []

  // 复用几何体单例
  private sharedBoxGeo = new THREE.BoxGeometry(0.84, 0.69, 1.16)
  private sharedTapeGeo = new THREE.BoxGeometry(0.12, 0.015, 1.17)
  private sharedLabelGeo = new THREE.BoxGeometry(0.018, 0.26, 0.48)
  private sharedSlatGeo = new THREE.BoxGeometry(3.05, 0.18, 0.42)
  private sharedBaseGeo = new THREE.BoxGeometry(0.35, 0.22, 3.0)

  // 机器人与流动纸箱
  private robotNodes: RobotMeshNodes[] = []
  private flowCartons: FlowCartonNode[] = []

  private animFrameId: number | null = null
  private isDestroyed = false

  // 相机控制参数 (100% 严格对齐 V2.6 原型预设)
  private yaw = 0.68
  private pitch = 0.48
  private distance = 44
  private target = new THREE.Vector3(0, 3, 0)
  private isDragging = false
  private hasMoved = false
  private lastPointerX = 0
  private lastPointerY = 0
  private pointerDownTime = 0

  private theme: 'dark' | 'light'
  private onSelect: ((target: SelectedObjectPayload | null) => void) | undefined
  private onHover: ((target: SelectedObjectPayload | null) => void) | undefined

  private selectedMesh: THREE.Mesh | null = null
  private hoveredMesh: THREE.Mesh | null = null

  // 严格映射 2.6 原型的 PBR 工业级标准材质
  private materials!: {
    floor: THREE.MeshStandardMaterial
    aisle: THREE.MeshStandardMaterial
    steel: THREE.MeshStandardMaterial
    dark: THREE.MeshStandardMaterial
    black: THREE.MeshStandardMaterial
    paint: THREE.MeshStandardMaterial
    red: THREE.MeshStandardMaterial
    gold: THREE.MeshStandardMaterial
    carton: THREE.MeshStandardMaterial
    cartonTop: THREE.MeshStandardMaterial
    label: THREE.MeshStandardMaterial
    wood: THREE.MeshStandardMaterial
    rubber: THREE.MeshStandardMaterial
    blue: THREE.MeshStandardMaterial
    green: THREE.MeshStandardMaterial
    fence: THREE.MeshStandardMaterial
    screen: THREE.MeshStandardMaterial
  }

  constructor(canvas: HTMLCanvasElement, options: PlantScene3DOptions = {}) {
    this.canvas = canvas
    this.theme = options.theme ?? 'light'
    this.onSelect = options.onSelect
    this.onHover = options.onHover

    this.initRenderer()
    this.initScene()
    this.initLights()
    this.initMaterials()
    this.buildWorld()
    this.bindEvents()
    this.handleResize()
    this.startLoop()
  }

  private initRenderer(): void {
    this.renderer = new THREE.WebGLRenderer({
      canvas: this.canvas,
      antialias: true,
      alpha: false,
      preserveDrawingBuffer: true,
      powerPreference: 'high-performance',
    })
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2))
    this.renderer.outputColorSpace = THREE.SRGBColorSpace
    this.renderer.shadowMap.enabled = false
  }

  private initScene(): void {
    this.scene = new THREE.Scene()
    const bgColor = this.theme === 'dark' ? 0x13171a : 0xe0dcd4
    this.scene.background = new THREE.Color(bgColor)
    this.scene.fog = new THREE.Fog(bgColor, 50, 160)

    const aspect = this.canvas.clientWidth / Math.max(1, this.canvas.clientHeight)
    this.camera = new THREE.PerspectiveCamera(45, aspect, 0.1, 250)
    this.updateCameraTransform()
  }

  private initLights(): void {
    const hemi = new THREE.HemisphereLight(0xffffff, 0x54585c, 1.6)
    this.scene.add(hemi)

    const sun = new THREE.DirectionalLight(0xffffff, 1.8)
    sun.position.set(-18, 32, 22)
    this.scene.add(sun)

    const fill = new THREE.DirectionalLight(0xcde0ee, 0.8)
    fill.position.set(20, 16, -18)
    this.scene.add(fill)
  }

  private initMaterials(): void {
    const floorColor = this.theme === 'dark' ? 0x252a2e : 0xd7d4cd
    this.materials = {
      floor: new THREE.MeshStandardMaterial({
        color: floorColor,
        roughness: 0.9,
        metalness: 0.02,
      }),
      aisle: new THREE.MeshStandardMaterial({
        color: 0x3aa65c,
        roughness: 0.82,
        metalness: 0.02,
        transparent: true,
        opacity: 0.86,
      }),
      steel: new THREE.MeshStandardMaterial({
        color: 0x9da8ad,
        roughness: 0.3,
        metalness: 0.78,
      }),
      dark: new THREE.MeshStandardMaterial({
        color: 0x303940,
        roughness: 0.38,
        metalness: 0.68,
      }),
      black: new THREE.MeshStandardMaterial({
        color: 0x202529,
        roughness: 0.78,
        metalness: 0.08,
      }),
      paint: new THREE.MeshStandardMaterial({
        color: 0xc4c8c9,
        roughness: 0.34,
        metalness: 0.46,
      }),
      red: new THREE.MeshStandardMaterial({
        color: 0xc8000f,
        roughness: 0.28,
        metalness: 0.18,
        emissive: new THREE.Color(0x330000),
      }),
      gold: new THREE.MeshStandardMaterial({
        color: 0xb8860b,
        roughness: 0.32,
        metalness: 0.34,
        emissive: new THREE.Color(0x1a1200),
      }),
      carton: new THREE.MeshStandardMaterial({
        color: 0xc99357,
        roughness: 0.72,
        metalness: 0.02,
      }),
      cartonTop: new THREE.MeshStandardMaterial({
        color: 0xe0be79,
        roughness: 0.68,
        metalness: 0.01,
      }),
      label: new THREE.MeshStandardMaterial({
        color: 0xf4eee0,
        roughness: 0.8,
        metalness: 0.01,
      }),
      wood: new THREE.MeshStandardMaterial({
        color: 0x8e6841,
        roughness: 0.76,
        metalness: 0.02,
      }),
      rubber: new THREE.MeshStandardMaterial({
        color: 0x25292c,
        roughness: 0.85,
        metalness: 0.02,
      }),
      blue: new THREE.MeshStandardMaterial({
        color: 0x3e7ea7,
        roughness: 0.38,
        metalness: 0.2,
      }),
      green: new THREE.MeshStandardMaterial({
        color: 0x2f855a,
        roughness: 0.32,
        metalness: 0.08,
        emissive: new THREE.Color(0x0a1f14),
      }),
      fence: new THREE.MeshStandardMaterial({
        color: 0x6f777b,
        roughness: 0.48,
        metalness: 0.45,
        transparent: true,
        opacity: 0.48,
      }),
      screen: new THREE.MeshStandardMaterial({
        color: 0x183c4c,
        roughness: 0.25,
        metalness: 0.05,
        emissive: new THREE.Color(0x0c1e26),
      }),
    }
  }

  private addBox(
    id: string,
    kind: SelectedObjectKind,
    pos: [number, number, number],
    size: [number, number, number],
    mat: THREE.Material,
    payload?: Partial<SelectedObjectPayload>,
  ): THREE.Mesh {
    const geo = new THREE.BoxGeometry(size[0], size[1], size[2])
    const mesh = new THREE.Mesh(geo, mat)
    mesh.position.set(pos[0], pos[1], pos[2])
    mesh.name = id

    const fullPayload: SelectedObjectPayload = {
      id,
      kind,
      label: payload?.label || id,
      stateTone: payload?.stateTone,
      stateText: payload?.stateText,
      data: payload?.data,
    }

    const userData: MeshUserData = { id, kind, payload: fullPayload }
    mesh.userData = userData

    this.scene.add(mesh)
    this.objectMap.set(id, { mesh, payload: fullPayload })

    if (
      kind !== 'zone' &&
      !id.startsWith('FENCE') &&
      !id.startsWith('STRUCTURE') &&
      !id.startsWith('ROLLER')
    ) {
      this.interactiveObjects.push(mesh)
    }

    return mesh
  }

  private addCylinder(
    id: string,
    pos: [number, number, number],
    r: number,
    len: number,
    mat: THREE.Material,
    axis: 'x' | 'y' | 'z' = 'x',
  ): THREE.Mesh {
    const geo = new THREE.CylinderGeometry(r, r, len, 16)
    const mesh = new THREE.Mesh(geo, mat)
    mesh.position.set(pos[0], pos[1], pos[2])
    mesh.name = id

    if (axis === 'x') {
      mesh.rotation.z = Math.PI / 2
    } else if (axis === 'z') {
      mesh.rotation.x = Math.PI / 2
    }

    this.scene.add(mesh)
    return mesh
  }

  /**
   * 严格按照 V2.6 原型构建三维工业孪生场景
   */
  private buildWorld(): void {
    const M = this.materials

    // 1. 环氧树脂地坪与两侧安全通道 (30m × 50m)
    this.addBox('GROUND', 'zone', [0, -0.15, 0], [30, 0.3, 50], M.floor, { label: '环氧地坪' })
    this.addBox('AISLE-L', 'zone', [-13.3, 0.01, 0], [2.1, 0.035, 48], M.aisle, {
      label: '安全人行通道 · 左',
    })
    this.addBox('AISLE-R', 'zone', [13.3, 0.01, 0], [2.1, 0.035, 48], M.aisle, { label: '安全人行通道 · 右' })

    // 2. 中央主输送线金属框架与输送带 (长 46m)
    this.addBox('CONVEYOR-FRAME', 'conveyor', [0, 0.55, 0], [2.9, 0.42, 46], M.dark, {
      id: 'CONVEYOR-MAIN',
      label: '中央主输送线 (46m)',
      stateTone: 'success',
      stateText: '运行中',
    })
    this.addBox('CONVEYOR-BELT', 'conveyor', [0, 0.86, 0], [2.35, 0.12, 45.5], M.rubber, {
      label: '中央输送带表面',
    })

    // 3. 密集旋转不锈钢滚筒群 (每隔 1.05m 一根圆柱滚筒，长 2.25m，半径 0.06m)
    for (let z = -22; z <= 22; z += 1.05) {
      const roller = this.addCylinder(`ROLLER-${z.toFixed(2)}`, [0, 1.0, z], 0.06, 2.25, M.steel, 'x')
      this.rollers.push(roller)
    }

    // 4. 输送线立腿支架与横撑 (每隔 3.3m 一对支撑支架)
    for (let z = -21; z <= 21; z += 3.3) {
      for (const x of [-1.2, 1.2]) {
        this.addBox(
          `STRUCTURE-CV-LEG-${x.toFixed(1)}-${z.toFixed(1)}`,
          'zone',
          [x, 0.16, z],
          [0.16, 0.95, 0.16],
          M.dark,
        )
      }
      this.addBox(`STRUCTURE-CV-CROSS-${z.toFixed(1)}`, 'zone', [0, 0.28, z], [2.65, 0.14, 0.18], M.dark)
    }

    // 5. 前端工业电气设施：主控电柜与入口扫码器立柱
    this.addBox('CABINET-01', 'equipment', [-3.0, 1.15, -22], [1.45, 2.3, 0.85], M.paint, {
      id: 'CABINET-01',
      label: '主控电控柜 · ROBOT-01',
      stateTone: 'success',
      stateText: '在线',
    })
    this.addBox('CABINET-SCREEN', 'equipment', [-2.98, 1.45, -21.54], [0.62, 0.42, 0.035], M.screen, {
      label: '工控操作屏 HMI',
    })
    this.addBox('STRUCTURE-SCANNER-POST', 'zone', [2.2, 1.4, -21], [0.16, 2.8, 0.16], M.dark)
    this.addBox('SCANNER', 'equipment', [2.2, 2.65, -20.8], [0.55, 0.32, 0.42], M.blue, {
      id: 'SCANNER',
      label: '入口条码扫描相机 (CAM-01)',
      stateTone: 'success',
      stateText: '正常在线',
    })

    // 6. 码垛龙门主框架：两侧黄色导轨梁与通天大立柱 (跨度 20.8m，长 46m，高 8.55m)
    for (const x of [-10.4, 10.4]) {
      this.addBox(`STRUCTURE-RAIL-${String(x)}`, 'zone', [x, 8.55, 0], [0.48, 0.55, 46], M.dark)
      for (const z of [-22, -11, 0, 11, 22]) {
        this.addBox(
          `STRUCTURE-COL-${String(x)}-${String(z)}`,
          'zone',
          [x, 4.2, z],
          [0.58, 8.4, 0.58],
          M.paint,
        )
        this.addBox(
          `STRUCTURE-FOOT-${String(x)}-${String(z)}`,
          'zone',
          [x, 0.08, z],
          [1.0, 0.16, 1.0],
          M.dark,
        )
      }
    }
    for (const z of [-22, 22]) {
      this.addBox(`STRUCTURE-END-BEAM-${String(z)}`, 'zone', [0, 8.65, z], [21.3, 0.52, 0.62], M.paint)
    }

    // 7. 初始 20 个标准托盘阵列
    // A 区 (红框内第 1~5 列上下两排共 10 个工位): 上排 A01~A05 (x=-6.4, z=-18~-2)，下排 A06~A10 (x=+6.4, z=-18~-2)
    // B 区 (右侧第 6~10 列上下两排共 10 个工位): 上排 B01~B05 (x=-6.4, z=+2~+18)，下排 B06~B10 (x=+6.4, z=+2~+18)
    for (let i = 0; i < 20; i++) {
      const isAreaA = i < 10
      const subIdx = isAreaA ? i : i - 10 // 0..9
      const isTop = subIdx < 5
      const colInArea = isTop ? subIdx : subIdx - 5 // 0..4
      const globalCol = isAreaA ? colInArea : colInArea + 5 // 0..9

      const x = isTop ? -6.4 : 6.4
      const z = -18 + globalCol * 4
      const numStr = String(subIdx + 1).padStart(2, '0')
      const code = isAreaA ? `A${numStr}` : `B${numStr}`

      this.createPalletNode(code, `托盘 ${code}`, [x, 0.05, z], {
        code,
        name: `托盘 ${code}`,
        col: globalCol + 1,
        side: isAreaA ? 'A区 (1号机械手负责二层 · 第1~5列)' : 'B区 (2号机械手负责一层 · 第6~10列)',
      })
    }

    // 8. 机械手取料位：抓取点 1 (第 1 列 · 二层) 与 抓取点 2 (第 6 列 · 一层)
    const pickConfigs = [
      {
        id: 'PICK-1',
        z: -18,
        y: 1.35,
        label: '抓取点 1 (第 1 列 · 二层)',
        mat: M.blue,
        boxY: 1.88,
        tapeY: 2.375,
        payload: {
          id: 'PICK-1',
          code: 'PICK-1',
          label: '抓取点 1 (二层物流 · 1号机械手)',
          stateTone: 'info' as const,
          stateText: '二层取料工位 · 就绪',
          data: {
            code: 'PICK-1',
            level: '二层 (高位物流)',
            robot: '码垛机械手 1 号 (负责二层)',
            scope: 'A 区全部托盘 (A01~A10)',
            position: '第 1 列输送线 (A01/B01 轴线)',
            calculation: '二层纸箱到位后触发1号机械手抓取计算',
            task: '托盘 A02 · 第 2 层 / 箱号 5',
            flow: '二层物流 → 1号机械手抓取码放',
          },
        },
      },
      {
        id: 'PICK-2',
        z: 2,
        y: 1.05,
        label: '抓取点 2 (第 6 列 · 一层)',
        mat: M.gold,
        boxY: 1.58,
        tapeY: 2.075,
        payload: {
          id: 'PICK-2',
          code: 'PICK-2',
          label: '抓取点 2 (一层物流 · 2号机械手)',
          stateTone: 'warning' as const,
          stateText: '一层取料工位 · 就绪',
          data: {
            code: 'PICK-2',
            level: '一层 (低位物流)',
            robot: '码垛机械手 2 号 (负责一层)',
            scope: 'B 区全部托盘 (B01~B10)',
            position: '第 6 列输送线 (A06/B06 轴线)',
            calculation: '一层纸箱到位后触发2号机械手抓取计算',
            task: '托盘 B03 · 第 1 层 / 箱号 8',
            flow: '一层物流 → 2号机械手抓取码放',
          },
        },
      },
    ]

    pickConfigs.forEach((pc) => {
      this.addBox(pc.id, 'pick', [0, pc.y, pc.z], [3.25, 0.28, 2.35], pc.mat, pc.payload)

      const pickBox = new THREE.Mesh(new THREE.BoxGeometry(1.08, 0.98, 1.42), M.carton)
      pickBox.position.set(0, pc.boxY, pc.z)
      this.scene.add(pickBox)

      const pickTape = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.018, 1.44), M.cartonTop)
      pickTape.position.set(0, pc.tapeY, pc.z)
      this.scene.add(pickTape)
    })

    // 9. 双龙门码垛机械手 (1号机负责二层/A区，2号机负责一层/B区)
    const robots = [
      {
        id: 'ROBOT-A',
        label: '码垛机械手 1 号 (负责二层 · A区)',
        z: -10,
        idx: 0,
        payload: {
          id: 'ROBOT-A',
          label: '码垛机械手 1 号 (负责二层 · A区)',
          stateTone: 'info' as const,
          stateText: '负责二层 · 运行就绪',
          data: {
            robot: '码垛机械手 1 号',
            duty: '负责二层',
            scope: '服务 A 区全部托盘 (A01~A10)',
            pickPoint: '抓取点 1 (第 1 列 · 二层)',
            gripper: '6吸盘真空机械爪',
          },
        },
      },
      {
        id: 'ROBOT-B',
        label: '码垛机械手 2 号 (负责一层 · B区)',
        z: 8,
        idx: 1,
        payload: {
          id: 'ROBOT-B',
          label: '码垛机械手 2 号 (负责一层 · B区)',
          stateTone: 'warning' as const,
          stateText: '负责一层 · 运行就绪',
          data: {
            robot: '码垛机械手 2 号',
            duty: '负责一层',
            scope: '服务 B 区全部托盘 (B01~B10)',
            pickPoint: '抓取点 2 (第 6 列 · 一层)',
            gripper: '6吸盘真空机械爪',
          },
        },
      },
    ]

    robots.forEach((r) => {
      // 跨度 20.1m 黄色行进横梁
      const beam = this.addBox(r.id, 'robot', [0, 8.15, r.z], [20.1, 0.62, 0.82], M.gold, r.payload)

      // 两端驱动电机
      const motorL = this.addBox(
        `STRUCTURE-MOTOR-L-${r.id}`,
        'zone',
        [-8.8, 8.38, r.z],
        [0.85, 0.55, 0.85],
        M.dark,
      )
      const motorR = this.addBox(
        `STRUCTURE-MOTOR-R-${r.id}`,
        'zone',
        [8.8, 8.38, r.z],
        [0.85, 0.55, 0.85],
        M.dark,
      )

      // 行走小车
      const car = this.addBox(`STRUCTURE-CAR-${r.id}`, 'zone', [0, 7.82, r.z], [2.1, 0.72, 1.25], M.dark)

      // 精磨升降立轴
      const mast = this.addBox(`STRUCTURE-MAST-${r.id}`, 'zone', [0, 5.45, r.z], [0.66, 4.8, 0.66], M.paint)

      // 机械爪具基座
      const grip = this.addBox(`STRUCTURE-GRIP-${r.id}`, 'zone', [0, 3.05, r.z], [2.05, 0.32, 1.55], M.dark)

      // 6 个圆柱橡胶吸盘 (3×2 矩阵)
      const cups: THREE.Mesh[] = []
      for (const sx of [-0.7, 0, 0.7]) {
        for (const sz of [-0.45, 0.45]) {
          const cup = this.addCylinder(
            `STRUCTURE-CUP-${r.id}-${String(sx)}-${String(sz)}`,
            [sx, 2.78, r.z + sz],
            0.11,
            0.28,
            M.rubber,
            'y',
          )
          cups.push(cup)
        }
      }

      this.robotNodes.push({
        beam,
        motorL,
        motorR,
        car,
        mast,
        grip,
        cups,
        baseZ: r.z,
        idx: r.idx,
      })
    })

    // 10. 四周金属安全防护栅栏 (两侧 x = -11.8 与 11.8)
    for (const x of [-11.8, 11.8]) {
      for (let z = -20; z <= 20; z += 4) {
        this.addBox(
          `STRUCTURE-FENCE-${String(x)}-${String(z)}`,
          'zone',
          [x, 1.1, z],
          [0.08, 2.2, 3.7],
          M.fence,
        )
      }
    }

    // 11. 输送线上 4 个在途流动纸箱 (带封箱胶带)
    for (let i = 0; i < 4; i++) {
      const z = -20 + i * 6.5
      const box = new THREE.Mesh(new THREE.BoxGeometry(1.05, 0.9, 1.35), M.carton)
      box.position.set(0, 1.48, z)
      this.scene.add(box)

      const tape = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.015, 1.36), M.cartonTop)
      tape.position.set(0, 1.935, z)
      this.scene.add(tape)

      this.flowCartons.push({ box, tape, z })
    }
  }

  /**
   * 动态创建单个托盘 3D 节点组 (包含发光基座、实木面板条、垫块与料箱堆叠组)
   */
  public createPalletNode(
    id: string,
    label: string,
    position: [number, number, number],
    data?: Record<string, unknown>,
  ): PalletNodeEntry {
    const M = this.materials
    const [x, y, z] = position
    const meshKey = `STATION-${id}`

    // 1. 发光底板
    const stationMesh = this.addBox(meshKey, 'station', [x, y, z], [3.45, 0.1, 3.55], M.wood, {
      id,
      label,
      stateTone: 'info',
      stateText: '空闲就绪',
      data: data ?? {},
    })

    // 2. 实木板条 (PALLET-SLAT)
    const slats: THREE.Mesh[] = []
    for (const zz of [-1.15, 0, 1.15]) {
      const slat = new THREE.Mesh(this.sharedSlatGeo, M.wood)
      slat.position.set(x, 0.25, z + zz)
      this.scene.add(slat)
      slats.push(slat)
    }

    // 3. 托盘底座垫块 (PALLET-BASE)
    const bases: THREE.Mesh[] = []
    for (const xx of [-1.15, 0, 1.15]) {
      const base = new THREE.Mesh(this.sharedBaseGeo, M.wood)
      base.position.set(x + xx, 0.1, z)
      this.scene.add(base)
      bases.push(base)
    }

    // 4. 料箱堆叠独立节点组
    const boxGroup = new THREE.Group()
    boxGroup.position.set(x, 0, z)
    this.scene.add(boxGroup)
    this.stationBoxGroups.set(id, boxGroup)

    const entry: PalletNodeEntry = {
      id,
      stationMesh,
      slats,
      bases,
      boxGroup,
    }
    this.palletNodeMap.set(id, entry)
    return entry
  }

  /**
   * 动态销毁并清理单个托盘节点
   */
  public removePalletNode(id: string): void {
    const entry = this.palletNodeMap.get(id)
    if (!entry) return
    const meshKey = `STATION-${id}`

    this.scene.remove(entry.stationMesh)
    for (const s of entry.slats) this.scene.remove(s)
    for (const b of entry.bases) this.scene.remove(b)
    while (entry.boxGroup.children.length > 0) {
      const c = entry.boxGroup.children[0]
      if (!c) break
      entry.boxGroup.remove(c)
    }
    this.scene.remove(entry.boxGroup)

    const idx = this.interactiveObjects.indexOf(entry.stationMesh)
    if (idx !== -1) this.interactiveObjects.splice(idx, 1)
    this.objectMap.delete(meshKey)
    this.stationBoxGroups.delete(id)
    this.palletNodeMap.delete(id)
  }

  /**
   * 动态托盘全生命周期同步 (受基础资料主数据与实时生产运行态双重驱动)
   */
  public updatePallets(pallets: DynamicPallet3D[]): void {
    const M = this.materials
    const activeIds = new Set<string>()

    for (let i = 0; i < pallets.length; i++) {
      const p = pallets[i]
      if (!p) continue
      const id = p.id || p.code
      activeIds.add(id)

      let entry = this.palletNodeMap.get(id)
      let pos: [number, number, number] = p.worldPosition || [0, 0.05, 0]
      if (!p.worldPosition) {
        const normArea = (p.area || '').toUpperCase().trim()
        const normCode = (p.code || id).toUpperCase().trim()
        const isAreaA = normArea === 'A' || normArea === 'A区' || normCode.startsWith('A') || i < 10
        const subIdx = isAreaA ? i % 10 : i % 10
        const isTop = subIdx < 5
        const colInArea = isTop ? subIdx : subIdx - 5
        const globalCol = isAreaA ? colInArea : colInArea + 5
        const x = isTop ? -6.4 : 6.4
        const z = -18 + globalCol * 4
        pos = [x, 0.05, z]
      }

      const dimensions =
        p.lengthMm && p.widthMm && p.heightMm
          ? `${String(p.lengthMm)} × ${String(p.widthMm)} × ${String(p.heightMm)} mm`
          : '未配置规格'
      const maxLoad = p.maxLoadKg ? `${String(p.maxLoadKg)} kg` : '未配置载重'
      const stationId = (p.detailPayload?.data?.stationId as string) || p.code
      const zone = (p.detailPayload?.data?.zone as string) || (p.area ? `${p.area}区` : '未分配')

      if (!entry) {
        // 动态新增托盘节点
        entry = this.createPalletNode(id, p.detailPayload?.label || p.name || `托盘 ${p.code}`, pos, {
          code: p.code,
          stationId,
          name: p.name,
          area: p.area,
          lengthMm: p.lengthMm,
          widthMm: p.widthMm,
          heightMm: p.heightMm,
          maxLoadKg: p.maxLoadKg,
          status: p.status,
          dimensions,
          maxLoad,
          zone,
          placedCount: p.placedCount,
          targetCount: p.targetCount ?? 30,
          layer: p.layer,
          recipeCode: p.recipeCode,
          recipeName: p.recipeName,
          finishedMaterial: p.finishedMaterial,
        })
      } else {
        // 已有托盘节点：同步更新物理空间位置，防止列表排序或增删导致位置错位
        const [x, y, z] = pos
        entry.stationMesh.position.set(x, y, z)
        for (let sIdx = 0; sIdx < entry.slats.length; sIdx++) {
          const zz = sIdx === 0 ? -1.15 : sIdx === 1 ? 0 : 1.15
          entry.slats[sIdx]?.position.set(x, 0.25, z + zz)
        }
        for (let bIdx = 0; bIdx < entry.bases.length; bIdx++) {
          const xx = bIdx === 0 ? -1.15 : bIdx === 1 ? 0 : 1.15
          entry.bases[bIdx]?.position.set(x + xx, 0.1, z)
        }
        entry.boxGroup.position.set(x, 0, z)
      }

      // 更新状态颜色与详情载荷
      const isRunning = p.state === 'Active' || p.state === '码垛中' || p.state === 'Stacking'
      const isFull = p.state === 'Full' || p.state === '满托待取'
      const isFault = p.state === 'Blocked' || p.state === 'Faulted' || p.state === '故障'

      const item = this.objectMap.get(`STATION-${id}`)
      if (item) {
        let tone: 'success' | 'warning' | 'danger' | 'info' = 'info'
        let stateText = '空闲就绪'
        if (isFault) {
          item.mesh.material = M.red
          tone = 'danger'
          stateText = '故障'
        } else if (isFull) {
          item.mesh.material = M.green
          tone = 'success'
          stateText = '满托待取'
        } else if (isRunning) {
          item.mesh.material = M.gold
          tone = 'warning'
          stateText = '码垛中'
        } else {
          item.mesh.material = M.wood
          tone = 'info'
          stateText = p.detailPayload?.stateText || '空闲就绪'
        }

        if (p.detailPayload) {
          // 直接采用 2D/3D 共享统一格式化载荷，彻底解决字段缺失问题
          item.payload = {
            ...p.detailPayload,
            stateTone: tone,
            stateText,
          }
        } else {
          item.payload.label = p.name ? `${p.name} (${p.code})` : `托盘 ${p.code}`
          item.payload.stateTone = tone
          item.payload.stateText = stateText
          item.payload.data = {
            ...item.payload.data,
            code: p.code,
            stationId,
            name: p.name,
            area: p.area,
            status: p.status,
            dimensions,
            maxLoad,
            zone,
            placedCount: p.placedCount,
            targetCount: p.targetCount ?? 30,
            layer: p.layer,
            recipeCode: p.recipeCode,
            recipeName: p.recipeName,
            finishedMaterial: p.finishedMaterial,
          }
        }
      }

      // 更新立体纸箱堆叠
      const boxGroup = entry.boxGroup
      while (boxGroup.children.length > 0) {
        const child = boxGroup.children[0]
        if (!child) break
        boxGroup.remove(child)
      }

      if (p.placedCount > 0) {
        const layers = Math.min(Math.max(1, p.layer ?? 1), 4)
        const boxesPerLayer = Math.min(6, Math.max(1, Math.ceil(p.placedCount / Math.max(1, layers))))

        for (let l = 0; l < layers; l++) {
          for (let b = 0; b < boxesPerLayer; b++) {
            const bx = ((b % 3) - 1) * 0.92
            const bz = (Math.floor(b / 3) - 0.5) * 1.28
            const by = 0.72 + l * 0.76

            const boxMesh = new THREE.Mesh(this.sharedBoxGeo, isFault ? M.red : M.carton)
            boxMesh.position.set(bx, by, bz)
            boxGroup.add(boxMesh)

            const tapeMesh = new THREE.Mesh(this.sharedTapeGeo, M.cartonTop)
            tapeMesh.position.set(bx, by + 0.355, bz)
            boxGroup.add(tapeMesh)

            if (b % 3 === 2) {
              const labelMesh = new THREE.Mesh(this.sharedLabelGeo, M.label)
              labelMesh.position.set(bx + 0.43, by, bz)
              boxGroup.add(labelMesh)
            }
          }
        }
      }
    }

    // 清理已从数据源中移除的托盘
    for (const existingId of Array.from(this.palletNodeMap.keys())) {
      if (!activeIds.has(existingId)) {
        this.removePalletNode(existingId)
      }
    }
  }

  /**
   * 动态工位状态与纸箱堆叠更新 (兼容旧工位接口)
   */
  public updateStations(stations: Station3DState[]): void {
    const pallets: DynamicPallet3D[] = stations.map((st) => ({
      id: st.id,
      code: st.id,
      state: st.state,
      placedCount: st.placedCount,
      layer: st.layer,
    }))
    this.updatePallets(pallets)
  }

  /**
   * 工业深浅色主题无缝热更新
   */
  public setTheme(theme: 'dark' | 'light'): void {
    this.theme = theme
    const bgColor = theme === 'dark' ? 0x13171a : 0xe0dcd4
    this.scene.background = new THREE.Color(bgColor)
    if (this.scene.fog instanceof THREE.Fog) {
      this.scene.fog.color.setHex(bgColor)
    }
    this.materials.floor.color.setHex(theme === 'dark' ? 0x252a2e : 0xd7d4cd)
  }

  /**
   * 预设立体视角切换 (100% 严格对齐 V2.6 原型参数)
   */
  public setViewPreset(preset: 'default' | 'top' | 'front' | 'side' | 'reset'): void {
    switch (preset) {
      case 'top':
        this.yaw = 0
        this.pitch = 1.42
        this.distance = 52
        this.target.set(0, 0, 0)
        break
      case 'front':
        this.yaw = 0
        this.pitch = 0.22
        this.distance = 45
        this.target.set(0, 3, 0)
        break
      case 'side':
        this.yaw = Math.PI / 2
        this.pitch = 0.28
        this.distance = 45
        this.target.set(0, 3, 0)
        break
      case 'reset':
      case 'default':
      default:
        this.yaw = 0.68
        this.pitch = 0.48
        this.distance = 44
        this.target.set(0, 3, 0)
        break
    }
    this.updateCameraTransform()
  }

  public preset(name: 'default' | 'top' | 'front' | 'side' | 'reset'): void {
    this.setViewPreset(name)
  }

  /**
   * 相机聚焦至指定工位或设备
   */
  public focusObject(id: string): void {
    const item = this.objectMap.get(id)
    if (!item) return
    const pos = item.mesh.position
    this.target.set(pos.x, Math.max(1, pos.y), pos.z)
    this.distance = item.payload.kind === 'robot' ? 18 : 12
    this.updateCameraTransform()
  }

  public getSelectedMesh(): THREE.Mesh | null {
    return this.selectedMesh
  }

  private updateCameraTransform(): void {
    const cp = Math.cos(this.pitch)
    const sp = Math.sin(this.pitch)

    const posX = this.target.x + this.distance * cp * Math.sin(this.yaw)
    const posY = this.target.y + this.distance * sp
    const posZ = this.target.z + this.distance * cp * Math.cos(this.yaw)

    this.camera.position.set(posX, posY, posZ)
    this.camera.lookAt(this.target)
  }

  private bindEvents(): void {
    this.canvas.addEventListener('pointerdown', this.onPointerDown)
    window.addEventListener('pointermove', this.onPointerMove)
    window.addEventListener('pointerup', this.onPointerUp)
    this.canvas.addEventListener('wheel', this.onWheel, { passive: false })
    window.addEventListener('resize', this.handleResize)
  }

  private unbindEvents(): void {
    this.canvas.removeEventListener('pointerdown', this.onPointerDown)
    window.removeEventListener('pointermove', this.onPointerMove)
    window.removeEventListener('pointerup', this.onPointerUp)
    this.canvas.removeEventListener('wheel', this.onWheel)
    window.removeEventListener('resize', this.handleResize)
  }

  private onPointerDown = (e: PointerEvent): void => {
    this.isDragging = true
    this.hasMoved = false
    this.lastPointerX = e.clientX
    this.lastPointerY = e.clientY
    this.pointerDownTime = performance.now()
  }

  private onPointerMove = (e: PointerEvent): void => {
    if (this.isDragging) {
      const dx = e.clientX - this.lastPointerX
      const dy = e.clientY - this.lastPointerY

      if (Math.abs(dx) + Math.abs(dy) > 2) {
        this.hasMoved = true
      }

      this.yaw -= dx * 0.007
      this.pitch = Math.max(0.08, Math.min(1.42, this.pitch + dy * 0.006))

      this.lastPointerX = e.clientX
      this.lastPointerY = e.clientY
      this.updateCameraTransform()
    } else {
      this.handlePointerHover(e)
    }
  }

  private onPointerUp = (e: PointerEvent): void => {
    if (!this.isDragging) return
    this.isDragging = false

    const duration = performance.now() - this.pointerDownTime
    if (!this.hasMoved && duration < 500) {
      this.handlePointerClick(e)
    }
  }

  private onWheel = (e: WheelEvent): void => {
    e.preventDefault()
    this.distance = Math.max(6, Math.min(85, this.distance * Math.exp(e.deltaY * 0.001)))
    this.updateCameraTransform()
  }

  private handlePointerClick(e: PointerEvent): void {
    const rect = this.canvas.getBoundingClientRect()
    this.pointer.x = ((e.clientX - rect.left) / rect.width) * 2 - 1
    this.pointer.y = -((e.clientY - rect.top) / rect.height) * 2 + 1

    this.raycaster.setFromCamera(this.pointer, this.camera)
    const intersects = this.raycaster.intersectObjects(this.interactiveObjects, false)

    if (intersects.length > 0 && intersects[0]) {
      const hit = intersects[0].object as THREE.Mesh
      const userData = hit.userData as Partial<MeshUserData> | undefined
      if (userData?.payload) {
        this.selectedMesh = hit
        this.onSelect?.(userData.payload)
        return
      }
    }

    this.selectedMesh = null
    this.onSelect?.(null)
  }

  private handlePointerHover(e: PointerEvent): void {
    const rect = this.canvas.getBoundingClientRect()
    this.pointer.x = ((e.clientX - rect.left) / rect.width) * 2 - 1
    this.pointer.y = -((e.clientY - rect.top) / rect.height) * 2 + 1

    this.raycaster.setFromCamera(this.pointer, this.camera)
    const intersects = this.raycaster.intersectObjects(this.interactiveObjects, false)

    if (intersects.length > 0 && intersects[0]) {
      const hit = intersects[0].object as THREE.Mesh
      const userData = hit.userData as Partial<MeshUserData> | undefined
      if (userData?.payload) {
        this.hoveredMesh = hit
        this.canvas.style.cursor = 'pointer'
        this.onHover?.(userData.payload)
        return
      }
    }

    if (this.hoveredMesh) {
      this.hoveredMesh = null
      this.canvas.style.cursor = 'default'
      this.onHover?.(null)
    }
  }

  private handleResize = (): void => {
    if (this.isDestroyed) return
    const rect = this.canvas.getBoundingClientRect()
    const width = Math.max(1, Math.floor(rect.width))
    const height = Math.max(1, Math.floor(rect.height))

    this.renderer.setSize(width, height, false)
    this.camera.aspect = width / height
    this.camera.updateProjectionMatrix()
  }

  private startLoop(): void {
    const animate = (): void => {
      if (this.isDestroyed) return

      const t = performance.now() / 1000

      // 1. 双龙门机器人机械臂动态往复运动 (1号机负责二层/A区，2号机负责一层/B区)
      for (const rn of this.robotNodes) {
        const isRobotA = rn.idx === 0
        const z = isRobotA ? -10 + Math.sin(t * 0.22) * 6 : 6 + Math.sin(t * 0.25) * 6
        const x = isRobotA
          ? -3.0 + Math.sin(t * 0.35) * 2.8 // 覆盖 A 区 (-5.8 ~ -0.2)
          : 3.0 + Math.sin(t * 0.4) * 2.8 // 覆盖 B 区 (+0.2 ~ +5.8)
        const mastY = 5.45 + Math.sin(t * 1.5 + rn.idx) * 0.28
        const gripY = mastY - 2.4

        // 大梁与两端电机沿 Z 轴移动
        rn.beam.position.z = z
        rn.motorL.position.z = z
        rn.motorR.position.z = z

        // 行走小车沿 X/Z 轴移动
        rn.car.position.x = x
        rn.car.position.z = z

        // 精磨立柱沿 X/Y/Z 移动
        rn.mast.position.x = x
        rn.mast.position.y = mastY
        rn.mast.position.z = z

        // 机械爪具
        rn.grip.position.x = x
        rn.grip.position.y = gripY
        rn.grip.position.z = z

        // 6 个吸盘跟随爪具
        let cIdx = 0
        for (const sx of [-0.7, 0, 0.7]) {
          for (const sz of [-0.45, 0.45]) {
            const cup = rn.cups[cIdx++]
            if (cup) {
              cup.position.x = x + sx
              cup.position.y = gripY - 0.27
              cup.position.z = z + sz
            }
          }
        }
      }

      // 2. 输送线上 4 个在途纸箱流动
      for (const fc of this.flowCartons) {
        fc.z += 0.035
        if (fc.z > 22) {
          fc.z = -22
        }
        fc.box.position.z = fc.z
        fc.tape.position.z = fc.z
      }

      // 3. 45 根高光钢制滚筒沿自身横向轴平滑旋转
      for (const roller of this.rollers) {
        roller.rotation.x += 0.05
      }

      this.renderer.render(this.scene, this.camera)
      this.animFrameId = requestAnimationFrame(animate)
    }

    this.animFrameId = requestAnimationFrame(animate)
  }

  public destroy(): void {
    this.isDestroyed = true
    if (this.animFrameId !== null) {
      cancelAnimationFrame(this.animFrameId)
      this.animFrameId = null
    }

    this.unbindEvents()

    this.interactiveObjects = []
    this.objectMap.clear()
    this.stationBoxGroups.clear()
    this.palletNodeMap.clear()
    this.rollers = []
    this.robotNodes = []
    this.flowCartons = []

    this.scene.clear()
    this.renderer.dispose()
  }
}
