import type { RecipeSaveDraftPayload } from '@/contracts/domain'

export interface TemplateMaterialCandidate {
  id: string
  code: string
  kind?: string | undefined
  enabledForPalletizing?: boolean | undefined
  dimensionsMm?: { length: number; width: number; height?: number | undefined } | null | undefined
  lengthMm?: number | null | undefined
  widthMm?: number | null | undefined
  heightMm?: number | null | undefined
}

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
  layerRuleKind: 'SinglePatternRepeat' | 'Alternating'
  finishedMaterialCode: string
  packagingMaterialCode: string
  buildPayload: (materials: TemplateMaterialCandidate[]) => RecipeSaveDraftPayload
}

interface TemplateDefinition {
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
  layerRuleKind: 'SinglePatternRepeat' | 'Alternating'
  placements: Array<{
    xMm: number
    yMm: number
    rotation: 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
    labelFace: 'Right'
  }>
  alternatePlacements?: Array<{
    xMm: number
    yMm: number
    rotation: 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
    labelFace: 'Right'
  }>
}

// 名义设计数据遵循工控物理规范，单层重复与奇偶互锁明确区分，外周标签朝向托盘立面。
const definitions: TemplateDefinition[] = [
  // 1. 基线 A: 550x410x380 (30箱/5层, 6箱/层)
  {
    code: 'RCP-BASE-A',
    name: '基线A-550×410×380（30箱/5层）',
    description:
      '客户包装规格基线，每层 6 箱，共 5 层。奇偶层错缝互锁咬合，消除贯通通缝，外周标签朝向托盘外立面。',
    cartonSpec: '550 × 410 × 380 mm',
    cartonDimensions: { length: 550, width: 410, height: 380 },
    unitWeightKg: 21.39,
    totalBoxes: 30,
    layerCount: 5,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['30箱/垛', '5层', '重心居中'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'XMSU7BZ',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 290, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1110, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 290, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1110, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 350, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 760, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1170, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 230, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 640, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1050, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
    ],
  },

  // 2. 基线 B: 420x285x330 (54箱/6层, 9箱/层, 奇偶交替互锁)
  {
    code: 'RCP-BASE-B',
    name: '基线B-420×285×330（54箱/6层）',
    description: '客户包装规格基线，每层 9 箱，共 6 层。奇偶层交替错缝互锁搭接，外周标签 100% 朝外。',
    cartonSpec: '420 × 285 × 330 mm',
    cartonDimensions: { length: 420, width: 285, height: 330 },
    unitWeightKg: 17.5,
    totalBoxes: 54,
    layerCount: 6,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['54箱/垛', '6层', 'A/B互锁', '标签朝外'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'XMSU8BZ',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 415, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 985, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 280, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1120, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 415, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 985, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 272.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 557.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 842.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 280, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1120, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 557.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 842.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1127.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 3. 基线 C: 523x275x315 (60箱/6层, 10箱/层)
  {
    code: 'RCP-BASE-C',
    name: '基线C-523×275×315（60箱/6层）',
    description: '客户包装规格基线，每层 10 箱，共 6 层。奇偶层错缝互锁咬合，双列交替搭接，外周标签朝外。',
    cartonSpec: '523 × 275 × 315 mm',
    cartonDimensions: { length: 523, width: 275, height: 315 },
    unitWeightKg: 29.0,
    totalBoxes: 60,
    layerCount: 6,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['60箱/垛', '6层', '重载高密'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-C',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 150, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 425, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 975, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1250, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 150, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 425, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 975, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1250, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 160, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 435, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 710, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 985, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1260, yMm: 861.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 140, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 415, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 690, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 965, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1240, yMm: 338.5, rotation: 'Deg90', labelFace: 'Right' },
    ],
  },

  // 4. 基线 D: 540x360x465 (28箱/4层, 7箱/层, 奇偶交替互锁)
  {
    code: 'RCP-BASE-D',
    name: '基线D-540×360×465（28箱/4层）',
    description: '客户包装规格基线，每层 7 箱，共 4 层。奇偶层交错互锁咬合，抗倾覆稳定性高。',
    cartonSpec: '540 × 360 × 465 mm',
    cartonDimensions: { length: 540, width: 360, height: 465 },
    unitWeightKg: 19.825,
    totalBoxes: 28,
    layerCount: 4,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['28箱/垛', '4层', 'A/B互锁'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-D',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 340, yMm: 960, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 340, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 340, yMm: 240, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 790, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1150, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 790, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1150, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 1060, yMm: 240, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1060, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1060, yMm: 960, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 610, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 250, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 610, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 250, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 5. 基线 E: 540x360x425 (35箱/5层, 7箱/层, 奇偶交替互锁)
  {
    code: 'RCP-BASE-E',
    name: '基线E-540×360×425（35箱/5层）',
    description: '客户包装规格基线，每层 7 箱，共 5 层。奇偶层交替错位互锁，承载均匀。',
    cartonSpec: '540 × 360 × 425 mm',
    cartonDimensions: { length: 540, width: 360, height: 425 },
    unitWeightKg: 21.96,
    totalBoxes: 35,
    layerCount: 5,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['35箱/垛', '5层', 'A/B互锁'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-E',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 340, yMm: 960, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 340, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 340, yMm: 240, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 790, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1150, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 790, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1150, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 1060, yMm: 240, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1060, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1060, yMm: 960, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 610, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 250, yMm: 330, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 610, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 250, yMm: 870, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 6. 基线 F: 693x455x525 (20箱/4层, 5箱/层)
  {
    code: 'RCP-BASE-F',
    name: '基线F-693×455×525（20箱/4层）',
    description: '客户包装规格基线，每层 5 箱，共 4 层。大件奇偶层 180° 十字旋转互锁，标签朝向托盘外周。',
    cartonSpec: '693 × 455 × 525 mm',
    cartonDimensions: { length: 693, width: 455, height: 525 },
    unitWeightKg: 26.57,
    totalBoxes: 20,
    layerCount: 4,
    patternType: '奇偶交替 / 十字互锁',
    tags: ['20箱/垛', '4层', '大箱风车'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-F',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 353.5, yMm: 970, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1046.5, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 245, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1155, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1155, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 245, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 7. 基线 G: 693x455x425 (25箱/5层, 5箱/层)
  {
    code: 'RCP-BASE-G',
    name: '基线G-693×455×425（25箱/5层）',
    description: '客户包装规格基线，每层 5 箱，共 5 层。大件奇偶层 180° 十字旋转互锁，标签朝向托盘外周。',
    cartonSpec: '693 × 455 × 425 mm',
    cartonDimensions: { length: 693, width: 455, height: 425 },
    unitWeightKg: 13.375,
    totalBoxes: 25,
    layerCount: 5,
    patternType: '奇偶交替 / 十字互锁',
    tags: ['25箱/垛', '5层', '大箱风车'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-G',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 353.5, yMm: 970, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1046.5, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 245, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1155, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1155, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 245, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 8. 基线 H: 500x240x210 (120箱/10层, 12箱/层, 100% 外周标签朝外)
  {
    code: 'RCP-BASE-H',
    name: '基线H-500×240×210（120箱/10层）',
    description: '客户包装规格基线，每层 12 箱，共 10 层。双列与端部锁扣奇偶交错互锁，外周标签 100% 朝外。',
    cartonSpec: '500 × 240 × 210 mm',
    cartonDimensions: { length: 500, width: 240, height: 210 },
    unitWeightKg: 23.0,
    totalBoxes: 120,
    layerCount: 10,
    patternType: '奇偶交替 / 错列互锁',
    tags: ['120箱/垛', '10层', '重载高密', '标签全朝外'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-H',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 330, yMm: 120, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 360, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 840, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 1080, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1070, yMm: 120, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 360, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 840, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 1080, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 700, yMm: 250, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 950, rotation: 'Deg270', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 300, yMm: 120, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 360, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 840, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 1080, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1100, yMm: 120, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 360, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 840, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 1080, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 700, yMm: 350, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 850, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 9. 基线 I: 615x375x520 (24箱/4层, 6箱/层)
  {
    code: 'RCP-BASE-I',
    name: '基线I-615×375×520（24箱/4层）',
    description: '客户包装规格基线，每层 6 箱，共 4 层。双列正交奇偶上下错缝咬合，标签朝外。',
    cartonSpec: '615 × 375 × 520 mm',
    cartonDimensions: { length: 615, width: 375, height: 520 },
    unitWeightKg: 15.175,
    totalBoxes: 24,
    layerCount: 4,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['24箱/垛', '4层', '重心居中'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-I',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 392.5, yMm: 975, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1007.5, yMm: 975, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 392.5, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1007.5, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 392.5, yMm: 225, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1007.5, yMm: 225, rotation: 'Deg0', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 392.5, yMm: 1005, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1007.5, yMm: 945, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 392.5, yMm: 630, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1007.5, yMm: 570, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 392.5, yMm: 255, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1007.5, yMm: 195, rotation: 'Deg0', labelFace: 'Right' },
    ],
  },

  // 10. 基线 J: 450x370x455 (36箱/4层, 9箱/层)
  {
    code: 'RCP-BASE-J',
    name: '基线J-450×370×455（36箱/4层）',
    description: '客户包装规格基线，每层 9 箱，共 4 层。3×3 矩阵奇偶层错缝咬合搭接，标签朝向保持工艺基准。',
    cartonSpec: '450 × 370 × 455 mm',
    cartonDimensions: { length: 450, width: 370, height: 455 },
    unitWeightKg: 12.11,
    totalBoxes: 36,
    layerCount: 4,
    patternType: '奇偶交替 / 错位排布',
    tags: ['36箱/垛', '4层', '规格基线', '现场工艺待复核'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-J',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 250, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1150, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 250, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1150, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 250, yMm: 970, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1150, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 230, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 680, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1130, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 250, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1150, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 270, yMm: 970, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 720, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1170, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
    ],
  },

  // 11. 基线 K: 693x455x455 (20箱/4层, 5箱/层)
  {
    code: 'RCP-BASE-K',
    name: '基线K-693×455×455（20箱/4层）',
    description: '客户包装规格基线，每层 5 箱，共 4 层。大件奇偶层 180° 十字旋转互锁，标签朝向托盘外周。',
    cartonSpec: '693 × 455 × 455 mm',
    cartonDimensions: { length: 693, width: 455, height: 455 },
    unitWeightKg: 19.27,
    totalBoxes: 20,
    layerCount: 4,
    patternType: '奇偶交替 / 十字互锁',
    tags: ['20箱/垛', '4层', '大箱风车'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-K',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 353.5, yMm: 970, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1046.5, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 245, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1155, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1155, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 245, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 12. 基线 L: 693x455x500 (20箱/4层, 5箱/层)
  {
    code: 'RCP-BASE-L',
    name: '基线L-693×455×500（20箱/4层）',
    description: '客户包装规格基线，每层 5 箱，共 4 层。大件奇偶层 180° 十字旋转互锁，标签朝向托盘外周。',
    cartonSpec: '693 × 455 × 500 mm',
    cartonDimensions: { length: 693, width: 455, height: 500 },
    unitWeightKg: 18.334,
    totalBoxes: 20,
    layerCount: 4,
    patternType: '奇偶交替 / 十字互锁',
    tags: ['20箱/垛', '4层', '大箱风车'],
    category: 'baseline',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-L',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 353.5, yMm: 970, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1046.5, yMm: 970, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 245, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1155, yMm: 353.33, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 1046.5, yMm: 230, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 353.5, yMm: 230, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1155, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 245, yMm: 846.67, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 13. 示例: 标准正交混排 (54箱/6层, 9箱/层, 奇偶交替互锁)
  {
    code: 'RCP-STD-INTERLOCK',
    name: '标准正交混排示例（54箱/6层）',
    description: '经典工业九箱排布，每层 9 箱，共 6 层。奇偶层十字节叠错缝互锁，层间承托优良。',
    cartonSpec: '420 × 285 × 330 mm',
    cartonDimensions: { length: 420, width: 285, height: 330 },
    unitWeightKg: 18.0,
    totalBoxes: 54,
    layerCount: 6,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['54箱/垛', '6层', 'A/B互锁', '经典模板'],
    category: 'example',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'XMSU8BZ',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 415, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 985, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 280, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1120, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 415, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 985, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 272.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 557.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 842.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 280, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1120, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 557.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 842.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1127.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 14. 示例: 长箱正交混排 (120箱/10层, 12箱/层)
  {
    code: 'RCP-PINWHEEL-01',
    name: '长箱正交混排示例（120箱/10层）',
    description: '长条箱对开紧凑阵列，每层 12 箱，共 10 层。双列与端部锁扣奇偶交错互锁，外周标签 100% 朝外。',
    cartonSpec: '500 × 240 × 210 mm',
    cartonDimensions: { length: 500, width: 240, height: 210 },
    unitWeightKg: 20.0,
    totalBoxes: 120,
    layerCount: 10,
    patternType: '奇偶交替 / 错列互锁',
    tags: ['120箱/垛', '10层', '经典长箱', '标签朝外'],
    category: 'example',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'PACK-H',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 330, yMm: 120, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 360, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 840, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 330, yMm: 1080, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1070, yMm: 120, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 360, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 840, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1070, yMm: 1080, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 700, yMm: 250, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 950, rotation: 'Deg270', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 300, yMm: 120, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 360, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 840, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 300, yMm: 1080, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 1100, yMm: 120, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 360, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 840, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1100, yMm: 1080, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 700, yMm: 350, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 850, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },

  // 15. 示例: 重载大件对齐排布 (30箱/5层, 6箱/层)
  {
    code: 'RCP-HEAVY-LOAD',
    name: '大件对齐排布示例（30箱/5层）',
    description: '针对大尺寸重型纸箱设计，单层 6 件奇偶层错缝互锁，消除通缝，低层高高承载，重心极稳。',
    cartonSpec: '550 × 410 × 380 mm',
    cartonDimensions: { length: 550, width: 410, height: 380 },
    unitWeightKg: 25.0,
    totalBoxes: 30,
    layerCount: 5,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['30箱/垛', '5层', '重载大件'],
    category: 'example',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'XMSU7BZ',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 290, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1110, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 290, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1110, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 350, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 760, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1170, yMm: 875, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 230, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 640, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 1050, yMm: 325, rotation: 'Deg90', labelFace: 'Right' },
    ],
  },

  // 16. 示例: 高容积九箱交替互锁 (54箱/6层, 9箱/层)
  {
    code: 'RCP-VOL-INTERLOCK',
    name: '九箱正交混排示例（54箱/6层）',
    description: '通过横纵复合排布实现高容积率与高空间利用率，A/B 奇偶层十字节叠错缝咬合。',
    cartonSpec: '420 × 285 × 330 mm',
    cartonDimensions: { length: 420, width: 285, height: 330 },
    unitWeightKg: 18.0,
    totalBoxes: 54,
    layerCount: 6,
    patternType: '奇偶交替 / 错缝互锁',
    tags: ['54箱/垛', '6层', 'A/B互锁', '高容积率'],
    category: 'example',
    finishedMaterialCode: 'FG-LINE',
    packagingMaterialCode: 'XMSU8BZ',
    layerRuleKind: 'Alternating',
    placements: [
      { xMm: 415, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 700, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 985, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 280, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1120, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 415, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 700, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 985, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
    ],
    alternatePlacements: [
      { xMm: 272.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 557.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 842.5, yMm: 247.5, rotation: 'Deg90', labelFace: 'Right' },
      { xMm: 280, yMm: 600, rotation: 'Deg180', labelFace: 'Right' },
      { xMm: 700, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 1120, yMm: 600, rotation: 'Deg0', labelFace: 'Right' },
      { xMm: 557.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 842.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
      { xMm: 1127.5, yMm: 952.5, rotation: 'Deg270', labelFace: 'Right' },
    ],
  },
]

export const RECIPE_TEMPLATES: RecipeTemplateItem[] = definitions.map((definition) => ({
  ...definition,
  id: `tpl-${definition.code.toLowerCase()}`,
  tags: [...definition.tags],
  buildPayload: (materials) => ({
    recipeVersionId: null,
    recipeId: null,
    lifecycle: 'Draft',
    code: definition.code,
    name: definition.name,
    finishedMaterialId:
      materials.find((m) => m.code === definition.finishedMaterialCode)?.id ??
      materials.find((m) => m.kind === 'FinishedGoods' || m.code.startsWith('FG-'))?.id ??
      '',
    packagingMaterialId:
      materials.find((m) => m.code === definition.packagingMaterialCode)?.id ??
      materials.find(
        (m) =>
          (m.dimensionsMm?.length ?? m.lengthMm) === definition.cartonDimensions.length &&
          (m.dimensionsMm?.width ?? m.widthMm) === definition.cartonDimensions.width,
      )?.id ??
      materials.find((m) => m.kind === 'Packaging' || m.enabledForPalletizing)?.id ??
      '',

    nominalPackedUnitWeightKg: definition.unitWeightKg,
    layerRule: {
      kind: definition.layerRuleKind,
      primaryPatternKey: 'A',
      alternatePatternKey: definition.alternatePlacements ? 'B' : null,
      layerCount: definition.layerCount,
    },
    patterns: [
      {
        key: 'A',
        placements: definition.placements.map((p, i) => ({
          ...p,
          sequence: i + 1,
          placementId: crypto.randomUUID(),
        })),
      },
      ...(definition.alternatePlacements
        ? [
            {
              key: 'B',
              placements: definition.alternatePlacements.map((p, i) => ({
                ...p,
                sequence: i + 1,
                placementId: crypto.randomUUID(),
              })),
            },
          ]
        : []),
    ],
  }),
}))
