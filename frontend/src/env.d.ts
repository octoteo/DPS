/// <reference types="vite/client" />

import type { DefineComponent } from 'vue'

declare module '*.vue' {
  const component: DefineComponent
  export default component
}

declare global {
  const __HMI_RELEASE_ID__: string
  const __CONTRACT_VERSION__: string
  const __API_CONTRACT_VERSION__: string
  const __REALTIME_CONTRACT_VERSION__: string

  interface ImportMetaEnv {
    readonly VITE_ENABLE_CONTRACT_SIMULATOR?: string
  }

  interface ImportMeta {
    readonly env: ImportMetaEnv
  }
}

declare module 'vue' {
  interface ComponentCustomProperties {
    readonly __HMI_RELEASE_ID__: string
    readonly __CONTRACT_VERSION__: string
    readonly __API_CONTRACT_VERSION__: string
    readonly __REALTIME_CONTRACT_VERSION__: string
  }
}

export {}
