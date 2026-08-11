import type { InjectionKey } from 'vue'
import type { AppServices } from './services'

export const appServicesKey: InjectionKey<AppServices> = Symbol('dps-app-services')
