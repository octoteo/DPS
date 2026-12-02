import { readFile } from 'node:fs/promises'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const scriptDir = dirname(fileURLToPath(import.meta.url))
const contractsDir = resolve(scriptDir, '..', 'src', 'contracts')
const generatedTypesPath = resolve(contractsDir, 'generated', 'api-types.ts')

/**
 * 手写 Contract 类型 → OpenAPI Schema 名称的映射。
 * 仅检查任务要求的关键 DTO：Material / Command / Audit / Bootstrap / Runtime 等。
 * 字段集合对比基于字段名（depth-1），不比较具体类型签名，
 * 因为 OpenAPI 的 int64 会表示为 number | string，与手写 number 不完全一致。
 */
const TYPE_MAPPING = [
  { handWritten: 'Material', openApi: 'MaterialResponse', source: 'domain.ts' },
  { handWritten: 'MaterialSavePayload', openApi: 'MaterialSavePayload', source: 'domain.ts' },
  { handWritten: 'BomHeaderResponse', openApi: 'BomHeaderResponse', source: 'bom.ts' },
  { handWritten: 'BomItemResponse', openApi: 'BomItemResponse', source: 'bom.ts' },
  { handWritten: 'BomDetailResponse', openApi: 'BomDetailResponse', source: 'bom.ts' },
  { handWritten: 'ResolvedMaterialBomResponse', openApi: 'ResolvedMaterialBomResponse', source: 'bom.ts' },
  { handWritten: 'BomCreateHeaderPayload', openApi: 'BomCreateHeaderPayload', source: 'bom.ts' },
  { handWritten: 'BomAddItemPayload', openApi: 'BomAddItemPayload', source: 'bom.ts' },
  { handWritten: 'BomBatchImportPayload', openApi: 'BomBatchImportPayload', source: 'bom.ts' },
  { handWritten: 'Pallet', openApi: 'PalletResponse', source: 'domain.ts' },
  { handWritten: 'PalletSavePayload', openApi: 'PalletSavePayload', source: 'domain.ts' },
  { handWritten: 'PalletDeletePayload', openApi: 'PalletDeletePayload', source: 'domain.ts' },
  { handWritten: 'CapabilityProfile', openApi: 'CapabilityProfileResponse', source: 'domain.ts' },
  { handWritten: 'CapabilityOverview', openApi: 'CapabilityOverviewResponse', source: 'domain.ts' },
  { handWritten: 'RecipeSummary', openApi: 'RecipeVersionSummaryResponse', source: 'domain.ts' },
  { handWritten: 'RecipeVersion', openApi: 'RecipeVersionResponse', source: 'domain.ts' },
  { handWritten: 'RecipeSaveDraftPayload', openApi: 'RecipeSaveDraftPayload', source: 'domain.ts' },
  {
    handWritten: 'RecipeCreateRevisionPayload',
    openApi: 'RecipeCreateRevisionPayload',
    source: 'domain.ts',
  },
  { handWritten: 'RecipePublishPayload', openApi: 'RecipePublishPayload', source: 'domain.ts' },
  { handWritten: 'AutoLayoutResponse', openApi: 'AutoLayoutResponse', source: 'domain.ts' },
  {
    handWritten: 'RecipeProductionSnapshot',
    openApi: 'RecipeProductionSnapshotResponse',
    source: 'production.ts',
  },
  { handWritten: 'BatchSummary', openApi: 'BatchSummaryResponse', source: 'production.ts' },
  { handWritten: 'Batch', openApi: 'BatchResponse', source: 'production.ts' },
  { handWritten: 'PalletCycle', openApi: 'PalletCycleResponse', source: 'production.ts' },
  { handWritten: 'PalletStation', openApi: 'PalletStationResponse', source: 'production.ts' },
  { handWritten: 'BatchCreatePayload', openApi: 'BatchCreatePayload', source: 'production.ts' },
  { handWritten: 'BatchStartPayload', openApi: 'BatchStartPayload', source: 'production.ts' },
  { handWritten: 'BatchCompletePayload', openApi: 'BatchCompletePayload', source: 'production.ts' },
  {
    handWritten: 'PalletStartCyclePayload',
    openApi: 'PalletStartCyclePayload',
    source: 'production.ts',
  },
  {
    handWritten: 'PalletRequestClearPayload',
    openApi: 'PalletRequestClearPayload',
    source: 'production.ts',
  },
  {
    handWritten: 'PalletConfirmClearedPayload',
    openApi: 'PalletConfirmClearedPayload',
    source: 'production.ts',
  },
  { handWritten: 'BarcodeLabel', openApi: 'BarcodeLabelResponse', source: 'production.ts' },
  { handWritten: 'BarcodeLabelPage', openApi: 'BarcodeLabelPageResponse', source: 'production.ts' },
  { handWritten: 'LabelRemovePayload', openApi: 'LabelRemovePayload', source: 'production.ts' },
  { handWritten: 'LabelBatchRemovePayload', openApi: 'LabelBatchRemovePayload', source: 'production.ts' },
  { handWritten: 'RecoveryCase', openApi: 'RecoveryCaseResponse', source: 'production.ts' },
  { handWritten: 'RecoveryCasePage', openApi: 'RecoveryCasePageResponse', source: 'production.ts' },
  { handWritten: 'ControlLeaseSnapshot', openApi: 'ControlLeaseSnapshot', source: 'production.ts' },
  { handWritten: 'ControlLeaseState', openApi: 'ControlLeaseStateResponse', source: 'production.ts' },
  { handWritten: 'TracePickTask', openApi: 'TracePickTaskResponse', source: 'production.ts' },
  { handWritten: 'TracePlaceTask', openApi: 'TracePlaceTaskResponse', source: 'production.ts' },
  { handWritten: 'TraceDetail', openApi: 'TraceDetailResponse', source: 'production.ts' },
  { handWritten: 'SystemRole', openApi: 'SystemRoleResponse', source: 'production.ts' },
  { handWritten: 'SystemRoles', openApi: 'SystemRolesResponse', source: 'production.ts' },
  { handWritten: 'SystemUser', openApi: 'SystemUserResponse', source: 'production.ts' },
  { handWritten: 'SystemUsers', openApi: 'SystemUsersResponse', source: 'production.ts' },
  { handWritten: 'CommandRequest', openApi: 'CommandRequest', source: 'commands.ts' },
  { handWritten: 'CommandReceipt', openApi: 'CommandAcceptedResponse', source: 'commands.ts' },
  { handWritten: 'CommandStatus', openApi: 'CommandStatusResponse', source: 'commands.ts' },
  { handWritten: 'CommandAuditItem', openApi: 'CommandAuditItemResponse', source: 'audit.ts' },
  { handWritten: 'CommandProjection', openApi: 'CommandProjectionResponse', source: 'runtime.ts' },
  { handWritten: 'BootstrapResponse', openApi: 'BootstrapResponse', source: 'runtime.ts' },
  { handWritten: 'RuntimeSnapshot', openApi: 'RuntimeSnapshotResponse', source: 'runtime.ts' },
  { handWritten: 'DeviceHealth', openApi: 'DeviceHealthResponse', source: 'runtime.ts' },
  { handWritten: 'AlarmProjection', openApi: 'AlarmProjectionResponse', source: 'runtime.ts' },
  { handWritten: 'LoginRequest', openApi: 'LoginRequest', source: 'auth.ts' },
  { handWritten: 'LoginResponse', openApi: 'LoginResponse', source: 'auth.ts' },
  { handWritten: 'CurrentUserResponse', openApi: 'CurrentUserResponse', source: 'auth.ts' },
  { handWritten: 'AntiforgeryTokenResponse', openApi: 'AntiforgeryTokenResponse', source: 'auth.ts' },
  {
    handWritten: 'ProblemDetails',
    openApi: 'ProblemDetails',
    source: 'common.ts',
    handWrittenExtensions: ['code', 'correlationId', 'fieldErrors', 'disabledReason', 'recoveryHint'],
  },
]

/**
 * 从 TypeScript 源码中提取指定名称的 type/interface 定义信息。
 * 支持：
 *   export interface Name { ... }
 *   export interface Name<T> { ... }
 *   export interface Name extends Base { ... }
 *   export type Name = { ... }
 *   export type Name = "a" | "b"  （枚举）
 * 返回 { fields: string[], parent: string|null } 或 { enumValues: string[] } 或 null。
 */
function extractTypeFields(source, typeName) {
  const interfacePattern = new RegExp(
    `export\\s+interface\\s+${typeName}(?:\\s*<[^>]*>)?(?:\\s+extends\\s+([A-Za-z_][A-Za-z0-9_]*))?\\s*\\{`,
    'g',
  )
  const interfaceMatch = interfacePattern.exec(source)
  if (interfaceMatch) {
    const parent = interfaceMatch[1] ?? null
    const startIndex = interfaceMatch.index + interfaceMatch[0].length
    const block = extractBalancedBlock(source, startIndex)
    if (block) {
      const { fields } = extractDepthOneFields(block)
      return { fields, parent }
    }
  }
  const typePattern = new RegExp(`export\\s+type\\s+${typeName}(?:\\s*<[^>]*>)?\\s*=\\s*\\{`, 'g')
  const typeMatch = typePattern.exec(source)
  if (typeMatch) {
    const startIndex = typeMatch.index + typeMatch[0].length
    const block = extractBalancedBlock(source, startIndex)
    if (block) {
      const { fields } = extractDepthOneFields(block)
      return { fields, parent: null }
    }
  }
  // 检查是否为枚举类型：export type Name = "a" | "b";
  const enumPattern = new RegExp(`export\\s+type\\s+${typeName}\\s*=\\s*([^;]+);`)
  const enumMatch = enumPattern.exec(source)
  if (enumMatch) {
    const values = enumMatch[1]
      .split('|')
      .map((part) => part.trim().replace(/^["']|["']$/g, ''))
      .filter(Boolean)
    return { enumValues: values }
  }
  return null
}

/**
 * 解析手写类型字段，递归合并 parent 类型的字段。
 * parent 解析在所有手写源文件中查找。
 */
function resolveHandWrittenFields(sources, typeName, visited = new Set()) {
  if (visited.has(typeName)) return null
  visited.add(typeName)
  for (const source of Object.values(sources)) {
    const extracted = extractTypeFields(source, typeName)
    if (!extracted) continue
    if (extracted.enumValues) return extracted
    let fields = [...extracted.fields]
    if (extracted.parent) {
      const parentResult = resolveHandWrittenFields(sources, extracted.parent, visited)
      if (parentResult?.fields) {
        // parent 字段放在前面，自身字段放在后面
        fields = [...parentResult.fields, ...fields]
      }
    }
    return { fields, parent: extracted.parent }
  }
  return null
}

/**
 * 从 startIndex 处开始（应位于开括号之后）提取到匹配闭括号为止的块内容。
 */
function extractBalancedBlock(source, startIndex) {
  let depth = 1
  let i = startIndex
  let result = ''
  while (i < source.length && depth > 0) {
    const char = source[i]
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

/**
 * 从类型块内容中提取 depth-1 字段名。
 * 通过 brace/bracket/paren 深度跟踪确保只取最外层字段，避免嵌套对象字段污染。
 */
function extractDepthOneFields(block) {
  const fields = []
  let depth = 0
  for (const line of block.split('\n')) {
    const trimmed = line.trim()
    if (!trimmed || trimmed.startsWith('//') || trimmed.startsWith('/*')) continue
    // 检查这一行是否是 depth-0 字段定义（即类型块顶层）
    if (depth === 0) {
      const fieldMatch = line.match(/^\s+(\w+)(\?)?\s*:/)
      if (fieldMatch) fields.push(fieldMatch[1])
    }
    // 更新深度（基于本行的括号变化）
    for (const char of line) {
      if (char === '{' || char === '[' || char === '(') depth++
      else if (char === '}' || char === ']' || char === ')') depth--
    }
  }
  return { fields }
}

/**
 * 读取并合并所有手写 Contract 源文件。
 */
async function loadHandWrittenSources() {
  const files = [
    'domain.ts',
    'commands.ts',
    'runtime.ts',
    'audit.ts',
    'auth.ts',
    'common.ts',
    'observability.ts',
    'production.ts',
    'bom.ts',
  ]
  const sources = {}
  for (const file of files) {
    try {
      sources[file] = await readFile(resolve(contractsDir, file), 'utf8')
    } catch {
      sources[file] = ''
    }
  }
  return sources
}

async function loadGeneratedTypes() {
  try {
    return await readFile(generatedTypesPath, 'utf8')
  } catch {
    return null
  }
}

function formatFieldSet(fields) {
  if (!fields) return '(未找到)'
  if (fields.enumValues) return `enum[${fields.enumValues.join(', ')}]`
  return `[${fields.fields.join(', ')}]`
}

async function main() {
  const generated = await loadGeneratedTypes()
  if (!generated) {
    console.error('[check-contract-drift] 未找到生成的 api-types.ts。')
    console.error('  请先运行：pnpm generate:api-types')
    console.error('  路径：' + generatedTypesPath)
    process.exit(2)
  }
  const handWrittenSources = await loadHandWrittenSources()
  const results = []
  let driftCount = 0
  for (const mapping of TYPE_MAPPING) {
    const handWrittenResult = resolveHandWrittenFields(handWrittenSources, mapping.handWritten)
    const generatedResult = extractTypeFields(generated, mapping.openApi)
    const handWrittenFieldSet = handWrittenResult?.fields ?? handWrittenResult?.enumValues ?? null
    const generatedFieldSet = generatedResult?.fields ?? generatedResult?.enumValues ?? null
    let status
    let detail = ''
    if (!handWrittenFieldSet && !generatedFieldSet) {
      status = 'MISSING_BOTH'
      driftCount++
      detail = `手写 ${mapping.handWritten} 与生成 ${mapping.openApi} 均未找到`
    } else if (!handWrittenFieldSet) {
      status = 'MISSING_HANDWRITTEN'
      driftCount++
      detail = `手写 ${mapping.handWritten} 未找到；生成 ${mapping.openApi} = ${formatFieldSet(generatedResult)}`
    } else if (!generatedFieldSet) {
      status = 'MISSING_GENERATED'
      driftCount++
      detail = `生成 ${mapping.openApi} 未找到；手写 ${mapping.handWritten} = ${formatFieldSet(handWrittenResult)}`
    } else {
      const handSet = new Set(handWrittenFieldSet)
      const genSet = new Set(generatedFieldSet)
      const extensions = new Set(mapping.handWrittenExtensions ?? [])
      const onlyHandWritten = [...handSet].filter((field) => !genSet.has(field) && !extensions.has(field))
      const onlyGenerated = [...genSet].filter((field) => !handSet.has(field))
      const missingExtensions = [...extensions].filter((field) => !handSet.has(field))
      if (onlyHandWritten.length === 0 && onlyGenerated.length === 0 && missingExtensions.length === 0) {
        status = 'MATCH'
        const extensionNote = extensions.size > 0 ? `，含 ${extensions.size} 个 RFC 7807 extension` : ''
        detail = `${mapping.handWritten} ↔ ${mapping.openApi}：${generatedFieldSet.length} 个生成字段全部一致${extensionNote}`
      } else {
        status = 'DRIFT'
        driftCount++
        const parts = []
        if (onlyHandWritten.length > 0) parts.push(`仅手写有：${onlyHandWritten.join(', ')}`)
        if (onlyGenerated.length > 0) parts.push(`仅生成有：${onlyGenerated.join(', ')}`)
        if (missingExtensions.length > 0) {
          parts.push(`缺少约定 extension：${missingExtensions.join(', ')}`)
        }
        detail = `${mapping.handWritten} ↔ ${mapping.openApi}：${parts.join('；')}`
      }
    }
    results.push({ mapping, status, detail })
  }
  console.log('=== DPS Contract Drift Report ===')
  console.log(`生成文件：${generatedTypesPath}`)
  console.log(`检查类型对：${TYPE_MAPPING.length}`)
  console.log('')
  for (const result of results) {
    const symbol = result.status === 'MATCH' ? '[OK]' : result.status === 'DRIFT' ? '[DRIFT]' : '[MISSING]'
    console.log(`${symbol} ${result.detail}`)
  }
  console.log('')
  const matched = results.filter((r) => r.status === 'MATCH').length
  console.log(`一致：${matched} / ${results.length}`)
  console.log(`漂移：${driftCount} / ${results.length}`)
  if (driftCount > 0) {
    console.error(`[check-contract-drift] 检测到 ${driftCount} 处 Contract 漂移，请同步手写与生成类型。`)
    process.exit(1)
  }
  console.log('[check-contract-drift] 无漂移。')
}

main().catch((error) => {
  console.error('[check-contract-drift] 失败：', error)
  process.exit(1)
})
