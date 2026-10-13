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
  category: 'baseline' | 'example'
  finishedMaterialCode: string
  packagingMaterialCode: string
  buildPayload: (materials: Array<{ id: string; code: string }>) => RecipeSaveDraftPayload
}

export const RECIPE_TEMPLATES: RecipeTemplateItem[] = [
  {
    id: "tpl-rcp-base-a",
    code: "RCP-BASE-A",
    name: "基线A-550×410×380 (30箱/5层)",
    description: "客户已确认生产包装规格基线 A。单层 6 箱，总高 1900 mm，标重 21.39 kg/箱，整托载荷 641.7 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "550 × 410 × 380 mm",
    cartonDimensions: {"length":550,"width":410,"height":380},
    unitWeightKg: 21.39,
    totalBoxes: 30,
    layerCount: 5,
    patternType: "客户基线 / 居中对齐",
    tags: ["基线A","30箱/垛","5层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "XMSU7BZ",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "XMSU7BZ")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-A",
        name: "基线A-550×410×380 (30箱/5层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 21.39,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 5,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 290, yMm: 325, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 700, yMm: 325, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 1110, yMm: 325, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 290, yMm: 875, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 700, yMm: 875, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 1110, yMm: 875, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-b",
    code: "RCP-BASE-B",
    name: "基线B-420×285×330 (48箱/6层·中间留空)",
    description: "客户生产包装规格基线 B 重构。单层 8 箱回字居中中空垛，中心留空，总高 1980 mm，整托载荷 840.0 kg。100% 标签朝外无视线死角。",
    cartonSpec: "420 × 285 × 330 mm",
    cartonDimensions: {"length":420,"width":285,"height":330},
    unitWeightKg: 17.5,
    totalBoxes: 48,
    layerCount: 6,
    patternType: "客户基线 / 回字中空",
    tags: ["基线B","48箱/垛","6层","中间留空","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "XMSU8BZ",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "XMSU8BZ")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-B",
        name: "基线B-420×285×330 (48箱/6层·中间留空)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 17.5,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 6,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 415, yMm: 210, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 700, yMm: 210, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 985, yMm: 210, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 210, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1190, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 415, yMm: 990, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 700, yMm: 990, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 985, yMm: 990, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-c",
    code: "RCP-BASE-C",
    name: "基线C-523×275×315 (60箱/6层)",
    description: "客户已确认生产包装规格基线 C。单层 10 箱，总高 1890 mm，标重 29 kg/箱，整托载荷 1740.0 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "523 × 275 × 315 mm",
    cartonDimensions: {"length":523,"width":275,"height":315},
    unitWeightKg: 29,
    totalBoxes: 60,
    layerCount: 6,
    patternType: "客户基线 / 居中对齐",
    tags: ["基线C","60箱/垛","6层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "XMSU9BZ",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "XMSU9BZ")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-C",
        name: "基线C-523×275×315 (60箱/6层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 29,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 6,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 150, yMm: 338.5, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 425, yMm: 338.5, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 700, yMm: 338.5, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 975, yMm: 338.5, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1250, yMm: 338.5, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 150, yMm: 861.5, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 425, yMm: 861.5, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 700, yMm: 861.5, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 9, xMm: 975, yMm: 861.5, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 10, xMm: 1250, yMm: 861.5, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-d",
    code: "RCP-BASE-D",
    name: "基线D-540×360×465 (28箱/4层)",
    description: "客户已确认生产包装规格基线 D。单层 7 箱，总高 1860 mm，标重 19.825 kg/箱，整托载荷 555.1 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "540 × 360 × 465 mm",
    cartonDimensions: {"length":540,"width":360,"height":465},
    unitWeightKg: 19.825,
    totalBoxes: 28,
    layerCount: 4,
    patternType: "客户基线 / 居中互锁",
    tags: ["基线D","28箱/垛","4层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-D",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-D")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-D",
        name: "基线D-540×360×465 (28箱/4层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 19.825,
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
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 340, yMm: 240, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 340, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 340, yMm: 960, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 790, yMm: 330, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1150, yMm: 330, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 790, yMm: 870, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 1150, yMm: 870, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-e",
    code: "RCP-BASE-E",
    name: "基线E-540×360×425 (35箱/5层)",
    description: "客户已确认生产包装规格基线 E。单层 7 箱，总高 2125 mm，标重 21.96 kg/箱，整托载荷 768.6 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "540 × 360 × 425 mm",
    cartonDimensions: {"length":540,"width":360,"height":425},
    unitWeightKg: 21.96,
    totalBoxes: 35,
    layerCount: 5,
    patternType: "客户基线 / 居中互锁",
    tags: ["基线E","35箱/垛","5层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-E",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-E")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-E",
        name: "基线E-540×360×425 (35箱/5层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 21.96,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 5,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 340, yMm: 240, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 340, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 340, yMm: 960, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 790, yMm: 330, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1150, yMm: 330, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 790, yMm: 870, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 1150, yMm: 870, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-f",
    code: "RCP-BASE-F",
    name: "基线F-693×455×525 (20箱/4层)",
    description: "客户已确认生产包装规格基线 F。单层 5 箱，总高 2100 mm，标重 26.57 kg/箱，整托载荷 531.4 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "693 × 455 × 525 mm",
    cartonDimensions: {"length":693,"width":455,"height":525},
    unitWeightKg: 26.57,
    totalBoxes: 20,
    layerCount: 4,
    patternType: "客户基线 / 居中对齐",
    tags: ["基线F","20箱/垛","4层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-F",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-F")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-F",
        name: "基线F-693×455×525 (20箱/4层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 26.57,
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
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 245, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 700, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1155, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-g",
    code: "RCP-BASE-G",
    name: "基线G-693×455×425 (25箱/5层)",
    description: "客户已确认生产包装规格基线 G。单层 5 箱，总高 2125 mm，标重 13.375 kg/箱，整托载荷 334.4 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "693 × 455 × 425 mm",
    cartonDimensions: {"length":693,"width":455,"height":425},
    unitWeightKg: 13.375,
    totalBoxes: 25,
    layerCount: 5,
    patternType: "客户基线 / 居中对齐",
    tags: ["基线G","25箱/垛","5层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-G",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-G")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-G",
        name: "基线G-693×455×425 (25箱/5层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 13.375,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 5,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 245, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 700, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1155, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-h",
    code: "RCP-BASE-H",
    name: "基线H-500×240×210 (100箱/10层·中间留空)",
    description: "客户生产包装规格基线 H 重构。单层 10 箱对开通风中空垛，中心留空 200mm 通风道，总高 2100 mm。100% 标签朝向托盘外立面。",
    cartonSpec: "500 × 240 × 210 mm",
    cartonDimensions: {"length":500,"width":240,"height":210},
    unitWeightKg: 23,
    totalBoxes: 100,
    layerCount: 10,
    patternType: "客户基线 / 对开通风",
    tags: ["基线H","100箱/垛","10层","中间留空","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-H",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-H")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-H",
        name: "基线H-500×240×210 (100箱/10层·中间留空)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 23,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 10,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 220, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 460, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 700, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 940, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1180, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 220, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 460, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 700, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 9, xMm: 940, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 10, xMm: 1180, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-i",
    code: "RCP-BASE-I",
    name: "基线I-615×375×520 (24箱/4层)",
    description: "客户已确认生产包装规格基线 I。单层 6 箱，总高 2080 mm，标重 15.175 kg/箱，整托载荷 364.2 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "615 × 375 × 520 mm",
    cartonDimensions: {"length":615,"width":375,"height":520},
    unitWeightKg: 15.175,
    totalBoxes: 24,
    layerCount: 4,
    patternType: "客户基线 / 居中对齐",
    tags: ["基线I","24箱/垛","4层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-I",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-I")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-I",
        name: "基线I-615×375×520 (24箱/4层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 15.175,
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
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 392.5, yMm: 225, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 1007.5, yMm: 225, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 392.5, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 1007.5, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 392.5, yMm: 975, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 1007.5, yMm: 975, rotation: 'Deg0', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-j",
    code: "RCP-BASE-J",
    name: "基线J-450×370×455 (32箱/4层·中间留空)",
    description: "客户生产包装规格基线 J 重构。单层 8 箱回字居中中空垛，中心留空，总高 1820 mm，整托载荷 387.5 kg。100% 标签朝外无视线死角。",
    cartonSpec: "450 × 370 × 455 mm",
    cartonDimensions: {"length":450,"width":370,"height":455},
    unitWeightKg: 12.11,
    totalBoxes: 32,
    layerCount: 4,
    patternType: "客户基线 / 回字中空",
    tags: ["基线J","32箱/垛","4层","中间留空","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-J",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-J")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-J",
        name: "基线J-450×370×455 (32箱/4层·中间留空)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 12.11,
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
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 225, yMm: 185, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 700, yMm: 225, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 1175, yMm: 185, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 225, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1175, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 225, yMm: 1015, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 700, yMm: 975, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 1175, yMm: 1015, rotation: 'Deg0', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-k",
    code: "RCP-BASE-K",
    name: "基线K-693×455×455 (20箱/4层)",
    description: "客户已确认生产包装规格基线 K。单层 5 箱，总高 1820 mm，标重 19.27 kg/箱，整托载荷 385.4 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "693 × 455 × 455 mm",
    cartonDimensions: {"length":693,"width":455,"height":455},
    unitWeightKg: 19.27,
    totalBoxes: 20,
    layerCount: 4,
    patternType: "客户基线 / 居中对齐",
    tags: ["基线K","20箱/垛","4层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-K",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-K")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-K",
        name: "基线K-693×455×455 (20箱/4层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 19.27,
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
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 245, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 700, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1155, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-base-l",
    code: "RCP-BASE-L",
    name: "基线L-693×455×500 (20箱/4层)",
    description: "客户已确认生产包装规格基线 L。单层 5 箱，总高 2000 mm，标重 18.334 kg/箱，整托载荷 366.7 kg。居中对称码垛，全外周标签朝外。",
    cartonSpec: "693 × 455 × 500 mm",
    cartonDimensions: {"length":693,"width":455,"height":500},
    unitWeightKg: 18.334,
    totalBoxes: 20,
    layerCount: 4,
    patternType: "客户基线 / 居中对齐",
    tags: ["基线L","20箱/垛","4层","重心居中","全外周朝外"],
    category: "baseline",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-L",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-L")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-BASE-L",
        name: "基线L-693×455×500 (20箱/4层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 18.334,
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
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 245, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 700, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1155, yMm: 846.67, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-std-interlock",
    code: "RCP-STD-INTERLOCK",
    name: "标准砖砌交错垛模板 (48箱/6层·中间留空)",
    description: "通用标准箱砖砌回字垛模板。单层 8 箱居中中空垛，中心留空通风，100% 标签朝外。",
    cartonSpec: "400 × 300 × 250 mm",
    cartonDimensions: {"length":400,"width":300,"height":250},
    unitWeightKg: 15,
    totalBoxes: 48,
    layerCount: 6,
    patternType: "经典工业 / 砖砌回字",
    tags: ["通用标准","48箱/垛","6层","中间留空","全外周朝外"],
    category: "example",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PKG-LINE",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PKG-LINE")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-STD-INTERLOCK",
        name: "标准砖砌交错垛模板 (48箱/6层·中间留空)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 15,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 6,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 400, yMm: 200, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 700, yMm: 200, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 1000, yMm: 200, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 200, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1200, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 400, yMm: 1000, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 700, yMm: 1000, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 1000, yMm: 1000, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-pinwheel-01",
    code: "RCP-PINWHEEL-01",
    name: "长箱正交矩阵垛模板 (100箱/10层·中间留空)",
    description: "长箱对开通风中空垛模板。单层 10 箱对开通风中空垛，中心留空，100% 标签朝外。",
    cartonSpec: "500 × 240 × 210 mm",
    cartonDimensions: {"length":500,"width":240,"height":210},
    unitWeightKg: 20,
    totalBoxes: 100,
    layerCount: 10,
    patternType: "经典工业 / 长箱对开",
    tags: ["通用标准","100箱/垛","10层","中间留空","全外周朝外"],
    category: "example",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "PACK-H",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "PACK-H")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-PINWHEEL-01",
        name: "长箱正交矩阵垛模板 (100箱/10层·中间留空)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 20,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 10,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 220, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 460, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 700, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 940, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1180, yMm: 250, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 220, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 460, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 700, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 9, xMm: 940, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 10, xMm: 1180, yMm: 950, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-heavy-load",
    code: "RCP-HEAVY-LOAD",
    name: "重载大件对齐垛模板 (30箱/5层)",
    description: "重载大件对齐垛模板。单层 6 箱居中对称码垛，全外周标签朝外。",
    cartonSpec: "550 × 410 × 380 mm",
    cartonDimensions: {"length":550,"width":410,"height":380},
    unitWeightKg: 25,
    totalBoxes: 30,
    layerCount: 5,
    patternType: "经典工业 / 重载对齐",
    tags: ["通用标准","30箱/垛","5层","重心居中","全外周朝外"],
    category: "example",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "XMSU7BZ",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "XMSU7BZ")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-HEAVY-LOAD",
        name: "重载大件对齐垛模板 (30箱/5层)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 25,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 5,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 290, yMm: 325, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 700, yMm: 325, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 1110, yMm: 325, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 290, yMm: 875, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 700, yMm: 875, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 1110, yMm: 875, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
  {
    id: "tpl-rcp-vol-interlock",
    code: "RCP-VOL-INTERLOCK",
    name: "高容积交替互锁垛模板 (48箱/6层·中间留空)",
    description: "高容积回字居中中空垛模板。单层 8 箱回字中空垛，中心留空，100% 标签朝外。",
    cartonSpec: "420 × 285 × 330 mm",
    cartonDimensions: {"length":420,"width":285,"height":330},
    unitWeightKg: 18,
    totalBoxes: 48,
    layerCount: 6,
    patternType: "经典工业 / 高容积回字",
    tags: ["通用标准","48箱/垛","6层","中间留空","全外周朝外"],
    category: "example",
    finishedMaterialCode: "FG-LINE",
    packagingMaterialCode: "XMSU8BZ",
    buildPayload: (materials) => {
      const fg = materials.find((m) => m.code === "FG-LINE")?.id || materials.find((m) => m.code.startsWith('FG-'))?.id || ''
      const pkg = materials.find((m) => m.code === "XMSU8BZ")?.id || ''
      return {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: "RCP-VOL-INTERLOCK",
        name: "高容积交替互锁垛模板 (48箱/6层·中间留空)",
        finishedMaterialId: fg,
        packagingMaterialId: pkg,
        nominalPackedUnitWeightKg: 18,
        layerRule: {
          kind: 'SinglePatternRepeat',
          primaryPatternKey: 'A',
          alternatePatternKey: null,
          layerCount: 6,
        },
        patterns: [
          {
            key: 'A',
            placements: [
              { placementId: crypto.randomUUID(), sequence: 1, xMm: 415, yMm: 210, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 2, xMm: 700, yMm: 210, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 3, xMm: 985, yMm: 210, rotation: 'Deg270', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 4, xMm: 210, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 5, xMm: 1190, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 6, xMm: 415, yMm: 990, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 7, xMm: 700, yMm: 990, rotation: 'Deg90', labelFace: 'Right' },
              { placementId: crypto.randomUUID(), sequence: 8, xMm: 985, yMm: 990, rotation: 'Deg90', labelFace: 'Right' },
            ],
          },
        ],
      }
    },
  },
]
