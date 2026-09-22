import { defineStore } from 'pinia'
import type { DictDataResponse, DictSnapshotResponse, SystemDictUpdated } from '@/contracts/production'
import type { QueryPort } from '@/api/query-client'

let configuredQueryPort: QueryPort | null = null
const inFlightPromises = new Map<string, Promise<DictSnapshotResponse | null>>()

/**
 * 注入或重置字典 Store 专用的 QueryPort 服务实例
 * @param port QueryPort 实例或 null
 */
export function setDictQueryPort(port: QueryPort | null): void {
  configuredQueryPort = port
}

/**
 * 获取当前已配置的字典 QueryPort
 */
export function getDictQueryPort(): QueryPort | null {
  return configuredQueryPort
}

export interface DictState {
  /**
   * 全局世代计数器：每次 SignalR 重新连接、会话注销或全局缓存清空时自增
   */
  globalEpoch: number
  /**
   * 类型级世代计数器：防止异步并发 GET 快照出现 ABA 或滞后回填覆盖最新状态
   */
  typeEpochs: Record<string, number>
  /**
   * 字典快照缓存字典：key 为 typeCode
   */
  snapshots: Record<string, DictSnapshotResponse>
  /**
   * 加载状态指示器：key 为 typeCode
   */
  loading: Record<string, boolean>
  /**
   * 错误状态记录：key 为 typeCode
   */
  errors: Record<string, string | null>
}

export const useDictStore = defineStore('dict', {
  state: (): DictState => ({
    globalEpoch: 0,
    typeEpochs: {},
    snapshots: {},
    loading: {},
    errors: {},
  }),

  getters: {
    /**
     * 获取指定字典类型的快照对象（若已缓存）
     */
    getSnapshot:
      (state) =>
      (typeCode: string): DictSnapshotResponse | undefined => {
        return state.snapshots[typeCode]
      },

    /**
     * 获取指定字典类型的所有数据明细项（已按 orderNo 升序排列）
     */
    getItems:
      (state) =>
      (typeCode: string): DictDataResponse[] => {
        return state.snapshots[typeCode]?.items ?? []
      },

    /**
     * 获取指定字典项的明细数据
     */
    getItem:
      (state) =>
      (typeCode: string, value: string): DictDataResponse | undefined => {
        return state.snapshots[typeCode]?.items.find((item) => item.value === value)
      },

    /**
     * 获取指定字典项的中文展示文本（未匹配时安全降级返回 fallback 或原始 value）
     */
    getLabel:
      (state) =>
      (typeCode: string, value: string, fallback?: string): string => {
        const item = state.snapshots[typeCode]?.items.find((i) => i.value === value)
        return item?.label ?? fallback ?? value
      },

    /**
     * 获取下拉选择器可用的有效选项列表
     * @param includeDisabled 是否包含已停用的选项（默认 false）
     */
    getOptions:
      (state) =>
      (typeCode: string, includeDisabled = false): DictDataResponse[] => {
        const items = state.snapshots[typeCode]?.items ?? []
        return includeDisabled ? items : items.filter((item) => item.isEnabled)
      },
  },

  actions: {
    /**
     * 加载指定字典类型的快照数据，具备强世代隔离、请求单飞合并（Promise Deduplication）与防滞后回填保证
     * @param typeCode 字典类型唯一编码
     * @param options 配置项（force: 强制刷新; port: 自定义 QueryPort）
     */
    async loadSnapshot(
      typeCode: string,
      options?: { force?: boolean; port?: QueryPort },
    ): Promise<DictSnapshotResponse | null> {
      const port = options?.port ?? configuredQueryPort
      if (!port) {
        throw new Error(`DictStore: QueryPort 未注入，无法加载字典快照 [${typeCode}]`)
      }

      // 如果非强制加载且当前已有正在进行的请求，复用该请求（单飞合并）
      const inFlight = inFlightPromises.get(typeCode)
      if (!options?.force && inFlight) {
        return inFlight
      }

      // 如果非强制加载且当前已有缓存，直接复用
      if (!options?.force && this.snapshots[typeCode]) {
        return this.snapshots[typeCode]
      }

      // 递增当前类型的请求世代，并记录快照请求发起时的全局世代
      const requestGlobalEpoch = this.globalEpoch
      const requestTypeEpoch = (this.typeEpochs[typeCode] ?? 0) + 1
      this.typeEpochs[typeCode] = requestTypeEpoch
      this.loading[typeCode] = true
      this.errors[typeCode] = null

      const loadPromise = (async () => {
        try {
          const snapshot = await port.dictSnapshot(typeCode)

          // 世代校验：如果全局世代发生跃迁，或当前类型的世代已被后续的并发请求/失效事件推进，则判定本次响应为过时回填，果断丢弃
          if (this.globalEpoch !== requestGlobalEpoch || this.typeEpochs[typeCode] !== requestTypeEpoch) {
            return null
          }

          // 版本防回退：如果已有快照且新获取的 typeVersion 低于已有快照，拒绝覆盖并保留新版
          const existing = this.snapshots[typeCode]
          if (existing && snapshot.typeVersion < existing.typeVersion) {
            return existing
          }

          this.snapshots[typeCode] = snapshot
          return snapshot
        } catch (cause) {
          // 仅在当前请求世代依然有效时记录异常，避免过时异常覆盖最新状态
          if (this.globalEpoch === requestGlobalEpoch && this.typeEpochs[typeCode] === requestTypeEpoch) {
            this.errors[typeCode] = cause instanceof Error ? cause.message : '加载字典快照失败'
          }
          throw cause
        } finally {
          if (this.globalEpoch === requestGlobalEpoch && this.typeEpochs[typeCode] === requestTypeEpoch) {
            this.loading[typeCode] = false
          }
          inFlightPromises.delete(typeCode)
        }
      })()

      inFlightPromises.set(typeCode, loadPromise)
      return loadPromise
    },

    /**
     * 响应 SignalR SystemDictUpdated 领域事件：失效本地缓存并异步静默预热
     */
    handleSystemDictUpdated(event: SystemDictUpdated, port?: QueryPort): void {
      // 立即自增该类型的世代计数器，废弃任何正在网络传输中的旧 GET 请求
      this.typeEpochs[event.typeCode] = (this.typeEpochs[event.typeCode] ?? 0) + 1
      inFlightPromises.delete(event.typeCode)

      // 若当前缓存中持有该字典，移除陈旧数据并静默异步重新拉取
      if (this.snapshots[event.typeCode]) {
        Reflect.deleteProperty(this.snapshots, event.typeCode)
        void this.loadSnapshot(event.typeCode, { force: true, ...(port ? { port } : {}) }).catch(() => {
          // 预加载失败保留静默，等待下一次按需加载时重试
        })
      }
    },

    /**
     * 精准失效单个字典类型的缓存
     */
    invalidateType(typeCode: string): void {
      this.typeEpochs[typeCode] = (this.typeEpochs[typeCode] ?? 0) + 1
      inFlightPromises.delete(typeCode)
      Reflect.deleteProperty(this.snapshots, typeCode)
      Reflect.deleteProperty(this.loading, typeCode)
      Reflect.deleteProperty(this.errors, typeCode)
    },

    /**
     * 全局失效所有字典缓存（在 SignalR 断线重连、会话注销或重置时调用）
     */
    invalidateAll(): void {
      this.globalEpoch += 1
      inFlightPromises.clear()
      this.snapshots = {}
      this.loading = {}
      this.errors = {}
    },
  },
})
