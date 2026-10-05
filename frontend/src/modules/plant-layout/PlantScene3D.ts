/**
 * 产线 3D 空间数字孪生实时监控引擎
 * 
 * 基于本地自包含 Three.js 构建，同源映射 CAD 1973×532 物理坐标
 * 具备双层高度分层、实时料箱动态堆叠、工业多预设立体视角与射线拾取交互
 */

import * as THREE from 'three'
import {
  cadScale,
  cadToWorldX,
  cadToWorldZ,
  getPalletGeometry,
  PLANT_CAD_CONFIG,
  type SelectedObjectKind,
  type SelectedObjectPayload,
} from './plant-model'

export interface PlantScene3DOptions {
  theme?: 'dark' | 'light'
  onSelect?: (target: SelectedObjectPayload | null) => void
  onHover?: (target: SelectedObjectPayload | null) => void
}

export interface Station3DState {
  id: string
  state: string
  placedCount: number
  layer: number | null
}

interface MeshUserData {
  id: string
  kind: SelectedObjectKind
  payload: SelectedObjectPayload
}

export class PlantScene3D {
  private canvas: HTMLCanvasElement
  private renderer!: THREE.WebGLRenderer
  private scene!: THREE.Scene
  private camera!: THREE.PerspectiveCamera
  private raycaster = new THREE.Raycaster()
  private pointer = new THREE.Vector2()

  private interactiveObjects: THREE.Mesh[] = []
  private objectMap = new Map<string, { mesh: THREE.Mesh; payload: SelectedObjectPayload }>()
  private stationBoxGroups = new Map<string, THREE.Group>()
  private sharedBoxGeo = new THREE.BoxGeometry(cadScale(15), 0.42, cadScale(24))

  private animFrameId: number | null = null
  private isDestroyed = false

  // 相机控制参数
  private yaw = 0.72
  private pitch = 0.72
  private distance = 43
  private target = new THREE.Vector3(2, 1.4, 0)
  private isDragging = false
  private dragStartX = 0
  private dragStartY = 0
  private hasMoved = false
  private downTimestamp = 0

  private theme: 'dark' | 'light' = 'dark'
  private onSelect: ((target: SelectedObjectPayload | null) => void) | undefined = undefined
  private onHover: ((target: SelectedObjectPayload | null) => void) | undefined = undefined

  private materials!: {
    floor: THREE.MeshStandardMaterial
    steel: THREE.MeshStandardMaterial
    dark: THREE.MeshStandardMaterial
    machine: THREE.MeshStandardMaterial
    green: THREE.MeshStandardMaterial
    blue: THREE.MeshStandardMaterial
    gold: THREE.MeshStandardMaterial
    red: THREE.MeshStandardMaterial
    wood: THREE.MeshStandardMaterial
    carton: THREE.MeshStandardMaterial
    manual: THREE.MeshStandardMaterial
  }

  constructor(canvas: HTMLCanvasElement, options: PlantScene3DOptions = {}) {
    this.canvas = canvas
    this.theme = options.theme ?? 'dark'
    if (options.onSelect) this.onSelect = options.onSelect
    if (options.onHover) this.onHover = options.onHover

    this.initRenderer()
    this.initScene()
    this.buildWorld()
    this.bindEvents()
    this.resize()
    this.startLoop()
  }

  /**
   * 静态检测当前运行环境是否支持 WebGL
   */
  public static isSupported(): boolean {
    try {
      const canvas = document.createElement('canvas')
      return (
        canvas.getContext('webgl') !== null ||
        canvas.getContext('experimental-webgl') !== null
      )
    } catch {
      return false
    }
  }

  private initRenderer(): void {
    this.renderer = new THREE.WebGLRenderer({
      canvas: this.canvas,
      antialias: true,
      alpha: false,
      preserveDrawingBuffer: true,
    })
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 1.5))
    this.renderer.outputColorSpace = THREE.SRGBColorSpace
    this.renderer.shadowMap.enabled = false
  }

  private initScene(): void {
    this.scene = new THREE.Scene()
    const bgColor = this.theme === 'dark' ? 0x25292c : 0xe7e3db
    this.scene.background = new THREE.Color(bgColor)

    this.camera = new THREE.PerspectiveCamera(45, 1, 0.1, 250)

    // 半球光照 + 工业环境主方向光
    this.scene.add(new THREE.HemisphereLight(0xffffff, 0x5a5a5a, 1.6))
    const sun = new THREE.DirectionalLight(0xffffff, 1.8)
    sun.position.set(-15, 28, 18)
    this.scene.add(sun)

    this.initMaterials()
  }

  private initMaterials(): void {
    const isDark = this.theme === 'dark'
    this.materials = {
      floor: new THREE.MeshStandardMaterial({
        color: isDark ? 0x333739 : 0xd9d5cd,
        roughness: 0.95,
      }),
      steel: new THREE.MeshStandardMaterial({
        color: 0x8d969a,
        metalness: 0.45,
        roughness: 0.42,
      }),
      dark: new THREE.MeshStandardMaterial({
        color: 0x3b4347,
        metalness: 0.35,
        roughness: 0.55,
      }),
      machine: new THREE.MeshStandardMaterial({
        color: 0xc9c7bf,
        metalness: 0.15,
        roughness: 0.55,
      }),
      green: new THREE.MeshStandardMaterial({
        color: 0x5e9a70,
        metalness: 0.08,
        roughness: 0.52,
      }),
      blue: new THREE.MeshStandardMaterial({
        color: 0x397ba4,
        metalness: 0.12,
        roughness: 0.45,
      }),
      gold: new THREE.MeshStandardMaterial({
        color: 0xb38822,
        metalness: 0.18,
        roughness: 0.5,
      }),
      red: new THREE.MeshStandardMaterial({
        color: 0xc84d57,
        metalness: 0.08,
        roughness: 0.5,
      }),
      wood: new THREE.MeshStandardMaterial({
        color: 0x8f6c43,
        roughness: 0.82,
      }),
      carton: new THREE.MeshStandardMaterial({
        color: 0xc99357,
        roughness: 0.78,
      }),
      manual: new THREE.MeshStandardMaterial({
        color: 0x5d9a6d,
        transparent: true,
        opacity: 0.2,
        roughness: 0.9,
      }),
    }
  }

  private addBox(
    id: string,
    kind: SelectedObjectKind,
    cx: number,
    cy: number,
    w: number,
    d: number,
    height: number,
    mat: THREE.Material,
    yLevel = 0.25,
    payloadData: Partial<SelectedObjectPayload> = {},
  ): THREE.Mesh {
    const geo = new THREE.BoxGeometry(cadScale(w), height, cadScale(d))
    const mesh = new THREE.Mesh(geo, mat)
    mesh.position.set(cadToWorldX(cx), yLevel + height / 2, cadToWorldZ(cy))

    const fullPayload: SelectedObjectPayload = {
      id,
      kind,
      label: payloadData.label || id,
      stateTone: payloadData.stateTone || 'info',
      stateText: payloadData.stateText || '正常',
      data: payloadData.data || {},
    }

    mesh.userData = { id, kind, payload: fullPayload }
    this.scene.add(mesh)

    if (kind !== 'conveyor') {
      this.interactiveObjects.push(mesh)
    }
    this.objectMap.set(id, { mesh, payload: fullPayload })
    return mesh
  }

  private addConveyor(
    id: string,
    x: number,
    y: number,
    w: number,
    h: number,
    level = 0.72,
    mat: THREE.Material = this.materials.dark,
    payloadData: Partial<SelectedObjectPayload> = {},
  ): THREE.Mesh {
    const base = this.addBox(
      id,
      'conveyor',
      x + w / 2,
      y + h / 2,
      w,
      h,
      0.22,
      mat,
      level,
      payloadData,
    )
    // 滚筒条纹仿真结构
    const pitch = 18
    for (let xx = x + 8; xx < x + w - 4; xx += pitch) {
      const cylGeo = new THREE.CylinderGeometry(cadScale(2), cadScale(2), cadScale(h - 8), 10)
      const cyl = new THREE.Mesh(cylGeo, this.materials.steel)
      cyl.position.set(cadToWorldX(xx), level + 0.16, cadToWorldZ(y + h / 2))
      cyl.rotation.x = Math.PI / 2
      this.scene.add(cyl)
    }
    return base
  }

  private buildWorld(): void {
    const M = this.materials

    // 1. 现场环氧地坪
    const floorGeo = new THREE.PlaneGeometry(48, 16)
    const floorMesh = new THREE.Mesh(floorGeo, M.floor)
    floorMesh.rotation.x = -Math.PI / 2
    floorMesh.position.y = -0.02
    this.scene.add(floorMesh)

    // 2. 上游前处理 U 形输送线（与 CAD 锚点完全一致）
    const up = PLANT_CAD_CONFIG.upstream
    this.addConveyor('NG-LINE', up.ng.x, up.ng.y, up.ng.w, up.ng.h, 0.7, M.dark, {
      label: 'NG 回收滚筒线',
      stateTone: 'danger',
      stateText: '就绪',
    })
    this.addConveyor('UP-LEFT', up.left.x, up.left.y, up.left.w, up.left.h, 0.7, M.dark, {
      label: '前处理纵向输送',
    })
    this.addConveyor('UP-TOP', up.top.x, up.top.y, up.top.w, up.top.h, 0.7, M.dark, {
      label: '顶部包装输送段',
    })
    this.addConveyor('UP-RIGHT', up.right.x, up.right.y, up.right.w, up.right.h, 0.7, M.dark, {
      label: 'S2 前纵向输送',
    })
    this.addConveyor('INFEED', up.infeed.x, up.infeed.y, up.infeed.w, up.infeed.h, 0.7, M.dark, {
      label: '前处理进料段',
    })

    // 包装机设备
    this.addBox('PACK-BUFFER', 'equipment', 368, 74, 55, 41, 1.0, M.machine, 0.82, {
      label: '打包缓存位',
      stateTone: 'success',
      stateText: '正常',
    })
    this.addBox('CASE-SEALER', 'equipment', 455, 73, 91, 43, 1.25, M.machine, 0.82, {
      label: '自动封箱工位',
      stateTone: 'success',
      stateText: '运行中',
    })
    this.addBox('PACKER', 'equipment', 566, 72, 71, 49, 1.15, M.machine, 0.82, {
      label: '自动打包工位',
      stateTone: 'success',
      stateText: '运行中',
    })

    // S1 质量工位及周边
    this.addBox('S1', 'equipment', 294, 210, 50, 72, 1.25, M.green, 0.78, {
      label: 'S1 自动称重/扫码/NG工位',
      stateTone: 'success',
      stateText: '运行中',
    })
    this.addBox('SCALE-01', 'equipment', 294, 230, 36, 20, 0.18, M.green, 0.86, {
      label: 'SCALE-01 自动称重仪',
      stateTone: 'success',
      stateText: '在线',
    })
    this.addBox('CAMERA-01', 'equipment', 346, 212, 24, 24, 0.42, M.blue, 2.05, {
      label: 'CAMERA-01 二维码相机',
      stateTone: 'success',
      stateText: '在线',
    })
    this.addBox('TURN-01', 'equipment', 294, 262, 49, 37, 0.42, M.machine, 0.78, {
      label: '物流转向位',
      stateTone: 'info',
      stateText: '正常',
    })
    this.addBox('DESC-LIFT', 'equipment', 293, 326, 68, 72, 2.1, M.green, 0.1, {
      label: '下降提升机',
      stateTone: 'success',
      stateText: '在线',
    })

    // 3. S2 扫码分流与主双层提升机
    const div = PLANT_CAD_CONFIG.diversion
    this.addBox('S2', 'equipment', div.s2.x + div.s2.w / 2, div.s2.y + div.s2.h / 2, div.s2.w, div.s2.h, 0.9, M.machine, 0.76, {
      label: 'S2 扫码分流工位',
      stateTone: 'success',
      stateText: '分流中',
    })
    this.addBox('CAMERA-02', 'equipment', div.camera02.x + div.camera02.w / 2, div.camera02.y + div.camera02.h / 2, div.camera02.w, div.camera02.h, 0.42, M.blue, 2.15, {
      label: 'CAMERA-02 分流相机',
      stateTone: 'success',
      stateText: '在线',
    })
    this.addBox('LIFT-01', 'equipment', div.mainLift.x + div.mainLift.w / 2, div.mainLift.y + div.mainLift.h / 2, div.mainLift.w, div.mainLift.h, 3.0, M.green, 0.08, {
      label: '主提升机 · UPPER/LOWER双层分流',
      stateTone: 'success',
      stateText: '双层在线',
    })

    // 4. 码垛核心区：同一平面投影，真实空间高度分层
    const cell = PLANT_CAD_CONFIG.mainCell
    this.addConveyor(
      'LOWER-LINE',
      cell.conveyor.x,
      cell.conveyor.y,
      cell.conveyor.w,
      cell.conveyor.h,
      1.05,
      M.gold,
      { label: 'LOWER 下层输送线' },
    )
    this.addConveyor(
      'UPPER-LINE',
      cell.conveyor.x,
      cell.conveyor.y,
      cell.conveyor.w,
      cell.conveyor.h,
      2.55,
      M.blue,
      { label: 'UPPER 上层输送线' },
    )

    // 抓取点高低分层
    this.addBox('PICK-1', 'pick', 1180, 248, 84, 21, 0.16, M.blue, 2.82, {
      label: 'Pick Point 1 · UPPER 抓取点',
      stateTone: 'success',
      stateText: '就绪 (服务机器人: Robot 1)',
    })
    this.addBox('PICK-2', 'pick', 1180, 272, 84, 21, 0.16, M.gold, 1.32, {
      label: 'Pick Point 2 · LOWER 抓取点',
      stateTone: 'success',
      stateText: '就绪 (服务机器人: Robot 2)',
    })

    // 龙门主框架高架导轨
    const fx1 = cell.frame.x
    const fx2 = cell.frame.x + cell.frame.w
    const topY = cell.frame.y
    const botY = cell.frame.y + cell.frame.h
    this.addBox('RAIL-T', 'conveyor', (fx1 + fx2) / 2, topY, fx2 - fx1, 10, 0.28, M.dark, 8.0)
    this.addBox('RAIL-B', 'conveyor', (fx1 + fx2) / 2, botY, fx2 - fx1, 10, 0.28, M.dark, 8.0)
    for (const rx of [fx1, 966, fx2]) {
      this.addBox(
        `FRAME-${String(rx)}`,
        'conveyor',
        rx,
        (topY + botY) / 2,
        10,
        botY - topY,
        7.8,
        M.steel,
        0.05,
      )
    }

    // 5. 20 个托盘工位底座与料箱容器组
    for (let i = 0; i < 20; i++) {
      const num = i + 1
      const id = `P${String(num).padStart(2, '0')}`
      const g = getPalletGeometry(i)
      const cx = g.x + g.w / 2
      const cy = g.y + g.h / 2

      // 工位基础台面
      this.addBox(`STATION-${id}`, 'station', cx, cy, g.w, g.h, 0.06, M.wood, 0.02, {
        label: `托盘工位 ${id}`,
        stateTone: 'info',
        stateText: '空闲就绪',
      })

      // 托盘底座木质垫块
      for (const off of [-18, 0, 18]) {
        this.addBox(`PALLET-${id}-${String(off)}`, 'conveyor', cx, cy + off, g.w - 8, 10, 0.12, M.wood, 0.1)
      }

      // 创建该托盘的动态纸箱组
      const boxGroup = new THREE.Group()
      boxGroup.position.set(cadToWorldX(cx), 0.24, cadToWorldZ(cy))
      this.scene.add(boxGroup)
      this.stationBoxGroups.set(id, boxGroup)
    }

    // 6. 双机器人机构高架跨立
    const robotXs = [966, 1375]
    robotXs.forEach((rx, idx) => {
      const rId = idx === 0 ? 'Robot 1' : 'Robot 2'
      const key = `ROBOT-${idx === 0 ? 'A' : 'B'}`
      this.addBox(key, 'robot', rx, 260, 28, 230, 0.5, M.gold, 7.45, {
        label: `${rId} (龙门横梁)`,
        stateTone: 'success',
        stateText: '在线就绪',
      })
      this.addBox(`${key}-MAST`, 'conveyor', rx, 260, 10, 10, 5.0, M.steel, 2.5)
      this.addBox(`${key}-GRIP`, 'conveyor', rx, 260, 38, 28, 0.28, M.dark, 2.35)
    })

    // 7. 人工码垛物理区域
    const man = cell.manual
    const manualMesh = this.addBox(
      'MANUAL-ZONE',
      'zone',
      man.x + man.w / 2,
      man.y + man.h / 2,
      man.w,
      man.h,
      0.02,
      M.manual,
      0.01,
      {
        label: '人工码垛区域 (现场物理空间)',
        stateTone: 'info',
        stateText: '物理保留',
      },
    )
    if (!Array.isArray(manualMesh.material)) {
      manualMesh.material.side = THREE.DoubleSide
    }
  }

  /**
   * 根据外部实时数据动态更新托盘工位状态与料箱堆叠形态
   */
  public updateStations(stations: Station3DState[]): void {
    const M = this.materials
    for (const st of stations) {
      const id = st.id.toUpperCase()
      const boxGroup = this.stationBoxGroups.get(id)
      if (!boxGroup) continue

      // 清理旧纸箱 Mesh（复用共享几何体与材质，仅移除场景节点即可）
      while (boxGroup.children.length > 0) {
        const child = boxGroup.children[0]
        if (child) {
          boxGroup.remove(child)
        }
      }

      // 更新托盘底座材质颜色
      const stationItem = this.objectMap.get(`STATION-${id}`)
      if (stationItem) {
        const isStacking = st.state === 'Active'
        const isFull = st.state === 'Full'
        const isFault = st.state === 'Blocked'

        if (isFault) {
          stationItem.mesh.material = M.red
          stationItem.payload.stateTone = 'danger'
          stationItem.payload.stateText = '故障'
        } else if (isFull) {
          stationItem.mesh.material = M.green
          stationItem.payload.stateTone = 'success'
          stationItem.payload.stateText = '满托待取'
        } else if (isStacking) {
          stationItem.mesh.material = M.gold
          stationItem.payload.stateTone = 'warning'
          stationItem.payload.stateText = '码垛中'
        } else {
          stationItem.mesh.material = M.wood
          stationItem.payload.stateTone = 'info'
          stationItem.payload.stateText = '就绪'
        }
      }

      // 动态生成纸箱堆叠效果 (最多展示 3 层，每层 6 箱，复用共享几何体)
      if (st.placedCount > 0) {
        const layers = Math.min(st.layer ?? 1, 3)
        const boxesPerLayer = Math.min(
          6,
          Math.max(1, Math.ceil(st.placedCount / Math.max(1, layers))),
        )

        for (let l = 0; l < layers; l++) {
          for (let b = 0; b < boxesPerLayer; b++) {
            const boxMesh = new THREE.Mesh(this.sharedBoxGeo, M.carton)
            const offX = ((b % 3) - 1) * cadScale(18)
            const offZ = (Math.floor(b / 3) - 0.5) * cadScale(28)
            const posY = l * 0.44 + 0.21
            boxMesh.position.set(offX, posY, offZ)
            boxGroup.add(boxMesh)
          }
        }
      }
    }
  }

  /**
   * 轻量响应深浅色工业主题切换，无需全量销毁重建 3D 渲染器
   */
  public setTheme(theme: 'dark' | 'light'): void {
    this.theme = theme
    const bgColor = theme === 'dark' ? 0x25292c : 0xe7e3db
    this.scene.background = new THREE.Color(bgColor)
    this.materials.floor.color.setHex(theme === 'dark' ? 0x333739 : 0xd9d5cd)
  }

  /**
   * 视角切换预设
   */
  public preset(view: 'default' | 'top' | 'front' | 'side' | 'reset'): void {
    if (view === 'top') {
      this.yaw = -Math.PI / 2
      this.pitch = 1.42
      this.distance = 36
      this.target.set(2, 0, 0)
    } else if (view === 'front') {
      this.yaw = -Math.PI / 2
      this.pitch = 0.2
      this.distance = 42
      this.target.set(2, 2, 0)
    } else if (view === 'side') {
      this.yaw = 0
      this.pitch = 0.22
      this.distance = 44
      this.target.set(2, 2, 0)
    } else {
      // 默认生产鸟瞰视角
      this.yaw = 0.72
      this.pitch = 0.72
      this.distance = 43
      this.target.set(2, 1.4, 0)
    }
    this.updateCamera()
  }

  public focus(objectId: string): void {
    const item = this.objectMap.get(objectId)
    if (!item) return
    this.target.copy(item.mesh.position)
    this.distance = item.payload.kind === 'robot' ? 14 : 12
    this.updateCamera()
  }

  private updateCamera(): void {
    const cp = Math.cos(this.pitch)
    const sp = Math.sin(this.pitch)
    this.camera.position.set(
      this.target.x + this.distance * cp * Math.cos(this.yaw),
      this.target.y + this.distance * sp,
      this.target.z + this.distance * cp * Math.sin(this.yaw),
    )
    this.camera.lookAt(this.target)
  }

  public resize(): void {
    if (this.isDestroyed) return
    const rect = this.canvas.getBoundingClientRect()
    const w = Math.max(1, Math.floor(rect.width))
    const h = Math.max(1, Math.floor(rect.height))
    this.renderer.setSize(w, h, false)
    this.camera.aspect = w / h
    this.camera.updateProjectionMatrix()
    this.updateCamera()
  }

  private bindEvents(): void {
    window.addEventListener('resize', this.onWindowResize)

    this.canvas.addEventListener('pointerdown', this.onPointerDown)
    this.canvas.addEventListener('pointermove', this.onPointerMove)
    this.canvas.addEventListener('pointerup', this.onPointerUp)
    this.canvas.addEventListener('pointerleave', this.onPointerLeave)
    this.canvas.addEventListener('wheel', this.onWheel, { passive: false })
  }

  private onWindowResize = (): void => {
    this.resize()
  }

  private onPointerDown = (e: PointerEvent): void => {
    this.isDragging = true
    this.hasMoved = false
    this.dragStartX = e.clientX
    this.dragStartY = e.clientY
    this.downTimestamp = performance.now()
    this.canvas.setPointerCapture(e.pointerId)
  }

  private onPointerMove = (e: PointerEvent): void => {
    if (this.isDragging) {
      const dx = e.clientX - this.dragStartX
      const dy = e.clientY - this.dragStartY
      if (Math.abs(dx) + Math.abs(dy) > 2) {
        this.hasMoved = true
      }
      this.yaw -= dx * 0.006
      this.pitch = Math.max(0.12, Math.min(1.45, this.pitch + dy * 0.005))
      this.dragStartX = e.clientX
      this.dragStartY = e.clientY
      this.updateCamera()
    } else {
      const payload = this.pickObject(e)
      this.onHover?.(payload)
    }
  }

  private onPointerUp = (e: PointerEvent): void => {
    this.isDragging = false
    if (!this.hasMoved && performance.now() - this.downTimestamp < 450) {
      const payload = this.pickObject(e)
      this.onSelect?.(payload)
    }
  }

  private onPointerLeave = (): void => {
    this.isDragging = false
    this.onHover?.(null)
  }

  private onWheel = (e: WheelEvent): void => {
    e.preventDefault()
    this.distance = Math.max(7, Math.min(85, this.distance * Math.exp(e.deltaY * 0.001)))
    this.updateCamera()
  }

  private pickObject(e: MouseEvent): SelectedObjectPayload | null {
    const rect = this.canvas.getBoundingClientRect()
    this.pointer.x = ((e.clientX - rect.left) / rect.width) * 2 - 1
    this.pointer.y = -((e.clientY - rect.top) / rect.height) * 2 + 1

    this.raycaster.setFromCamera(this.pointer, this.camera)
    const hits = this.raycaster.intersectObjects(this.interactiveObjects, false)
    const firstHit = hits[0]
    if (!firstHit) return null
    const ud = firstHit.object.userData as Partial<MeshUserData>
    return ud.payload ?? null
  }

  private startLoop(): void {
    const loop = (): void => {
      if (this.isDestroyed) return
      this.renderer.render(this.scene, this.camera)
      this.animFrameId = requestAnimationFrame(loop)
    }
    this.updateCamera()
    loop()
  }

  public destroy(): void {
    this.isDestroyed = true
    if (this.animFrameId !== null) {
      cancelAnimationFrame(this.animFrameId)
    }
    window.removeEventListener('resize', this.onWindowResize)
    this.canvas.removeEventListener('pointerdown', this.onPointerDown)
    this.canvas.removeEventListener('pointermove', this.onPointerMove)
    this.canvas.removeEventListener('pointerup', this.onPointerUp)
    this.canvas.removeEventListener('pointerleave', this.onPointerLeave)
    this.canvas.removeEventListener('wheel', this.onWheel)

    // 释放场景内存
    this.scene.traverse((obj) => {
      if (obj instanceof THREE.Mesh) {
        if (obj.geometry !== this.sharedBoxGeo) {
          const geom = obj.geometry as THREE.BufferGeometry
          geom.dispose()
        }
        const mat = obj.material as THREE.Material | THREE.Material[]
        if (Array.isArray(mat)) {
          for (const m of mat) {
            m.dispose()
          }
        } else {
          mat.dispose()
        }
      }
    })
    this.sharedBoxGeo.dispose()
    this.renderer.dispose()
  }
}
