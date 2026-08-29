import { existsSync } from 'node:fs'
import { readFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { beforeAll, describe, expect, it } from 'vitest'

const contractsDir = resolve(process.cwd(), 'src', 'contracts')
const generatedTypesPath = resolve(contractsDir, 'generated', 'api-types.ts')
const generatedExists = existsSync(generatedTypesPath)

/**
 * 从 TypeScript 源码中提取指定 type/interface 的 depth-1 字段名。
 * 支持 extends 继承（递归合并 parent 字段）。
 */
function extractFields(source: string, typeName: string, allSources: string[] = []): string[] | null {
  const interfacePattern = new RegExp(
    `export\\s+interface\\s+${typeName}(?:\\s*<[^>]*>)?(?:\\s+extends\\s+([A-Za-z_][A-Za-z0-9_]*))?\\s*\\{`,
  )
  const interfaceMatch = interfacePattern.exec(source)
  if (interfaceMatch) {
    const parent = interfaceMatch[1] ?? null
    const startIndex = interfaceMatch.index + interfaceMatch[0].length
    const block = extractBalancedBlock(source, startIndex)
    if (block) {
      const ownFields = extractDepthOneFields(block)
      if (parent) {
        for (const src of allSources) {
          const parentFields = extractFields(src, parent, allSources)
          if (parentFields) return [...parentFields, ...ownFields]
        }
      }
      return ownFields
    }
  }
  const typePattern = new RegExp(`export\\s+type\\s+${typeName}(?:\\s*<[^>]*>)?\\s*=\\s*\\{`)
  const typeMatch = typePattern.exec(source)
  if (typeMatch) {
    const startIndex = typeMatch.index + typeMatch[0].length
    const block = extractBalancedBlock(source, startIndex)
    if (block) return extractDepthOneFields(block)
  }
  return null
}

function extractBalancedBlock(source: string, startIndex: number): string | null {
  let depth = 1
  let i = startIndex
  let result = ''
  while (i < source.length && depth > 0) {
    const char = source.charAt(i)
    if (char === '{') depth++
    else if (char === '}') {
      depth--
      if (depth === 0) break
    }
    result += char
    i++
  }
  return depth === 0 ? result : null
}

function extractDepthOneFields(block: string): string[] {
  const fields: string[] = []
  let depth = 0
  for (const line of block.split('\n')) {
    const trimmed = line.trim()
    if (!trimmed || trimmed.startsWith('//') || trimmed.startsWith('/*')) continue
    if (depth === 0) {
      const fieldMatch = line.match(/^\s+(\w+)(\?)?\s*:/)
      if (fieldMatch?.[1]) fields.push(fieldMatch[1])
    }
    for (const char of line) {
      if (char === '{' || char === '[' || char === '(') depth++
      else if (char === '}' || char === ']' || char === ')') depth--
    }
  }
  return fields
}

async function loadSource(fileName: string): Promise<string> {
  try {
    return await readFile(resolve(contractsDir, fileName), 'utf8')
  } catch {
    return ''
  }
}

describe('Contract drift detection', () => {
  describe.skipIf(!generatedExists)('generated api-types.ts 存在时的 drift 检测', () => {
    let generatedSource: string
    let handWrittenSources: string[]

    beforeAll(async () => {
      generatedSource = await readFile(generatedTypesPath, 'utf8')
      const files = [
        'domain.ts',
        'commands.ts',
        'runtime.ts',
        'audit.ts',
        'auth.ts',
        'common.ts',
        'observability.ts',
        'production.ts',
      ]
      handWrittenSources = await Promise.all(files.map((file) => loadSource(file)))
    })

    it('生成的 api-types.ts 包含 OpenAPI schema 类型定义', () => {
      expect(generatedSource.length).toBeGreaterThan(0)
      expect(generatedSource).toContain('MaterialResponse')
      expect(generatedSource).toContain('CommandStatusResponse')
      expect(generatedSource).toContain('CommandAuditItemResponse')
      expect(generatedSource).toContain('BatchResponse')
      expect(generatedSource).toContain('PalletStationResponse')
    })

    it('Batch 与 PalletStation Projection 的关键字段和生成 Contract 一致', () => {
      const productionSource = handWrittenSources[7] ?? '' // production.ts
      const batch = new Set(extractFields(productionSource, 'Batch', handWrittenSources) ?? [])
      const generatedBatch = new Set(extractFields(generatedSource, 'BatchResponse') ?? [])
      const pallet = new Set(extractFields(productionSource, 'PalletStation', handWrittenSources) ?? [])
      const generatedPallet = new Set(extractFields(generatedSource, 'PalletStationResponse') ?? [])

      for (const field of ['batchId', 'recipe', 'plannedQuantity', 'status', 'version']) {
        expect(batch.has(field), `手写 Batch 缺少字段 ${field}`).toBe(true)
        expect(generatedBatch.has(field), `生成 BatchResponse 缺少字段 ${field}`).toBe(true)
      }
      for (const field of ['palletStationId', 'state', 'stateVersion', 'currentCycle', 'blockedReason']) {
        expect(pallet.has(field), `手写 PalletStation 缺少字段 ${field}`).toBe(true)
        expect(generatedPallet.has(field), `生成 PalletStationResponse 缺少字段 ${field}`).toBe(true)
      }
    })

    it('Material ↔ MaterialResponse：关键字段结构一致', () => {
      const domainSource = handWrittenSources[0] ?? '' // domain.ts
      const handWritten = extractFields(domainSource, 'Material', handWrittenSources)
      const generated = extractFields(generatedSource, 'MaterialResponse')
      const handSet = new Set(handWritten ?? [])
      const genSet = new Set(generated ?? [])
      expect(handWritten).not.toBeNull()
      expect(generated).not.toBeNull()
      const keyFields = [
        'id',
        'version',
        'code',
        'name',
        'kind',
        'status',
        'dimensionsMm',
        'unitOfMeasure',
        'barcode',
        'gtin',
        'tareWeightKg',
        'enabledForPalletizing',
        'palletizingEligibility',
        'notes',
        'createdAt',
        'updatedAt',
      ]
      for (const field of keyFields) {
        expect(handSet.has(field), `手写 Material 缺少字段 ${field}`).toBe(true)
        expect(genSet.has(field), `生成 MaterialResponse 缺少字段 ${field}`).toBe(true)
      }
    })

    it('CommandStatus ↔ CommandStatusResponse：关键字段结构一致', () => {
      const commandsSource = handWrittenSources[1] ?? '' // commands.ts
      const handWritten = extractFields(commandsSource, 'CommandStatus', handWrittenSources)
      const generated = extractFields(generatedSource, 'CommandStatusResponse')
      const handSet = new Set(handWritten ?? [])
      const genSet = new Set(generated ?? [])
      expect(handWritten).not.toBeNull()
      expect(generated).not.toBeNull()
      const keyFields = [
        'commandId',
        'commandType',
        'state',
        'version',
        'createdAt',
        'updatedAt',
        'correlationId',
        'failureCode',
        'failureDetail',
      ]
      for (const field of keyFields) {
        expect(handSet.has(field), `手写 CommandStatus 缺少字段 ${field}`).toBe(true)
        expect(genSet.has(field), `生成 CommandStatusResponse 缺少字段 ${field}`).toBe(true)
      }
    })

    it('CommandAuditItem ↔ CommandAuditItemResponse：关键字段结构一致', () => {
      const auditSource = handWrittenSources[3] ?? '' // audit.ts
      const handWritten = extractFields(auditSource, 'CommandAuditItem', handWrittenSources)
      const generated = extractFields(generatedSource, 'CommandAuditItemResponse')
      const handSet = new Set(handWritten ?? [])
      const genSet = new Set(generated ?? [])
      expect(handWritten).not.toBeNull()
      expect(generated).not.toBeNull()
      const keyFields = [
        'commandId',
        'commandType',
        'state',
        'actorUserId',
        'reason',
        'expectedVersion',
        'version',
        'createdAt',
        'updatedAt',
        'correlationId',
        'failureCode',
      ]
      for (const field of keyFields) {
        expect(handSet.has(field), `手写 CommandAuditItem 缺少字段 ${field}`).toBe(true)
        expect(genSet.has(field), `生成 CommandAuditItemResponse 缺少字段 ${field}`).toBe(true)
      }
    })

    it('CommandAuditItem 不应暴露敏感字段（payloadJson / failureDetail）', () => {
      const auditSource = handWrittenSources[3] ?? '' // audit.ts
      const handWritten = extractFields(auditSource, 'CommandAuditItem', handWrittenSources) ?? []
      expect(handWritten).not.toContain('payloadJson')
      expect(handWritten).not.toContain('failureDetail')
    })
  })

  describe.skipIf(generatedExists)('生成的 api-types.ts 不存在时', () => {
    it('跳过 drift 检测并输出说明', () => {
      console.info(
        '[contract-drift.spec] 生成的 api-types.ts 不存在，跳过 drift 检测。' +
          '请先运行 pnpm generate:api-types 生成类型文件。',
      )
      expect(generatedExists).toBe(false)
    })
  })
})
