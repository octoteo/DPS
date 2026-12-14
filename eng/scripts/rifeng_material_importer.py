import sys
import os
import json
import zipfile
import xml.etree.ElementTree as ET
import re
import sqlite3
import uuid
from datetime import datetime, timezone

# Stable UUID namespace for RiFeng materials
NAMESPACE_RIFENG = uuid.UUID('7e98a3c0-6d42-4e89-9a8c-8f4b6d0e1234')

def get_stable_guid(prefix: str, code: str) -> str:
    return str(uuid.uuid5(NAMESPACE_RIFENG, f"{prefix}:{code}"))

def clean_float(val):
    if not val:
        return 0.0
    s = str(val).replace("'", "").replace(",", "").strip()
    try:
        return float(s)
    except:
        return 0.0

def _align_recipe_json(cur, rv_id, def_json, pub_json, new_fg_id, new_pkg_id,
                       material_rows, now_iso, r_name):
    """把配方定义与发布快照内的依赖 ID 钮齐到真实物料。

    存在理由（Why）：
      2026-11-19 的首次导入只 UPDATE 了 recipe_versions 的关系列，没有同步 JSON 快照，
      导致 publication_json.dependencies.packagingMaterial.materialId 仍然指向已停用的原型纸箱。
      ProductionRecipeGate.TryResolve 最后一道闸要求快照包装 ID 与物料清单包装 ID 严格相等，
      于是 428 个可开单成品被全部剔除，接口返回空数组，前端下拉被禁用。

      这里只负责把依赖 ID 与快照字段钮齐；contentHash 由 Server 端 RecipeCompiler 在重新发布时
      重算（本脚本不伪造哈希，避免与真实编译器产生分歧）。
    """
    if not def_json or not pub_json:
        print(f"    WARN 配方 '{r_name}' 缺少 definition/publication JSON，已跳过 JSON 同步")
        return

    try:
        definition = json.loads(def_json)
        publication = json.loads(pub_json)
    except (TypeError, ValueError):
        print(f"    WARN 配方 '{r_name}' 的 JSON 无法解析，已跳过 JSON 同步")
        return

    fg = material_rows.get(new_fg_id)
    pkg = material_rows.get(new_pkg_id)
    if fg is None or pkg is None:
        print(f"    WARN 配方 '{r_name}' 的目标物料档案缺失，已跳过 JSON 同步")
        return

    # 1. 定义内的两个依赖 ID
    definition['finishedMaterialId'] = new_fg_id
    definition['packagingMaterialId'] = new_pkg_id

    # 2. 发布快照内的依赖快照（字段口径同 RecipeCompilationService.Snapshot）
    deps = publication.setdefault('dependencies', {})
    deps['finishedMaterial'] = {
        'materialId': fg['materialId'], 'version': fg['version'], 'code': fg['code'],
        'name': fg['name'], 'kind': fg['kind'], 'status': fg['status'],
    }
    deps['packagingMaterial'] = {
        'materialId': pkg['materialId'], 'version': pkg['version'], 'code': pkg['code'],
        'name': pkg['name'], 'kind': pkg['kind'], 'status': pkg['status'],
        'lengthMm': pkg['lengthMm'], 'widthMm': pkg['widthMm'], 'heightMm': pkg['heightMm'],
        'enabledForPalletizing': pkg['enabledForPalletizing'], 'labelFace': pkg['labelFace'],
    }

    cur.execute(
        "UPDATE recipe_versions SET definition_json = ?, publication_json = ?, updated_at = ? "
        "WHERE recipe_version_id = ?",
        (json.dumps(definition, ensure_ascii=False),
         json.dumps(publication, ensure_ascii=False),
         now_iso, rv_id))
    print(f"    JSON 依赖快照已同步：FG {fg['code']} / PKG {pkg['code']}")


def run_import(excel_path: str, db_path: str):
    print(f"=== Starting RiFeng Material Ingestion ===")
    print(f"Excel File: {excel_path}")
    print(f"Database:   {db_path}")

    if not os.path.exists(excel_path):
        raise FileNotFoundError(f"Excel file not found: {excel_path}")
    if not os.path.exists(db_path):
        raise FileNotFoundError(f"Database not found: {db_path}")

    # 1. Connect to Database and read default tare weight
    conn = sqlite3.connect(db_path)
    cur = conn.cursor()

    cur.execute("SELECT value FROM system_configs WHERE code = 'process.carton.defaultTareWeightKg'")
    row = cur.fetchone()
    default_tare_kg = float(row[0]) if row and row[0] else 1.0
    print(f"Loaded default carton tare weight from system_configs: {default_tare_kg:.3f} kg")

    # 2. Parse Excel Sheet2 with OpenXML
    with zipfile.ZipFile(excel_path, "r") as z:
        shared_strings = []
        if 'xl/sharedStrings.xml' in z.namelist():
            tree = ET.fromstring(z.read('xl/sharedStrings.xml'))
            for si in tree.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}si'):
                t = si.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t')
                if t is not None:
                    shared_strings.append(t.text or '')
                else:
                    text_parts = [r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t').text or '' 
                                  for r in si.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}r')
                                  if r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t') is not None]
                    shared_strings.append(''.join(text_parts))

        wb_tree = ET.fromstring(z.read('xl/workbook.xml'))
        sheets = wb_tree.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}sheets/{http://schemas.openxmlformats.org/spreadsheetml/2006/main}sheet')
        rel_tree = ET.fromstring(z.read('xl/_rels/workbook.xml.rels'))
        rel_map = {rel.attrib['Id']: rel.attrib['Target'] for rel in rel_tree.findall('{http://schemas.openxmlformats.org/package/2006/relationships}Relationship')}

        sheet2_target = 'xl/' + rel_map[sheets[2].attrib['{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id']]
        sheet2_tree = ET.fromstring(z.read(sheet2_target))
        rows = sheet2_tree.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}sheetData/{http://schemas.openxmlformats.org/spreadsheetml/2006/main}row')

        records = []
        for r in rows[1:]:
            row_dict = {}
            is_yellow = False
            for c in r.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}c'):
                ref = c.attrib.get('r')
                col = ''.join([ch for ch in ref if ch.isalpha()])
                s_idx = c.attrib.get('s')
                if s_idx == '6':
                    is_yellow = True
                
                cell_type = c.attrib.get('t')
                val_elem = c.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}v')
                val = val_elem.text if val_elem is not None else ''
                if cell_type == 's' and val:
                    val = shared_strings[int(val)]
                row_dict[col] = val
            row_dict['is_yellow'] = is_yellow
            records.append(row_dict)

    print(f"Total Sheet2 records parsed: {len(records)}")

    # 3. Analyze Cartons (Packaging)
    cartons = {}
    for r in records:
        c_code = r.get('C', '').strip()
        c_desc = r.get('D', '').strip()
        diff = clean_float(r.get('K', '0'))
        is_yellow = r['is_yellow']

        if c_code not in cartons:
            m = re.search(r'(\d+)[xX*×](\d+)[xX*×](\d+)', c_desc)
            if not m:
                raise ValueError(f"Unable to parse dimensions from carton description: {c_desc}")
            dims = (int(m.group(1)), int(m.group(2)), int(m.group(3)))
            cartons[c_code] = {
                'code': c_code,
                'desc': c_desc,
                'dims': dims,
                'diffs': [diff],
                'normal_count': 0 if is_yellow else 1,
                'yellow_count': 1 if is_yellow else 0,
            }
        else:
            cartons[c_code]['diffs'].append(diff)
            if is_yellow:
                cartons[c_code]['yellow_count'] += 1
            else:
                cartons[c_code]['normal_count'] += 1

    print(f"Distinct Cartons identified: {len(cartons)}")

    now_iso = datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%S.%fZ')

    # 4. Prepare SQL inserts / updates within transaction
    cur.execute("PRAGMA foreign_keys = OFF;")
    cur.execute("BEGIN TRANSACTION;")

    try:
        # 0. Ensure 'set' unit of measure exists in sys_dict_data
        cur.execute("""
            INSERT OR IGNORE INTO sys_dict_data (
                id, type_code, label, value, is_enabled, is_system, is_core, order_no, remark, version, updated_by, updated_at
            ) VALUES (
                '01920000-0000-7000-8000-000000000025', 'UnitOfMeasure', '套', 'set', 1, 1, 0, 15,
                '成套包装成品单位', 1, 'system:bootstrap', ?
            )
        """, (now_iso,))

        # A. Mark old test materials as Inactive
        old_test_codes = [
            'XMSU7', 'XMSU8', 'XMSU9', 'DM-600A', 'DM-750B', 'FG-LINE', 'FG-DRAFT-NEW',
            'XMSU7BZ', 'XMSU8BZ', 'XMSU9BZ', 'PACK-C', 'PACK-D', 'PACK-E', 'PACK-F', 'PACK-G',
            'PACK-H', 'PACK-I', 'PACK-J', 'PACK-K', 'PACK-L', 'PKG-LINE', 'PKG-DRAFT-SAMPLE',
            'DM-300C', 'TEST'
        ]
        placeholders = ','.join(['?'] * len(old_test_codes))
        cur.execute(f"""
            UPDATE materials 
            SET status = 'Inactive', updated_at = ? 
            WHERE code IN ({placeholders})
        """, [now_iso] + old_test_codes)
        print(f"Updated {cur.rowcount} legacy test materials to Inactive.")

        # B. Insert/Update 29 Packaging Cartons
        pkg_guid_map = {}
        active_pkg_count = 0
        inactive_pkg_count = 0

        for c_code, info in cartons.items():
            guid = get_stable_guid("pkg", c_code)
            pkg_guid_map[c_code] = guid
            # If ONLY used by yellow items, mark as Inactive
            is_inactive = (info['normal_count'] == 0)
            status = 'Inactive' if is_inactive else 'Active'
            enabled_palletizing = 0 if is_inactive else 1

            # Tare weight calculation
            valid_diffs = [d for d in info['diffs'] if d > 0.1]
            if valid_diffs:
                tare_kg = round(sum(valid_diffs) / len(valid_diffs), 3)
            else:
                tare_kg = default_tare_kg

            notes = "日丰码垛产线标准纸箱包装"
            if is_inactive:
                notes += " (随客户黄色成品物料停用)"
                inactive_pkg_count += 1
            else:
                active_pkg_count += 1

            cur.execute("""
                INSERT INTO materials (
                    material_id, code, code_normalized, name, kind, status,
                    length_mm, width_mm, height_mm, unit_of_measure, barcode, gtin,
                    tare_weight_kg, enabled_for_palletizing, notes, spec, label_face,
                    version, created_at, updated_at
                ) VALUES (?, ?, ?, ?, 'Packaging', ?, ?, ?, ?, 'piece', NULL, NULL, ?, ?, ?, NULL, 'Right', 1, ?, ?)
                ON CONFLICT(material_id) DO UPDATE SET
                    name = excluded.name,
                    status = excluded.status,
                    length_mm = excluded.length_mm,
                    width_mm = excluded.width_mm,
                    height_mm = excluded.height_mm,
                    unit_of_measure = excluded.unit_of_measure,
                    tare_weight_kg = excluded.tare_weight_kg,
                    enabled_for_palletizing = excluded.enabled_for_palletizing,
                    notes = excluded.notes,
                    updated_at = excluded.updated_at
            """, (
                guid, c_code, c_code.upper(), info['desc'], status,
                info['dims'][0], info['dims'][1], info['dims'][2],
                tare_kg, enabled_palletizing, notes,
                now_iso, now_iso
            ))

        print(f"Inserted/Updated 29 Packaging materials: {active_pkg_count} Active, {inactive_pkg_count} Inactive.")

        # C. Insert/Update 579 FinishedGoods
        fg_guid_map = {}
        active_fg_count = 0
        inactive_fg_count = 0

        for r in records:
            m_code = r.get('A', '').strip()
            m_name = r.get('B', '').strip()
            c_code = r.get('C', '').strip()
            raw_unit = r.get('F', '').strip()
            if raw_unit in ['套', 'SET', 'set']:
                unit = 'set'
            elif raw_unit in ['PC', 'PCS', '件', '个', '只']:
                unit = 'piece'
            elif raw_unit in ['KG', 'kg', '千克']:
                unit = 'kg'
            elif raw_unit in ['箱', 'box', 'BOX']:
                unit = 'box'
            else:
                unit = 'set' if raw_unit else 'piece'

            base_qty = r.get('E', '').strip()
            is_yellow = r['is_yellow']

            guid = get_stable_guid("fg", m_code)
            fg_guid_map[m_code] = guid
            status = 'Inactive' if is_yellow else 'Active'
            notes = f"日丰码垛产线成品物料，装箱数量: {base_qty}，对应纸箱: {c_code}"
            if is_yellow:
                notes += " (客户标黄停用物料)"
                inactive_fg_count += 1
            else:
                active_fg_count += 1

            cur.execute("""
                INSERT INTO materials (
                    material_id, code, code_normalized, name, kind, status,
                    length_mm, width_mm, height_mm, unit_of_measure, barcode, gtin,
                    tare_weight_kg, enabled_for_palletizing, notes, spec, label_face,
                    version, created_at, updated_at
                ) VALUES (?, ?, ?, ?, 'FinishedGoods', ?, NULL, NULL, NULL, ?, NULL, NULL, NULL, 0, ?, NULL, NULL, 1, ?, ?)
                ON CONFLICT(material_id) DO UPDATE SET
                    name = excluded.name,
                    status = excluded.status,
                    unit_of_measure = excluded.unit_of_measure,
                    notes = excluded.notes,
                    updated_at = excluded.updated_at
            """, (
                guid, m_code, m_code.upper(), m_name, status,
                unit, notes,
                now_iso, now_iso
            ))

        print(f"Inserted/Updated 579 FinishedGoods materials: {active_fg_count} Active, {inactive_fg_count} Inactive.")

        # D. Upgrade Active Recipes to point to Real RiFeng Materials
        # Mapping old packaging code to real RiFeng carton code and typical active FinishedGoods
        # We select an active FinishedGoods for each carton
        carton_to_active_fg = {}
        for r in records:
            if not r['is_yellow']:
                c_code = r.get('C','').strip()
                m_code = r.get('A','').strip()
                if c_code not in carton_to_active_fg:
                    carton_to_active_fg[c_code] = m_code

        old_pkg_to_real = {
            'XMSU7BZ': '5100000538', # 550x410x380
            'XMSU8BZ': '5100000539', # 420x285x330
            'XMSU9BZ': '5100000544', # 523x275x315
            'PACK-C':   '5100000544', # 523x275x315
            'PACK-D':   '5100000545', # 540x360x465
            'PACK-E':   '5100000546', # 540x360x425
            'PACK-F':   '5100000548', # 693x455x525
            'PACK-G':   '5100000549', # 693x455x425
            'PACK-H':   '5100000550', # 500x240x210
            'PACK-I':   '5100006407', # 615x375x520
            'PACK-J':   '5100006625', # 450x370x455
            'PACK-K':   '5100008714', # 693x455x455
            'PACK-L':   '5100008715', # 693x455x500
        }

        # Check existing recipes and update them
        cur.execute("SELECT recipe_version_id, packaging_material_id, finished_material_id, name, "
                    "definition_json, publication_json FROM recipe_versions")
        recipes = cur.fetchall()
        updated_recipe_count = 0

        # We need a lookup for old packaging IDs
        cur.execute("SELECT material_id, code FROM materials")
        id_to_code = {r[0]: r[1] for r in cur.fetchall()}

        # 物料完整档案，用于重建依赖快照（与 RecipeCompilationService.Snapshot 同口）。
        cur.execute("""
            SELECT material_id, code, name, kind, status, version,
                   length_mm, width_mm, height_mm, enabled_for_palletizing, label_face
            FROM materials
        """)
        material_rows = {
            row[0]: {
                'materialId': row[0], 'code': row[1], 'name': row[2], 'kind': row[3],
                'status': row[4], 'version': row[5],
                'lengthMm': row[6], 'widthMm': row[7], 'heightMm': row[8],
                'enabledForPalletizing': bool(row[9]), 'labelFace': row[10],
            }
            for row in cur.fetchall()
        }

        for rv_id, p_id, f_id, r_name, def_json, pub_json in recipes:
            p_code = id_to_code.get(p_id, '')
            real_pkg_code = old_pkg_to_real.get(p_code)
            if real_pkg_code and real_pkg_code in pkg_guid_map:
                new_pkg_id = pkg_guid_map[real_pkg_code]
                real_fg_code = carton_to_active_fg.get(real_pkg_code)
                new_fg_id = fg_guid_map.get(real_fg_code) if real_fg_code else None

                update_sql = "UPDATE recipe_versions SET packaging_material_id = ?, updated_at = ?"
                params = [new_pkg_id, now_iso]
                if new_fg_id:
                    update_sql += ", finished_material_id = ?"
                    params.append(new_fg_id)
                update_sql += " WHERE recipe_version_id = ?"
                params.append(rv_id)

                cur.execute(update_sql, params)
                updated_recipe_count += 1
                print(f"  Updated Recipe '{r_name}': Pkg {p_code} -> {real_pkg_code}, FG -> {real_fg_code}")

                # 关键修复（Why）：仅在关系列上改 packaging_material_id 会把发布快照与列扯成
                # 不一致：definition_json / publication_json 内部仍然指向旧的原型物料。
                # ProductionRecipeGate 最后一道严格相等校验会把所有成品从可开单候选里剔除，
                # 现场表现为「成品物料无法选择」。因此必须同步重写 JSON 内的依赖快照。
                _align_recipe_json(
                    cur, rv_id, def_json, pub_json,
                    new_fg_id or f_id, new_pkg_id, material_rows, now_iso, r_name)

        print(f"Total recipe versions upgraded: {updated_recipe_count}")

        # Commit transaction
        conn.commit()
        print("✓ All changes successfully committed to database!")

    except Exception as e:
        conn.rollback()
        print(f"❌ Error during import, transaction rolled back: {e}")
        raise
    finally:
        cur.execute("PRAGMA foreign_keys = ON;")
        conn.close()

if __name__ == '__main__':
    if len(sys.argv) < 3:
        print("Usage: python rifeng_material_importer.py <excel_path> <db_path>")
        sys.exit(1)
    run_import(sys.argv[1], sys.argv[2])
