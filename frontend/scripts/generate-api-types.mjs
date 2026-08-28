import { mkdir, readFile, writeFile } from 'node:fs/promises'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { format, resolveConfig } from 'prettier'

const scriptDir = dirname(fileURLToPath(import.meta.url))
const repoRoot = resolve(scriptDir, '..', '..')
const openApiPath = resolve(repoRoot, 'contracts', 'generated', 'openapi.json')
const outputPath = resolve(scriptDir, '..', 'src', 'contracts', 'generated', 'api-types.ts')

const HEADER = `/**
 * 此文件由 generate-api-types.mjs 自动生成，请勿手动编辑。
 * 源：contracts/generated/openapi.json
 * 生成基线：由 tracked OpenAPI artifact 确定（输出不包含 wall-clock timestamp）。
 * 说明：此处仅保留 OpenAPI 描述的 DTO 形状；手写 Zod 投影位于 src/contracts/schemas.ts，
 *       作为运行时 Schema 验证层继续保留。两份定义之间的漂移由 check-contract-drift.mjs 检测。
 */

`

/**
 * 尝试动态加载 openapi-typescript。失败时返回 null，由 fallback 解析器接管。
 * 在离线环境或未安装该依赖时保持可用。
 */
async function tryLoadOpenApiTypescript() {
  try {
    const imported = await import('openapi-typescript')
    const generate = imported.default ?? imported.openapiTS ?? null
    return generate ? { generate, print: imported.astToString ?? null } : null
  } catch {
    return null
  }
}

/**
 * 使用 openapi-typescript 生成 TypeScript 类型。
 */
async function generateWithOpenApiTypescript(spec) {
  const generator = await tryLoadOpenApiTypescript()
  if (!generator) return null
  const output = await generator.generate(spec, {
    exportType: true,
    immutable: false,
    alphabetize: false,
  })
  if (typeof output === 'string') return output
  return generator.print ? generator.print(output) : null
}

/**
 * 将 JSON Schema 类型转换为 TypeScript 类型字符串。
 */
function schemaToTsType(schema, schemas, depth = 0) {
  if (!schema || typeof schema !== 'object') return 'unknown'
  if (schema.$ref) {
    const refName = schema.$ref.split('/').pop()
    return refName
  }
  if (schema.enum) {
    return schema.enum.map((value) => JSON.stringify(value)).join(' | ')
  }
  if (schema.oneOf) {
    return schema.oneOf.map((child) => schemaToTsType(child, schemas, depth + 1)).join(' | ')
  }
  if (schema.allOf) {
    return schema.allOf.map((child) => schemaToTsType(child, schemas, depth + 1)).join(' & ')
  }
  if (schema.anyOf) {
    return schema.anyOf.map((child) => schemaToTsType(child, schemas, depth + 1)).join(' | ')
  }
  const types = Array.isArray(schema.type) ? schema.type : schema.type ? [schema.type] : []
  // 仅含 null 的 schema（例如 oneOf 的分支）直接返回 null 字面量，避免出现 unknown | null。
  if (types.length === 1 && types[0] === 'null') return 'null'
  const isNullable = types.includes('null')
  const nonNullTypes = types.filter((type) => type !== 'null')
  let baseType = 'unknown'
  if (nonNullTypes.length === 0 && schema.properties) {
    baseType = schemaToTsType(
      { type: 'object', properties: schema.properties, required: schema.required },
      schemas,
      depth + 1,
    )
  } else if (nonNullTypes.length === 0) {
    baseType = 'unknown'
  } else if (nonNullTypes.length === 1) {
    const type = nonNullTypes[0]
    if (type === 'object') {
      const properties = schema.properties ?? {}
      const required = new Set(schema.required ?? [])
      const propertyLines = Object.entries(properties).map(([name, child]) => {
        const childType = schemaToTsType(child, schemas, depth + 1)
        const optional = required.has(name) ? '' : '?'
        return `  ${name}${optional}: ${childType}`
      })
      // 无属性对象：additionalProperties 映射为 Record（如 ProblemDetails.errors）；真空对象用 Record<string, unknown>（避免 lint 禁止的 `{}`）。
      const additional = schema.additionalProperties
      baseType =
        propertyLines.length > 0
          ? `{\n${propertyLines.join('\n')}\n}`
          : additional && typeof additional === 'object' && !Array.isArray(additional)
            ? `Record<string, ${schemaToTsType(additional, schemas, depth + 1)}>`
            : 'Record<string, unknown>'
    } else if (type === 'array') {
      const itemType = schemaToTsType(schema.items ?? {}, schemas, depth + 1)
      baseType = `${itemType}[]`
    } else if (type === 'string') {
      baseType = 'string'
    } else if (type === 'integer' || type === 'number') {
      baseType = 'number'
    } else if (type === 'boolean') {
      baseType = 'boolean'
    } else {
      baseType = 'unknown'
    }
  } else {
    // 多种非 null 类型并存（OpenAPI 3.1 多态），合并为联合。
    baseType = nonNullTypes
      .map((type) =>
        schemaToTsType(
          { ...schema, type, properties: type === 'object' ? schema.properties : undefined },
          schemas,
          depth + 1,
        ),
      )
      .join(' | ')
  }
  return isNullable ? `${baseType} | null` : baseType
}

/**
 * Fallback：纯 JavaScript 解析 OpenAPI spec，生成基础 TypeScript 类型。
 * 不依赖任何外部包，保证离线环境可用。
 */
function generateWithFallback(spec) {
  const schemas = spec?.components?.schemas ?? {}
  const lines = []
  lines.push('// 生成方式：fallback 解析器（openapi-typescript 未安装）')
  lines.push('// 警告：仅生成结构形状，不包含 JSON Schema 的 format/pattern 等约束。')
  lines.push('')
  for (const [name, schema] of Object.entries(schemas)) {
    if (schema.enum) {
      lines.push(`export type ${name} = ${schema.enum.map((value) => JSON.stringify(value)).join(' | ')};`)
      lines.push('')
      continue
    }
    const tsType = schemaToTsType(schema, schemas, 0)
    if (tsType.startsWith('{')) {
      lines.push(`export type ${name} = ${tsType};`)
    } else {
      lines.push(`export type ${name} = ${tsType};`)
    }
    lines.push('')
  }
  return lines.join('\n')
}

async function main() {
  const specRaw = await readFile(openApiPath, 'utf8')
  const spec = JSON.parse(specRaw)
  let body
  let generator = 'unknown'
  try {
    const generated = await generateWithOpenApiTypescript(spec)
    if (generated) {
      body = `${generated}\n${generateWithFallback(spec)}`
      generator = 'openapi-typescript+flat-schema-aliases'
    }
  } catch (error) {
    console.warn(`[generate-api-types] openapi-typescript 调用失败，回退到内置解析器：${error.message}`)
  }
  if (!body) {
    body = generateWithFallback(spec)
    generator = 'fallback'
  }
  await mkdir(dirname(outputPath), { recursive: true })
  const schemaCount = Object.keys(spec?.components?.schemas ?? {}).length
  const content = `${HEADER}// Generator: ${generator}\n// Schemas: ${schemaCount}\n\n${body}\n`
  const prettierConfig = (await resolveConfig(outputPath, { editorconfig: true })) ?? {}
  await writeFile(outputPath, await format(content, { ...prettierConfig, parser: 'typescript' }), 'utf8')
  console.log(`[generate-api-types] 已生成 ${outputPath}（generator=${generator}, schemas=${schemaCount}）`)
}

main().catch((error) => {
  console.error('[generate-api-types] 失败：', error)
  process.exit(1)
})
