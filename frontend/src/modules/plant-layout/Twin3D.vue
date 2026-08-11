<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import * as THREE from 'three'
import type { PalletStationProjection } from '@/contracts/runtime'

const props = defineProps<{ stations: PalletStationProjection[] }>()
const emit = defineEmits<{ select: [id: string]; unavailable: [] }>()
const canvas = ref<HTMLCanvasElement | null>(null)
let renderer: THREE.WebGLRenderer | null = null
let scene: THREE.Scene | null = null
let camera: THREE.PerspectiveCamera | null = null
let animationFrame = 0
let lastFrame = 0
const resources: Array<THREE.BufferGeometry | THREE.Material> = []

function material(color: number): THREE.MeshStandardMaterial {
  const value = new THREE.MeshStandardMaterial({ color, roughness: 0.72, metalness: 0.05 })
  resources.push(value)
  return value
}
function box(
  size: [number, number, number],
  position: [number, number, number],
  color: number,
  id?: string,
): THREE.Mesh {
  const geometry = new THREE.BoxGeometry(...size)
  resources.push(geometry)
  const mesh = new THREE.Mesh(geometry, material(color))
  mesh.position.set(...position)
  if (id) mesh.userData.id = id
  scene?.add(mesh)
  return mesh
}
function resize(): void {
  if (!renderer || !camera || !canvas.value) return
  const width = canvas.value.clientWidth
  const height = canvas.value.clientHeight
  renderer.setSize(width, height, false)
  camera.aspect = width / Math.max(height, 1)
  camera.updateProjectionMatrix()
}
function render(time: number): void {
  animationFrame = 0
  if (!document.hidden && renderer && scene && camera) {
    if (time - lastFrame >= 50) {
      lastFrame = time
      renderer.render(scene, camera)
    }
    animationFrame = requestAnimationFrame(render)
  }
}
function startRendering(): void {
  if (!animationFrame && !document.hidden) animationFrame = requestAnimationFrame(render)
}
function stopRendering(): void {
  if (animationFrame) cancelAnimationFrame(animationFrame)
  animationFrame = 0
}
function handleVisibility(): void {
  if (document.hidden) stopRendering()
  else startRendering()
}
function handleContextLost(): void {
  stopRendering()
  emit('unavailable')
}
function selectObject(event: PointerEvent): void {
  if (!canvas.value || !camera || !scene) return
  const bounds = canvas.value.getBoundingClientRect()
  const pointer = new THREE.Vector2(
    ((event.clientX - bounds.left) / bounds.width) * 2 - 1,
    -((event.clientY - bounds.top) / bounds.height) * 2 + 1,
  )
  const raycaster = new THREE.Raycaster()
  raycaster.setFromCamera(pointer, camera)
  const hit = raycaster
    .intersectObjects(scene.children, false)
    .find((entry) => typeof entry.object.userData.id === 'string')
  if (hit) emit('select', hit.object.userData.id as string)
}

onMounted(() => {
  if (!canvas.value) return
  try {
    renderer = new THREE.WebGLRenderer({
      canvas: canvas.value,
      antialias: true,
      powerPreference: 'low-power',
    })
  } catch {
    emit('unavailable')
    return
  }
  renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.5))
  scene = new THREE.Scene()
  scene.background = new THREE.Color(0xe5e1d8)
  camera = new THREE.PerspectiveCamera(42, 1, 0.1, 100)
  camera.position.set(0, 15, 24)
  camera.lookAt(0, 0, 0)
  scene.add(new THREE.HemisphereLight(0xffffff, 0x5c5f61, 2.1))
  const sun = new THREE.DirectionalLight(0xffffff, 2.2)
  sun.position.set(-8, 18, 10)
  scene.add(sun)
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(38, 12), material(0xd1cec5))
  resources.push(floor.geometry)
  floor.rotation.x = -Math.PI / 2
  scene.add(floor)
  box([25, 0.35, 1], [1, 0.45, 0], 0x657078)
  box([0.35, 7, 1.4], [-4.2, 3.5, 0], 0x606a70)
  box([0.35, 7, 1.4], [3.1, 3.5, 0], 0x606a70)
  props.stations.forEach((station, index) => {
    const row = index < 10 ? -1.85 : 1.85
    const column = index % 10
    const color =
      station.state === 'Stacking'
        ? 0xe1bd4b
        : station.state === 'Full'
          ? 0x72ac89
          : station.state === 'Faulted'
            ? 0xd65a66
            : 0xc8b998
    box([1.4, 0.28, 1.15], [-7.8 + column * 1.72, 0.18, row], color, station.id)
    if (station.completedBoxes > 0)
      box(
        [1.05, Math.min(2.4, station.completedBoxes / 18), 0.82],
        [-7.8 + column * 1.72, 0.38 + Math.min(2.4, station.completedBoxes / 18) / 2, row],
        0xc99357,
      )
  })
  resize()
  window.addEventListener('resize', resize)
  document.addEventListener('visibilitychange', handleVisibility)
  startRendering()
})

onBeforeUnmount(() => {
  stopRendering()
  window.removeEventListener('resize', resize)
  document.removeEventListener('visibilitychange', handleVisibility)
  resources.forEach((resource) => {
    resource.dispose()
  })
  renderer?.dispose()
  renderer?.forceContextLoss()
  renderer = null
  scene = null
  camera = null
})
</script>

<template>
  <div class="twin3d">
    <canvas
      ref="canvas"
      aria-label="DPS 可选三维空间布局"
      @pointerup="selectObject"
      @webglcontextlost.prevent="handleContextLost"
    />
    <div class="twin3d__note">
      <b>3D 空间增强</b><span>20 FPS · 低功耗 · 与 2D 共用平面锚点</span
      ><small>3D 不参与生产事实、路由、安全或完成判定</small>
    </div>
  </div>
</template>

<style scoped>
.twin3d,
canvas {
  width: 100%;
  height: 100%;
  display: block;
}

.twin3d {
  position: relative;
}

.twin3d__note {
  position: absolute;
  left: 12px;
  bottom: 12px;
  display: grid;
  gap: 3px;
  padding: 9px 11px;
  background: rgb(255 253 248 / 88%);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: #2b2620;
}

.twin3d__note span,
.twin3d__note small {
  color: #6f685e;
  font-size: 10px;
}
</style>
