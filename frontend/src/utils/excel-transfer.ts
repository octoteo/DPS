import * as XLSX from 'xlsx'

export interface ExcelColumnDef<T extends Record<string, unknown> = Record<string, unknown>> {
  key: keyof T & string
  header: string
  aliases?: string[]
  required?: boolean
  type?: 'string' | 'number' | 'datetime'
  example?: string | number
  width?: number
}

export interface ExcelParseError {
  rowNumber: number
  message: string
}

export interface ExcelParseResult<T> {
  rows: T[]
  errors: ExcelParseError[]
  totalRawRows: number
}

function safeToString(value: unknown): string {
  if (typeof value === 'string') return value
  if (typeof value === 'number' || typeof value === 'boolean') return String(value)
  if (value instanceof Date && !Number.isNaN(value.getTime())) return value.toISOString()
  return ''
}

function normalizeHeader(value: unknown): string {
  return safeToString(value)
    .trim()
    .toLowerCase()
    .replace(/[\s_()（）\-:：]/g, '')
}

function parseOptionalNumber(raw: unknown): number | null {
  if (raw === null || raw === undefined) return null
  const text = safeToString(raw).trim()
  if (!text) return null
  const num = Number(text)
  return Number.isFinite(num) ? num : Number.NaN
}

function parseOptionalDateTime(raw: unknown): string | null {
  if (raw === null || raw === undefined) return null
  if (raw instanceof Date && !Number.isNaN(raw.getTime())) {
    return raw.toISOString()
  }
  const text = safeToString(raw).trim()
  if (!text) return null
  const ms = Date.parse(text)
  return Number.isNaN(ms) ? null : new Date(ms).toISOString()
}

/**
 * 下载标准 Excel 导入模板（含表头与示例行）。
 */
export function downloadExcelTemplate<T extends Record<string, unknown>>(
  fileName: string,
  sheetName: string,
  columns: ExcelColumnDef<T>[],
): void {
  const headers = columns.map((c) => c.header)
  const exampleRow = columns.map((c) => c.example ?? '')
  const ws = XLSX.utils.aoa_to_sheet([headers, exampleRow])
  ws['!cols'] = columns.map((c) => ({ wch: c.width ?? Math.max(c.header.length * 2 + 4, 16) }))
  const wb = XLSX.utils.book_new()
  XLSX.utils.book_append_sheet(wb, ws, sheetName)
  XLSX.writeFile(wb, fileName.endsWith('.xlsx') ? fileName : `${fileName}.xlsx`)
}

/**
 * 导出列表数据为 Excel (.xlsx)。
 */
export function exportToExcel<T extends Record<string, unknown>>(
  fileName: string,
  sheetName: string,
  columns: ExcelColumnDef<T>[],
  rows: T[],
): void {
  const headers = columns.map((c) => c.header)
  const data = rows.map((row) =>
    columns.map((c) => {
      const val = row[c.key]
      return val === null || val === undefined ? '' : val
    }),
  )
  const ws = XLSX.utils.aoa_to_sheet([headers, ...data])
  ws['!cols'] = columns.map((c) => ({ wch: c.width ?? Math.max(c.header.length * 2 + 4, 16) }))
  const wb = XLSX.utils.book_new()
  XLSX.utils.book_append_sheet(wb, ws, sheetName)
  XLSX.writeFile(wb, fileName.endsWith('.xlsx') ? fileName : `${fileName}.xlsx`)
}

/**
 * 通用 Excel / CSV 解析器：按表头名称与别名智能匹配列，支持缺省可选列（兼容两列快捷导入）。
 */
export async function parseExcelFile<T extends Record<string, unknown>>(
  file: File,
  columns: ExcelColumnDef<T>[],
): Promise<ExcelParseResult<T>> {
  const buffer = await file.arrayBuffer()
  const wb = XLSX.read(buffer, { type: 'array', cellDates: true })
  const firstSheetName = wb.SheetNames[0]
  if (!firstSheetName) {
    return { rows: [], errors: [{ rowNumber: 0, message: 'Excel 文件不包含任何工作表。' }], totalRawRows: 0 }
  }

  const ws = wb.Sheets[firstSheetName]
  if (!ws) {
    return { rows: [], errors: [{ rowNumber: 0, message: '无法读取工作表内容。' }], totalRawRows: 0 }
  }
  const matrix = XLSX.utils.sheet_to_json<unknown[]>(ws, { header: 1, defval: '' })
  if (matrix.length < 2) {
    return { rows: [], errors: [{ rowNumber: 0, message: '文件内容为空或缺少数据行。' }], totalRawRows: 0 }
  }

  const rawHeaders = (matrix[0] ?? []).map(normalizeHeader)
  const colIndexMap = new Map<string, number>()

  for (const col of columns) {
    const candidates = [col.header, col.key, ...(col.aliases ?? [])].map(normalizeHeader)
    const idx = rawHeaders.findIndex((h) => h && candidates.includes(h))
    if (idx >= 0) {
      colIndexMap.set(col.key, idx)
    }
  }

  const missingRequired = columns.filter((c) => c.required && !colIndexMap.has(c.key))
  if (missingRequired.length > 0) {
    return {
      rows: [],
      errors: [
        {
          rowNumber: 1,
          message: `缺少必填列：${missingRequired.map((c) => c.header).join('、')}`,
        },
      ],
      totalRawRows: matrix.length - 1,
    }
  }

  const rows: T[] = []
  const errors: ExcelParseError[] = []

  for (let i = 1; i < matrix.length; i++) {
    const rawRow = matrix[i] ?? []
    const isBlankRow = rawRow.every((cell) => safeToString(cell).trim() === '')
    if (isBlankRow) continue

    const record: Record<string, unknown> = {}
    let rowFailed = false

    for (const col of columns) {
      const idx = colIndexMap.get(col.key)
      const cell = idx !== undefined ? rawRow[idx] : undefined

      if (col.type === 'number') {
        const num = parseOptionalNumber(cell)
        if (num !== null && Number.isNaN(num)) {
          errors.push({ rowNumber: i + 1, message: `列「${col.header}」数值格式无效` })
          rowFailed = true
          break
        }
        if (col.required && num === null) {
          errors.push({ rowNumber: i + 1, message: `列「${col.header}」不能为空` })
          rowFailed = true
          break
        }
        record[col.key] = num
      } else if (col.type === 'datetime') {
        record[col.key] = parseOptionalDateTime(cell)
      } else {
        const text = safeToString(cell).trim()
        if (col.required && !text) {
          errors.push({ rowNumber: i + 1, message: `列「${col.header}」不能为空` })
          rowFailed = true
          break
        }
        record[col.key] = text || null
      }
    }

    if (!rowFailed) {
      rows.push(record as T)
    }
  }

  return { rows, errors, totalRawRows: matrix.length - 1 }
}
