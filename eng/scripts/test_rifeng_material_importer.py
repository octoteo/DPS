import json
import os
import sqlite3
import sys
import tempfile
import unittest
import uuid
import zipfile
from xml.sax.saxutils import escape

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import rifeng_material_importer as importer


def _new_guid():
    return str(uuid.uuid4())


def _build_workbook(path, rows):
    """构造一个最小但结构真实的 OpenXML 工作簿：Sheet3 承载 BOM 记录。"""
    strings = []
    index_by_text = {}

    def shared_index(text):
        if text not in index_by_text:
            index_by_text[text] = len(strings)
            strings.append(text)
        return index_by_text[text]

    def cell(ref, text, style=None):
        idx = shared_index(str(text))
        style_attr = f' s="{style}"' if style is not None else ''
        return f'<c r="{ref}" t="s"{style_attr}><v>{idx}</v></c>'

    sheet_rows = []
    header = ['成品编码', '成品名称', '纸箱编码', '纸箱描述', '基数', '单位', 'K']
    header_cells = ''.join(cell(f'{chr(65 + i)}1', value) for i, value in enumerate(header))
    sheet_rows.append(f'<row r="1">{header_cells}</row>')
    for row_index, record in enumerate(rows, start=2):
        cells = [
            cell(f'A{row_index}', record['A'], record.get('style')),
            cell(f'B{row_index}', record['B']),
            cell(f'C{row_index}', record['C']),
            cell(f'D{row_index}', record['D']),
            cell(f'E{row_index}', record['E']),
            cell(f'F{row_index}', record['F']),
            cell(f'K{row_index}', record['K'], record.get('style')),
        ]
        sheet_rows.append(f'<row r="{row_index}">{"".join(cells)}</row>')

    ns_main = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
    ns_rel = 'http://schemas.openxmlformats.org/package/2006/relationships'
    ns_office_rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
    workbook = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<workbook xmlns="{ns_main}" xmlns:r="{ns_office_rel}">'
        '<sheets>'
        '<sheet name="Sheet1" sheetId="1" r:id="rId1"/>'
        '<sheet name="Sheet2" sheetId="2" r:id="rId2"/>'
        '<sheet name="BOM" sheetId="3" r:id="rId3"/>'
        '</sheets></workbook>'
    )
    rels = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<Relationships xmlns="{ns_rel}">'
        '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>'
        '<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>'
        '<Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet3.xml"/>'
        '</Relationships>'
    )
    shared_strings = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<sst xmlns="{ns_main}" count="{len(strings)}" uniqueCount="{len(strings)}">'
        + ''.join(f'<si><t>{escape(text)}</t></si>' for text in strings)
        + '</sst>'
    )
    sheet = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<worksheet xmlns="{ns_main}"><sheetData>{"".join(sheet_rows)}</sheetData></worksheet>'
    )
    empty_sheet = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<worksheet xmlns="{ns_main}"><sheetData/></worksheet>'
    )
    with zipfile.ZipFile(path, 'w', compression=zipfile.ZIP_DEFLATED) as archive:
        archive.writestr('xl/workbook.xml', workbook)
        archive.writestr('xl/_rels/workbook.xml.rels', rels)
        archive.writestr('xl/sharedStrings.xml', shared_strings)
        archive.writestr('xl/worksheets/sheet1.xml', empty_sheet)
        archive.writestr('xl/worksheets/sheet2.xml', empty_sheet)
        archive.writestr('xl/worksheets/sheet3.xml', sheet)


def _create_database(db_path):
    conn = sqlite3.connect(db_path)
    conn.executescript("""
        CREATE TABLE system_configs (code TEXT PRIMARY KEY, value TEXT);
        CREATE TABLE sys_dict_data (
            id TEXT PRIMARY KEY, type_code TEXT, label TEXT, value TEXT,
            is_enabled INTEGER, is_system INTEGER, is_core INTEGER, order_no INTEGER,
            remark TEXT, version INTEGER, updated_by TEXT, updated_at TEXT
        );
        CREATE TABLE materials (
            material_id TEXT PRIMARY KEY, code TEXT, code_normalized TEXT, name TEXT,
            kind TEXT, status TEXT, length_mm REAL, width_mm REAL, height_mm REAL,
            unit_of_measure TEXT, barcode TEXT, gtin TEXT, tare_weight_kg REAL,
            enabled_for_palletizing INTEGER, notes TEXT, spec TEXT, label_face TEXT,
            version INTEGER, created_at TEXT, updated_at TEXT
        );
        CREATE TABLE recipe_versions (
            recipe_version_id TEXT PRIMARY KEY, recipe_id TEXT, revision INTEGER,
            code TEXT, name TEXT, lifecycle TEXT, finished_material_id TEXT,
            packaging_material_id TEXT, definition_json TEXT, publication_json TEXT,
            content_hash TEXT, eligibility_status TEXT, version INTEGER,
            updated_at TEXT, is_default INTEGER DEFAULT 0
        );
    """)
    conn.commit()
    return conn


class RifengMaterialImporterImmutabilityTests(unittest.TestCase):
    def setUp(self):
        self.temp_dir = tempfile.TemporaryDirectory(prefix='rifeng-importer-test-')
        self.db_path = os.path.join(self.temp_dir.name, 'production.db')
        self.excel_path = os.path.join(self.temp_dir.name, 'BOM.xlsx')
        self.rows = [
            {'A': '1100010001', 'B': '成品甲', 'C': '5100000545', 'D': '纸箱 540x360x465',
             'E': '24', 'F': '套', 'K': '0.6'},
            {'A': '1100010002', 'B': '成品乙', 'C': '5100000545', 'D': '纸箱 540x360x465',
             'E': '24', 'F': '套', 'K': '0.6'},
            {'A': '1100010999', 'B': '黄色停用成品', 'C': '5100000999', 'D': '纸箱 500x200x100',
             'E': '10', 'F': '套', 'K': '0.3', 'style': '6'},
        ]
        _build_workbook(self.excel_path, self.rows)

    def tearDown(self):
        self.temp_dir.cleanup()

    def _guid(self, prefix, code):
        return importer.get_stable_guid(prefix, code)

    def _seed_recipe(self, conn, rv_id, recipe_id, revision, code, lifecycle,
                     finished_id, packaging_id, def_finished, def_packaging):
        definition = {
            'code': code,
            'name': code,
            'finishedMaterialId': def_finished,
            'packagingMaterialId': def_packaging,
            'patterns': [],
            'layerRule': {},
        }
        publication = {
            'contentHash': f'legacy-hash-{rv_id}',
            'dependencies': {
                'finishedMaterial': {'materialId': def_finished},
                'packagingMaterial': {'materialId': def_packaging},
            },
        }
        conn.execute(
            "INSERT INTO recipe_versions (recipe_version_id, recipe_id, revision, code, name, "
            "lifecycle, finished_material_id, packaging_material_id, definition_json, "
            "publication_json, content_hash, eligibility_status, version, updated_at, is_default) "
            "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'NotEvaluated', 1, '2026-11-19T00:00:00Z', 0)",
            (rv_id, recipe_id, revision, code, code, lifecycle, finished_id, packaging_id,
             json.dumps(definition), json.dumps(publication),
             f'row-hash-{rv_id}'))

    def test_import_never_mutates_recipe_versions_and_emits_controlled_repair_plan(self):
        conn = _create_database(self.db_path)
        old_finished_id = _new_guid()
        old_packaging_id = _new_guid()
        conn.execute(
            "INSERT INTO system_configs (code, value) VALUES (?, ?)",
            ('process.carton.defaultTareWeightKg', '1.0'))
        conn.execute(
            "INSERT INTO materials (material_id, code, code_normalized, name, kind, status, "
            "length_mm, width_mm, height_mm, unit_of_measure, enabled_for_palletizing, version) "
            "VALUES (?, 'FG-LINE', 'FG-LINE', '旧成品', 'FinishedGoods', 'Active', NULL, NULL, NULL, 'piece', 0, 1)",
            (old_finished_id,))
        conn.execute(
            "INSERT INTO materials (material_id, code, code_normalized, name, kind, status, "
            "length_mm, width_mm, height_mm, unit_of_measure, enabled_for_palletizing, version) "
            "VALUES (?, 'PACK-D', 'PACK-D', '旧纸箱', 'Packaging', 'Active', 540, 360, 465, 'box', 1, 1)",
            (old_packaging_id,))

        target_packaging_id = self._guid('pkg', '5100000545')
        target_finished_id = self._guid('fg', '1100010001')

        # 1) 旧版导入前：关系列仍是旧编码、JSON 也是旧编码。导入后计划应给出映射后的真实物料目标。
        fresh_id = _new_guid()
        self._seed_recipe(conn, fresh_id, _new_guid(), 1, 'RCP-FRESH-OLD', 'Published',
                          old_finished_id, old_packaging_id, old_finished_id, old_packaging_id)
        # 2) 旧版导入后存量：关系列已改成新物料，但 definition/publication 仍指旧物料。
        aligned_id = _new_guid()
        self._seed_recipe(conn, aligned_id, _new_guid(), 1, 'RCP-ALIGNED-LEGACY', 'Published',
                          target_finished_id, target_packaging_id, old_finished_id, old_packaging_id)
        # 3) 已完全对齐、JSON 与关系列一致的已发布配方：不应进入待修复计划。
        consistent_id = _new_guid()
        self._seed_recipe(conn, consistent_id, _new_guid(), 1, 'RCP-CONSISTENT', 'Published',
                          target_finished_id, target_packaging_id, target_finished_id, target_packaging_id)
        # 4) 草稿同样只生成计划，导入脚本不直接改配方。
        draft_id = _new_guid()
        self._seed_recipe(conn, draft_id, _new_guid(), 1, 'RCP-DRAFT-OLD', 'Draft',
                          old_finished_id, old_packaging_id, old_finished_id, old_packaging_id)
        conn.commit()
        before_rows = conn.execute(
            "SELECT * FROM recipe_versions ORDER BY recipe_version_id").fetchall()
        conn.close()

        importer.run_import(self.excel_path, self.db_path)

        conn = sqlite3.connect(self.db_path)
        after_rows = conn.execute(
            "SELECT * FROM recipe_versions ORDER BY recipe_version_id").fetchall()
        self.assertEqual(before_rows, after_rows,
                         '导入脚本不得改写任何 recipe_versions 行（JSON、hash、关系列、时间戳都必须原样保留）')

        # 物料主数据导入能力保留：真实纸箱和成品已写入、停用纸箱按黄色规则置 Inactive。
        target_pkg = conn.execute(
            "SELECT status, length_mm, width_mm, height_mm FROM materials WHERE code = '5100000545'"
        ).fetchone()
        self.assertEqual(('Active', 540.0, 360.0, 465.0), target_pkg)
        inactive_pkg = conn.execute(
            "SELECT status, enabled_for_palletizing FROM materials WHERE code = '5100000999'"
        ).fetchone()
        self.assertEqual(('Inactive', 0), inactive_pkg)
        active_fg = conn.execute(
            "SELECT status FROM materials WHERE code = '1100010001'").fetchone()
        self.assertEqual(('Active',), active_fg)
        conn.close()

        plan_path = self.db_path + '.recipe-repair-plan.json'
        self.assertTrue(os.path.exists(plan_path), '导入必须生成受控修订计划供修复工具消费')
        with open(plan_path, 'r', encoding='utf-8') as plan_file:
            plan = json.load(plan_file)
        self.assertEqual(1, plan['schemaVersion'])
        entries = {entry['code']: entry for entry in plan['recipes']}
        self.assertNotIn('RCP-CONSISTENT', entries)
        self.assertEqual(
            {'RCP-FRESH-OLD', 'RCP-ALIGNED-LEGACY', 'RCP-DRAFT-OLD'}, set(entries))
        for code in ('RCP-FRESH-OLD', 'RCP-ALIGNED-LEGACY', 'RCP-DRAFT-OLD'):
            self.assertEqual(target_packaging_id, entries[code]['targetPackagingMaterialId'])
            self.assertEqual(target_finished_id, entries[code]['targetFinishedMaterialId'])
        self.assertEqual('Draft', entries['RCP-DRAFT-OLD']['lifecycle'])
        self.assertEqual(aligned_id, entries['RCP-ALIGNED-LEGACY']['recipeVersionId'])
        self.assertIn('publicationDependencyMismatch', entries['RCP-ALIGNED-LEGACY']['reason'])


if __name__ == '__main__':
    unittest.main()
