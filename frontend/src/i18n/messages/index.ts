import { zhCN } from './zh-CN'
import { enUS } from './en-US'
import type { SupportedLocale } from '../locale'

export { zhCN, enUS }

type DeepStringify<T> = {
  [K in keyof T]: T[K] extends Record<string, unknown> ? DeepStringify<T[K]> : string
}

export type MessageSchema = DeepStringify<typeof zhCN>

export const messages: Record<SupportedLocale, MessageSchema> = {
  'zh-CN': zhCN,
  'en-US': enUS,
}

type Leaves<T> = {
  [K in keyof T & string]: T[K] extends string ? K : `${K}.${Leaves<T[K]>}`
}[keyof T & string]

export type MessageKey = Leaves<MessageSchema>
