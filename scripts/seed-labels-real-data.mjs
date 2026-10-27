import { execSync } from 'node:child_process';
import { writeFileSync, unlinkSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const dbPaths = [
  'C:\\ProgramData\\Domec\\DPS\\production.db',
  'D:\\Dev\\Domec\\DPS\\backend\\src\\Domec.DPS.Server\\data\\production.db'
];

const snapshotRCP_D = JSON.stringify({
  recipeVersionId: '9ab2f77b-ed57-4024-a1ef-4d2565f9c9c5',
  recipeId: '71dc1e0a-faf3-4b25-9046-c2f39415e698',
  recipeRevision: 1,
  recipeVersion: 5,
  recipeCode: 'RCP-BASE-D',
  recipeName: '七箱正交错缝-540×360（28箱/4层）',
  finishedMaterialId: 'bc1d471a-6ecb-4f39-8a3b-ca0134aaa2c9',
  finishedMaterialVersion: 1,
  finishedMaterialCode: 'FG-LINE',
  packagingMaterialId: '2ba53bbc-9249-4bef-ae03-4451bac54971',
  packagingMaterialVersion: 1,
  packagingMaterialCode: 'PKG-540360',
  layerCount: 4,
  totalBoxes: 28,
  nominalPackedUnitWeightKg: 19.825,
  contentHash: 'd41d8cd98f00b204e9800998ecf8427e',
  ruleSetVersion: 'vacuum-gripper/v1',
  positions: [],
  packagingMaterialLengthMm: 540,
  packagingMaterialWidthMm: 360,
  packagingMaterialHeightMm: 250
}).replace(/'/g, "''");

const snapshotRCP_B = JSON.stringify({
  recipeVersionId: '422c520d-3ca2-4213-8b6d-add3e41aadf6',
  recipeId: '9172c204-fa07-42d7-96d4-bad0861127d9',
  recipeRevision: 1,
  recipeVersion: 5,
  recipeCode: 'RCP-BASE-B',
  recipeName: '标准九箱正交-420×285（54箱/6层）',
  finishedMaterialId: 'bc1d471a-6ecb-4f39-8a3b-ca0134aaa2c9',
  finishedMaterialVersion: 1,
  finishedMaterialCode: 'FG-LINE',
  packagingMaterialId: 'cf54c23f-8c9e-4997-bde1-51db3fff0b7b',
  packagingMaterialVersion: 1,
  packagingMaterialCode: 'XMSU8BZ',
  layerCount: 6,
  totalBoxes: 54,
  nominalPackedUnitWeightKg: 17.500,
  contentHash: 'd41d8cd98f00b204e9800998ecf8427e',
  ruleSetVersion: 'vacuum-gripper/v1',
  positions: [],
  packagingMaterialLengthMm: 420,
  packagingMaterialWidthMm: 285,
  packagingMaterialHeightMm: 330
}).replace(/'/g, "''");

const snapshotRCP_C = JSON.stringify({
  recipeVersionId: '9ba57057-594c-4bf4-b09f-9d8e9b644e85',
  recipeId: '9f19b051-4ba3-4869-ace6-82941b53bbd9',
  recipeRevision: 1,
  recipeVersion: 5,
  recipeCode: 'RCP-BASE-C',
  recipeName: '双列风车互锁-523×275（60箱/6层）',
  finishedMaterialId: 'bc1d471a-6ecb-4f39-8a3b-ca0134aaa2c9',
  finishedMaterialVersion: 1,
  finishedMaterialCode: 'FG-LINE',
  packagingMaterialId: '4de5bc2b-f882-4af5-b44c-a4f1e24ec99c',
  packagingMaterialVersion: 1,
  packagingMaterialCode: 'XMSU9BZ',
  layerCount: 6,
  totalBoxes: 60,
  nominalPackedUnitWeightKg: 29.000,
  contentHash: 'd41d8cd98f00b204e9800998ecf8427e',
  ruleSetVersion: 'vacuum-gripper/v1',
  positions: [],
  packagingMaterialLengthMm: 523,
  packagingMaterialWidthMm: 275,
  packagingMaterialHeightMm: 315
}).replace(/'/g, "''");

const snapshotRCP_F = JSON.stringify({
  recipeVersionId: '63a0dda7-3083-4bf4-8162-d8faaef3b39a',
  recipeId: 'db8c9199-b2ce-4782-a040-fb2d22b04bca',
  recipeRevision: 1,
  recipeVersion: 4,
  recipeCode: 'RCP-BASE-F',
  recipeName: '超大五箱风车-693×455（20箱/4层）',
  finishedMaterialId: 'bc1d471a-6ecb-4f39-8a3b-ca0134aaa2c9',
  finishedMaterialVersion: 1,
  finishedMaterialCode: 'FG-LINE',
  packagingMaterialId: '2aa79f3d-5db4-428a-ba2a-66b04fde6f39',
  packagingMaterialVersion: 1,
  packagingMaterialCode: 'PKG-693455',
  layerCount: 4,
  totalBoxes: 20,
  nominalPackedUnitWeightKg: 26.570,
  contentHash: 'd41d8cd98f00b204e9800998ecf8427e',
  ruleSetVersion: 'vacuum-gripper/v1',
  positions: [],
  packagingMaterialLengthMm: 693,
  packagingMaterialWidthMm: 455,
  packagingMaterialHeightMm: 380
}).replace(/'/g, "''");

const sql = `
BEGIN TRANSACTION;

-- 1. 已完成分流 (Upper)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'RF20261027150651', NULL, '9ab2f77b-ed57-4024-a1ef-4d2565f9c9c5', '${snapshotRCP_D}', 'Routed', 1,
    1001, 'Upper', 19.82, 'kg', 'Good', 'Fresh', 1,
    19.825, 18.200, 'Bound', '2026-10-27T15:06:51.000Z', '2026-10-27T15:07:30.000Z'
);

-- 2. 机械手抓取中 (Lower)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'RF20261027150822', NULL, '422c520d-3ca2-4213-8b6d-add3e41aadf6', '${snapshotRCP_B}', 'Picking', 1,
    1002, 'Lower', 17.48, 'kg', 'Good', 'Fresh', 1,
    17.500, 16.000, 'Bound', '2026-10-27T15:08:22.000Z', '2026-10-27T15:09:15.000Z'
);

-- 3. 分流中 (Upper)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'RF20261027151034', NULL, '9ba57057-594c-4bf4-b09f-9d8e9b644e85', '${snapshotRCP_C}', 'Routing', 1,
    1003, 'Upper', 29.05, 'kg', 'Good', 'Fresh', 1,
    29.000, 27.500, 'Bound', '2026-10-27T15:10:34.000Z', '2026-10-27T15:11:05.000Z'
);

-- 4. 人工码垛区旁路溢流 (Manual 旁路防死锁)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'RF20261027151520', NULL, '63a0dda7-3083-4bf4-8162-d8faaef3b39a', '${snapshotRCP_F}', 'Routed', 1,
    1004, 'Manual', 26.55, 'kg', 'Good', 'Fresh', 1,
    26.570, 25.000, 'Bound', '2026-10-27T15:15:20.000Z', '2026-10-27T15:16:10.000Z'
);

-- 5. 称重中
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'RF20261027151800', NULL, '422c520d-3ca2-4213-8b6d-add3e41aadf6', '${snapshotRCP_B}', 'Weighing', 1,
    1005, NULL, NULL, 'kg', 'Unknown', 'Unknown', 0,
    17.500, 16.000, 'Bound', '2026-10-27T15:18:00.000Z', '2026-10-27T15:18:25.000Z'
);

-- 6. 刚扫码识别 (Identified)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'RF20261027152015', NULL, '9ab2f77b-ed57-4024-a1ef-4d2565f9c9c5', '${snapshotRCP_D}', 'Identified', 1,
    1006, NULL, NULL, 'kg', 'Unknown', 'Unknown', 0,
    19.825, 18.200, 'Bound', '2026-10-27T15:20:15.000Z', '2026-10-27T15:20:15.000Z'
);

-- 7. 待补录物料 (Pending - 已称重，未关联配方)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'RF20261027152230', NULL, '', '', 'Weighed', 1,
    1007, NULL, 19.83, 'kg', 'Good', 'Fresh', 1,
    19.825, 18.200, 'Pending', '2026-10-27T15:22:30.000Z', '2026-10-27T15:23:00.000Z'
);

-- 8. 待补录物料 (Pending - 刚识别，未关联配方)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at
) VALUES (
    'BOX-20261027-0092', NULL, '', '', 'Identified', 1,
    1008, NULL, NULL, 'kg', 'Unknown', 'Unknown', 0,
    17.500, NULL, 'Pending', '2026-10-27T15:25:00.000Z', '2026-10-27T15:25:00.000Z'
);

-- 9. 码垛结案历史记录 (Placed)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at, ended_at
) VALUES (
    'RF20261027145011', NULL, '9ab2f77b-ed57-4024-a1ef-4d2565f9c9c5', '${snapshotRCP_D}', 'Placed', 1,
    999, 'Upper', 19.82, 'kg', 'Good', 'Fresh', 1,
    19.825, 18.200, 'Bound', '2026-10-27T14:50:11.000Z', '2026-10-27T14:55:00.000Z', '2026-10-27T14:55:00.000Z'
);

-- 10. 超差剔除历史记录 (RejectedNg)
INSERT OR REPLACE INTO box_flows (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, route, weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    verdict, judgment_reason,
    gross_weight_kg, net_weight_kg, material_binding_status, identified_at, updated_at, ended_at
) VALUES (
    'RF20261027144502', NULL, '9ab2f77b-ed57-4024-a1ef-4d2565f9c9c5', '${snapshotRCP_D}', 'RejectedNg', 1,
    998, NULL, 15.20, 'kg', 'Good', 'Fresh', 1,
    'Ng', '实测重量(15.20kg)与标称毛重(19.825kg)超差超出±5%公差允许范围',
    19.825, 18.200, 'Bound', '2026-10-27T14:45:02.000Z', '2026-10-27T14:46:12.000Z', '2026-10-27T14:46:12.000Z'
);

COMMIT;
`;

const tempFile = join(tmpdir(), `seed_labels_${Date.now()}.sql`);
writeFileSync(tempFile, sql, 'utf8');

for (const dbPath of dbPaths) {
  try {
    execSync(`sqlite3 "${dbPath}" ".read ${tempFile.replace(/\\/g, '/')}"`, { stdio: 'pipe' });
    console.log(`Successfully injected seed data into ${dbPath}`);
  } catch (err) {
    console.error(`Failed to inject into ${dbPath}:`, err.message);
  }
}

try { unlinkSync(tempFile); } catch {}
