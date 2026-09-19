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

type Prev = [never, 0, 1, 2, 3, 4]

type Leaves<T, D extends number = 4> = [D] extends [never]
  ? never
  : T extends object
    ? {
        [K in keyof T]-?: K extends string | number
          ? `${K}` | (Leaves<T[K], Prev[D]> extends never ? never : `${K}.${Leaves<T[K], Prev[D]>}`)
          : never
      }[keyof T]
    : never

export type MessageKey = Leaves<MessageSchema>
