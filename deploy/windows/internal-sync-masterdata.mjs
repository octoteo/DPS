import { DatabaseSync } from 'node:sqlite'
import fs from 'node:fs'
import path from 'node:path'

/**
 * DPS 工业一体机主数据无损同步与清洗引擎
 * 
 * 功能职责：
 * 1. 在执行同步前，自动为现场目标数据库生成时间戳快照，确保数据可回滚；
 * 2. 精确同步 12 张核心业务主数据表（物料、托盘、配方、设备台账、点表、工位标定、系统字典等）；
 * 3. 清理测试流水与临时报警数据，确保现场一体机交付时数据库整洁规范；
 * 4. 同步 5 类预置角色与 136 项细粒度权限声明，保留已由现场操作员修改的本地管理员密码。
 */

const sourceDir = process.argv[2] || 'D:/Dev/Domec/DPS/backend/src/Domec.DPS.Server/data'
const destDir = process.argv[3] || 'C:/ProgramData/Domec/DPS'

const srcProdPath = path.join(sourceDir, 'production.db')
const srcIdentPath = path.join(sourceDir, 'identity.db')
const destProdPath = path.join(destDir, 'production.db')
const destIdentPath = path.join(destDir, 'identity.db')

// 1. 自动快照备份：在做任何修改前，保留现场当前状态
const timestamp = new Date().toISOString().replace(/[:.]/g, '-')
const backupDir = path.join(destDir, 'backup', `pre-sync-${timestamp}`)
fs.mkdirSync(backupDir, { recursive: true })

if (fs.existsSync(destProdPath)) {
  fs.copyFileSync(destProdPath, path.join(backupDir, 'production.db'))
  console.log(`  已备份生产库至: ${path.join(backupDir, 'production.db')}`)
}
if (fs.existsSync(destIdentPath)) {
  fs.copyFileSync(destIdentPath, path.join(backupDir, 'identity.db'))
  console.log(`  已备份认证库至: ${path.join(backupDir, 'identity.db')}`)
}

// 2. 同步业务主数据 (production.db)
const srcProd = new DatabaseSync(srcProdPath)
const destProd = new DatabaseSync(destProdPath)

// 需要严格从开发基线同步至现场的核心主数据表白名单
const masterTables = [
  'materials',
  'pallets',
  'packaging_capability_profiles',
  'recipe_versions',
  'device_ledger',
  'device_config_assets',
  'pallet_stations',
  'pallet_station_calibrations',
  'remote_control_policy',
  'sys_dict_types',
  'sys_dict_data',
  'system_configs',
]

// 必须清空的测试/历史动态流水表（确保现场交付环境干净）
const cleanTables = [
  'alarms',
  'batches',
  'box_flows',
  'command_records',
  'device_dispatch_journal',
  'device_inbox',
  'device_outbox',
  'device_write_audit',
  'inspection_events',
  'inspection_seq_cursors',
  'outbox_events',
  'pallet_cycles',
  'pallet_placements',
  'pick_tasks',
  'place_tasks',
  'production_intents',
  'side_effect_audit',
]

// 临时关闭外键检查以防止批量迁移时的循环依赖或顺序问题
destProd.exec('PRAGMA foreign_keys = OFF;')
destProd.exec('BEGIN TRANSACTION;')

try {
  // 清理所有动态流水表
  for (const table of cleanTables) {
    try {
      destProd.exec(`DELETE FROM [${table}];`)
    } catch { }
  }

  // 同步核心主数据表
  for (const table of masterTables) {
    const hasSrc = srcProd.prepare("SELECT name FROM sqlite_master WHERE type='table' AND name=?").get(table)
    if (!hasSrc) continue

    const rows = srcProd.prepare(`SELECT * FROM [${table}]`).all()
    if (rows.length === 0) continue

    destProd.exec(`DELETE FROM [${table}];`)

    const cols = Object.keys(rows[0])
    const colList = cols.map(c => `[${c}]`).join(', ')
    const placeholders = cols.map(() => '?').join(', ')
    const insertStmt = destProd.prepare(`INSERT INTO [${table}] (${colList}) VALUES (${placeholders})`)

    for (const row of rows) {
      insertStmt.run(...cols.map(c => row[c]))
    }
    console.log(`  ✓ 已导入 [${table}]: ${rows.length} 条记录`)
  }

  destProd.exec('COMMIT;')
  destProd.exec('PRAGMA foreign_keys = ON;')
} catch (err) {
  destProd.exec('ROLLBACK;')
  console.error('production.db 同步失败:', err)
  process.exit(1)
} finally {
  srcProd.close()
  destProd.close()
}

// 3. 同步认证库 (identity.db)
if (fs.existsSync(srcIdentPath) && fs.existsSync(destIdentPath)) {
  const srcIdent = new DatabaseSync(srcIdentPath)
  const destIdent = new DatabaseSync(destIdentPath)

  destIdent.exec('BEGIN TRANSACTION;')
  try {
    // 同步角色定义
    const roles = srcIdent.prepare('SELECT * FROM [roles]').all()
    if (roles.length > 0) {
      const roleCols = Object.keys(roles[0])
      const insertRole = destIdent.prepare(`INSERT OR REPLACE INTO [roles] (${roleCols.map(c => `[${c}]`).join(', ')}) VALUES (${roleCols.map(() => '?').join(', ')})`)
      for (const r of roles) {
        insertRole.run(...roleCols.map(c => r[c]))
      }
      console.log(`  ✓ 已同步预置角色: ${roles.length} 个`)
    }

    // 同步权限声明
    const claims = srcIdent.prepare('SELECT * FROM [role_claims]').all()
    if (claims.length > 0) {
      destIdent.exec('DELETE FROM [role_claims];')
      const claimCols = Object.keys(claims[0])
      const insertClaim = destIdent.prepare(`INSERT INTO [role_claims] (${claimCols.map(c => `[${c}]`).join(', ')}) VALUES (${claimCols.map(() => '?').join(', ')})`)
      for (const c of claims) {
        insertClaim.run(...claimCols.map(k => c[k]))
      }
      console.log(`  ✓ 已同步系统权限: ${claims.length} 条`)
    }

    // 确保管理员账户具备 Admin 角色（注意：不覆盖 users 表以保留现场已修改密码）
    const adminUser = destIdent.prepare("SELECT Id FROM [users] WHERE UserName='admin'").get()
    const adminRole = destIdent.prepare("SELECT Id FROM [roles] WHERE NormalizedName='ADMIN' OR Name='Admin'").get()
    if (adminUser && adminRole) {
      destIdent.prepare("INSERT OR IGNORE INTO [user_roles] (UserId, RoleId) VALUES (?, ?)").run(adminUser.Id, adminRole.Id)
    }

    destIdent.exec('COMMIT;')
  } catch (err) {
    destIdent.exec('ROLLBACK;')
    console.error('identity.db 同步失败:', err)
    process.exit(1)
  } finally {
    srcIdent.close()
    destIdent.close()
  }
}
