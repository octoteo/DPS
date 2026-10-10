import type { RecipeSaveDraftPayload } from '@/contracts/domain'

export interface RecipeTemplateItem {
  id: string
  code: string
  name: string
  description: string
  cartonSpec: string
  cartonDimensions: { length: number; width: number; height: number }
  unitWeightKg: number
  totalBoxes: number
  layerCount: number
  patternType: string
  tags: string[]
  finishedMaterialCode: string
  packagingMaterialCode: string
  buildPayload: (materials: Array<{ id: string; code: string }>) => RecipeSaveDraftPayload
}

export const RECIPE_TEMPLATES: RecipeTemplateItem[] = [
  {
    id: 'tpl-std-interlock',
    code: 'RCP-STD-INTERLOCK',
    name: '标准砖砌交错垛模板',
    description: '中型标准纸箱 100% 满铺交错互锁，奇偶层旋转咬合，抗倾覆稳定性极佳。',
    cartonSpec: '400 × 300 × 250 mm',
    cartonDimensions: { length: 400, width: 300, height: 250 },
    unitWeightKg: 20.0,
    totalBoxes: 40,
    layerCount: 4,
    patternType: '砖砌交错 / 奇偶互锁',
    tags: ['标准箱', '40箱/垛', '高稳定性'],
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PKG-LINE',
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === 'FG-LINE')?.id || ''
      const pkg = materials.find((m) => m.code === 'PKG-LINE')?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: 'RCP-STD-INTERLOCK',
        name: '标准砖砌交错垛模板',
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 20.0,
        layerRule: {
          kind: 'Alternating',
          primaryPatternKey: 'A',
          alternatePatternKey: 'B',
          layerCount: 4,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 200, yMm: 150, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 600, yMm: 150, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 1000, yMm: 150, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 200, yMm: 450, rotation: 'Deg0', labelFace: 'Left' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 600, yMm: 450, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 1000, yMm: 450, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 150, yMm: 800, rotation: 'Deg90', labelFace: 'Left' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 450, yMm: 800, rotation: 'Deg90', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 9, xMm: 750, yMm: 800, rotation: 'Deg90', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 10, xMm: 1050, yMm: 800, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
          {
            key: 'B',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 150, yMm: 200, rotation: 'Deg90', labelFace: 'Left' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 450, yMm: 200, rotation: 'Deg90', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 750, yMm: 200, rotation: 'Deg90', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 1050, yMm: 200, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 200, yMm: 550, rotation: 'Deg0', labelFace: 'Left' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 600, yMm: 550, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 1000, yMm: 550, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 200, yMm: 850, rotation: 'Deg0', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 9, xMm: 600, yMm: 850, rotation: 'Deg0', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 10, xMm: 1000, yMm: 850, rotation: 'Deg0', labelFace: 'Back' },
            ],
          },
        ],
      }
    },
  },
  {
    id: 'tpl-pinwheel-01',
    code: 'RCP-PINWHEEL-01',
    name: '长箱正交矩阵垛模板',
    description: '适用于长宽比较大的长条纸箱，正交阵列密铺，四周外向标签可见性好。',
    cartonSpec: '500 × 240 × 210 mm',
    cartonDimensions: { length: 500, width: 240, height: 210 },
    unitWeightKg: 12.0,
    totalBoxes: 40,
    layerCount: 4,
    patternType: '正交紧凑阵列',
    tags: ['长条箱', '40箱/垛', '标签朝外'],
    finishedMaterialCode: 'DM-750B',
    packagingMaterialCode: 'PACK-H',
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === 'DM-750B')?.id || ''
      const pkg = materials.find((m) => m.code === 'PACK-H')?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: 'RCP-PINWHEEL-01',
        name: '长箱正交矩阵垛模板',
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 12.0,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 4,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 120, yMm: 250, rotation: 'Deg90', labelFace: 'Left' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 360, yMm: 250, rotation: 'Deg90', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 600, yMm: 250, rotation: 'Deg90', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 840, yMm: 250, rotation: 'Deg90', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1080, yMm: 250, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 120, yMm: 750, rotation: 'Deg90', labelFace: 'Left' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 360, yMm: 750, rotation: 'Deg90', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 600, yMm: 750, rotation: 'Deg90', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 9, xMm: 840, yMm: 750, rotation: 'Deg90', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 10, xMm: 1080, yMm: 750, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: 'tpl-heavy-load',
    code: 'RCP-HEAVY-LOAD',
    name: '重载大件对齐垛模板',
    description: '单箱大尺寸、高承重规格，2×2 规整平放，重心极低，适合大型电子与机电产品。',
    cartonSpec: '550 × 410 × 380 mm',
    cartonDimensions: { length: 550, width: 410, height: 380 },
    unitWeightKg: 25.0,
    totalBoxes: 12,
    layerCount: 3,
    patternType: '双列对称对齐',
    tags: ['大件大箱', '12箱/垛', '重载稳固'],
    finishedMaterialCode: 'XMSU7',
    packagingMaterialCode: 'XMSU7BZ',
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === 'XMSU7')?.id || ''
      const pkg = materials.find((m) => m.code === 'XMSU7BZ')?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: 'RCP-HEAVY-LOAD',
        name: '重载大件对齐垛模板',
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 25.0,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 3,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 325, yMm: 295, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 875, yMm: 295, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 325, yMm: 705, rotation: 'Deg0', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 875, yMm: 705, rotation: 'Deg0', labelFace: 'Back' },
            ],
          },
        ],
      }
    },
  },
  {
    id: 'tpl-vol-interlock',
    code: 'RCP-VOL-INTERLOCK',
    name: '高容积交替互锁垛模板',
    description: '高容积率排布，多列纵横咬合，适应主流电商与消费品包装箱。',
    cartonSpec: '420 × 285 × 330 mm',
    cartonDimensions: { length: 420, width: 285, height: 330 },
    unitWeightKg: 15.0,
    totalBoxes: 32,
    layerCount: 4,
    patternType: '多列纵横互锁',
    tags: ['中高箱', '32箱/垛', '高容积率'],
    finishedMaterialCode: 'XMSU8',
    packagingMaterialCode: 'XMSU8BZ',
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === 'XMSU8')?.id || ''
      const pkg = materials.find((m) => m.code === 'XMSU8BZ')?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: 'RCP-VOL-INTERLOCK',
        name: '高容积交替互锁垛模板',
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 15.0,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 4,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 250, yMm: 180, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 670, yMm: 180, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 1030, yMm: 250, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 250, yMm: 465, rotation: 'Deg0', labelFace: 'Left' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 670, yMm: 465, rotation: 'Deg0', labelFace: 'Front' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 1030, yMm: 670, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 250, yMm: 750, rotation: 'Deg0', labelFace: 'Back' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 670, yMm: 750, rotation: 'Deg0', labelFace: 'Back' },
            ],
          },
        ],
      }
    },
  },
]
