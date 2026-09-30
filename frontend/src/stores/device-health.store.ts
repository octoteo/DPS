import { defineStore } from 'pinia'
import type { RuntimeObservability } from '@/contracts/observability'
import type { QueryPort } from '@/api/query-client'

let configuredQueryPort: QueryPort | null = null
let inFlightPromise: Promise<RuntimeObservability | null> | null = null
let staleTimer: ReturnType<typeof setTimeout> | null = null

export function setDeviceHealthQueryPort(port: QueryPort | null): void {
  configuredQueryPort = port
}

export function getDeviceHealthQueryPort(): QueryPort | null {
  return configuredQueryPort
}

export interface DeviceHealthState {
  summary: RuntimeObservability | null
  lastPolledAt: string | null
  serverEpoch: string | null
  loading: boolean
  error: string | null
  isStale: boolean
}

export const useDeviceHealthStore = defineStore('deviceHealth', {
  state: (): DeviceHealthState => ({
    summary: null,
    lastPolledAt: null,
    serverEpoch: null,
    loading: false,
    error: null,
    isStale: true,
  }),

  getters: {
    hasData: (state): boolean => state.summary !== null,
    isServiceReady: (state): boolean => state.summary?.serviceReady ?? false,
    isOperationalReady: (state): boolean => state.summary?.operationalReady ?? false,
    runtimeState: (state): string => state.summary?.runtimeState ?? 'Unknown',
  },

  actions: {
    /**
     * Single Flight 轮询拉取运行时观测指标。
     * 成功拉取后启动 15 秒失鲜时钟；绝不直接修改或替换全局 RuntimeStore 快照。
     */
    async poll(queryPort?: QueryPort): Promise<RuntimeObservability | null> {
      const port = queryPort ?? configuredQueryPort
      if (!port) {
        this.error = 'QueryPort 未配置，无法拉取通信观测指标。'
        return null
      }

      if (inFlightPromise) {
        return await inFlightPromise
      }

      this.loading = true
      this.error = null

      inFlightPromise = (async () => {
        try {
          const result = await port.runtimeObservability()

          // 跨 serverEpoch 检查
          if (this.serverEpoch && this.serverEpoch !== result.serverEpoch) {
            // Epoch 发生漂移，重置先前缓存标记
            this.isStale = true
          }

          this.summary = result
          this.serverEpoch = result.serverEpoch
          this.lastPolledAt = new Date().toISOString()
          this.isStale = false

          // 启动 15 秒失鲜时钟
          if (staleTimer) {
            clearTimeout(staleTimer)
          }
          staleTimer = setTimeout(() => {
            this.isStale = true
          }, 15000)

          return result
        } catch (cause) {
          const message = cause instanceof Error ? cause.message : '通信观测数据拉取失败。'
          this.error = message
          this.isStale = true
          throw cause
        } finally {
          this.loading = false
          inFlightPromise = null
        }
      })()

      return await inFlightPromise
    },

    /**
     * 重置并清空 Store 状态，取消失鲜定时器（用于会话注销或锁屏时安全退出）
     */
    reset(): void {
      if (staleTimer) {
        clearTimeout(staleTimer)
        staleTimer = null
      }
      inFlightPromise = null
      this.summary = null
      this.lastPolledAt = null
      this.serverEpoch = null
      this.loading = false
      this.error = null
      this.isStale = true
    },
  },
})
