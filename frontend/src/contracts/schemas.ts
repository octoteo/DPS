import { z } from 'zod'

const nonEmptyText = z.string().trim().min(1)
const timestamp = nonEmptyText
const version = z.number().int().nonnegative()

export const OperatingModeSchema = z.enum(['Unknown', 'Manual', 'Automatic'])
export const RuntimeStateSchema = z.enum([
  'Unknown',
  'Initializing',
  'Ready',
  'Paused',
  'Recovery',
  'Faulted',
  'Maintenance',
  'Stopping',
])
export const DataQualitySchema = z.enum(['Unknown', 'Good', 'Uncertain', 'Bad', 'Stale'])
export const FreshnessStateSchema = z.enum(['Unknown', 'Fresh', 'Aging', 'Stale'])
export const CommandStateSchema = z.enum([
  'Requested',
  'Validating',
  'Accepted',
  'Executing',
  'Completed',
  'Rejected',
  'Failed',
  'TimedOut',
  'Cancelled',
  'Unknown',
])

export const ProblemDetailsSchema = z.object({
  type: z.string().default('about:blank'),
  title: nonEmptyText,
  status: z.number().int().min(100).max(599),
  code: nonEmptyText.optional(),
  detail: z.string().default(''),
  instance: z.string().optional(),
  correlationId: nonEmptyText.optional(),
  fieldErrors: z.record(z.string(), z.array(z.string())).optional(),
  errors: z.record(z.string(), z.array(z.string())).optional(),
  disabledReason: z.string().optional(),
  recoveryHint: z.string().optional(),
})

export const AntiforgeryTokenResponseSchema = z.object({
  headerName: nonEmptyText,
  requestToken: nonEmptyText,
})

export const LoginRequestSchema = z.object({
  userName: nonEmptyText,
  password: nonEmptyText,
  rememberMe: z.boolean(),
})

export const LoginResponseSchema = z.object({
  userId: nonEmptyText,
  userName: nonEmptyText,
  displayName: nonEmptyText,
  requiresPasswordChange: z.boolean(),
  sessionExpiresAt: timestamp.nullable(),
})

export const ChangePasswordRequestSchema = z.object({
  currentPassword: nonEmptyText,
  newPassword: nonEmptyText,
})

export const UnlockWorkstationRequestSchema = z.object({
  password: nonEmptyText,
})

export const ReauthenticateRequestSchema = z.object({
  password: nonEmptyText,
})

export const ReauthenticateResponseSchema = z.object({
  validUntil: timestamp,
})

export const CurrentUserResponseSchema = z.object({
  userId: nonEmptyText,
  userName: nonEmptyText,
  displayName: nonEmptyText,
  roles: z.array(nonEmptyText),
  permissions: z.array(nonEmptyText),
  requiresPasswordChange: z.boolean(),
  sessionLocked: z.boolean(),
  sessionExpiresAt: timestamp.nullable(),
  recentReauthenticationUntil: timestamp.nullable(),
})

export const BootstrapResponseSchema = z.object({
  apiContractVersion: nonEmptyText,
  realtimeContractVersion: nonEmptyText,
  serverReleaseId: nonEmptyText,
  hmiReleaseId: nonEmptyText,
  schemaVersions: z.object({ dps: nonEmptyText, identity: nonEmptyText }),
  serverEpoch: nonEmptyText,
  runtimeState: RuntimeStateSchema,
  serviceReady: z.boolean(),
  operationalReady: z.boolean(),
  operationalDisabledReasons: z.array(nonEmptyText),
  currentUser: CurrentUserResponseSchema.nullable(),
  serverTime: timestamp,
  reauthenticationEnabled: z.boolean().default(true),
})

export const MaterialSchema = z
  .object({
    id: nonEmptyText,
    version,
    code: nonEmptyText,
    name: nonEmptyText,
    kind: z.enum(['FinishedGoods', 'Packaging']),
    status: z.enum(['Active', 'Inactive', 'NeedsMapping']),
    dimensionsMm: z
      .object({
        length: z.number().positive(),
        width: z.number().positive(),
        height: z.number().positive(),
      })
      .nullable(),
    unitOfMeasure: nonEmptyText,
    barcode: z.string().nullable(),
    gtin: z.string().nullable(),
    tareWeightKg: z.number().positive().nullable(),
    enabledForPalletizing: z.boolean(),
    palletizingEligibility: z
      .object({
        eligible: z.boolean(),
        code: z.string().nullable(),
        disabledReason: z.string().nullable(),
        capabilityProfileId: z.string().nullable(),
        capabilityRevision: version.nullable(),
        capabilityVersion: version.nullable(),
      })
      .strict(),
    notes: z.string().nullable(),
    createdAt: timestamp,
    updatedAt: timestamp,
    spec: z.string().nullable().optional(),
    lengthMm: z.number().positive().nullable().optional(),
    widthMm: z.number().positive().nullable().optional(),
    heightMm: z.number().positive().nullable().optional(),
    labelFace: z.enum(['Front', 'Back', 'Left', 'Right']).nullable().optional(),
  })
  .strict()

export const MaterialRecipeUsageSchema = z
  .object({
    recipeVersionId: nonEmptyText,
    recipeId: nonEmptyText,
    recipeCode: nonEmptyText,
    recipeName: nonEmptyText,
    revision: version,
    lifecycle: nonEmptyText,
    version,
  })
  .strict()

export const MaterialRecipeUsagePageSchema = z
  .object({
    items: z.array(MaterialRecipeUsageSchema),
    page: z.number().int().positive(),
    pageSize: z.number().int().positive(),
    total: z.number().int().nonnegative(),
  })
  .strict()

export const MaterialDetailSchema = z
  .object({
    material: MaterialSchema,
    recipeUsageCount: z.number().int().nonnegative(),
    recentRecipeUsages: z.array(MaterialRecipeUsageSchema),

    palletCycleCount: z.number().int().nonnegative(),
  })
  .strict()

export const PalletSchema = z
  .object({
    id: nonEmptyText,
    version,
    code: nonEmptyText,
    name: nonEmptyText,
    area: nonEmptyText,
    status: z.enum(['Active', 'Inactive']),
    dimensionsMm: z
      .object({
        length: z.number().positive(),
        width: z.number().positive(),
        height: z.number().positive(),
      })
      .nullable(),
    lengthMm: z.number().positive().nullable(),
    widthMm: z.number().positive().nullable(),
    heightMm: z.number().positive().nullable(),
    // 码垛总高上限：后端 PalletResponse.MaxStackHeightMm 已返回，缺失会导致 .strict() 解析失败。
    maxStackHeightMm: z.number().positive().nullable(),
    maxLoadKg: z.number().positive().nullable(),
    notes: z.string().nullable(),
    createdAt: timestamp,
    updatedAt: timestamp,
  })
  .strict()

const CapabilityRangeSchema = z
  .object({ minimum: z.number().positive(), maximum: z.number().positive() })
  .strict()

export const CapabilityProfileSchema = z
  .object({
    id: nonEmptyText,
    version,
    scope: z.enum(['Mechanical', 'Operational']),
    revision: z.number().int().positive(),
    dimensionPolicy: z.enum(['NormalizedHorizontalSides', 'AxisLocked']),
    lengthMm: CapabilityRangeSchema,
    widthMm: CapabilityRangeSchema,
    heightMm: CapabilityRangeSchema,
    lifecycle: z.enum(['Draft', 'Active', 'Superseded']),
    basedOnProfileId: z.string().nullable(),
    basedOnVersion: version.nullable(),
    reason: nonEmptyText,
    createdBy: nonEmptyText,
    activatedBy: z.string().nullable(),
    createdAt: timestamp,
    updatedAt: timestamp,
    activatedAt: timestamp.nullable(),
    supersededAt: timestamp.nullable(),
  })
  .strict()

export const CapabilityOverviewSchema = z
  .object({
    activeMechanical: CapabilityProfileSchema.nullable(),
    activeOperational: CapabilityProfileSchema.nullable(),
    profiles: z.array(CapabilityProfileSchema),
    impact: z
      .object({
        affectedPackagingMaterialCount: z.number().int().nonnegative(),
        affectedPublishedRecipeCount: z.number().int().nonnegative(),
        recipeEligibilityIntegrationAvailable: z.boolean(),
        disabledReasons: z.array(nonEmptyText),
      })
      .strict(),
  })
  .strict()

export const RecipeLifecycleSchema = z.enum([
  'Draft',
  'ReviewReady',
  'Approved',
  'Published',
  'NeedsRevalidation',
  'Disabled',
])
export const LayerRuleKindSchema = z.enum(['SinglePatternRepeat', 'Alternating'])
export const BoxRotationSchema = z.enum(['Deg0', 'Deg90', 'Deg180', 'Deg270'])
export const RecipeValidationSeveritySchema = z.enum(['Blocking', 'Warning', 'NotEvaluated'])
export const ProductionEligibilityStatusSchema = z.enum(['Eligible', 'Ineligible', 'NotEvaluated'])

export const BoxPlacementSchema = z
  .object({
    placementId: nonEmptyText,
    sequence: z.number().int().positive(),
    xMm: z.number().nonnegative(),
    yMm: z.number().nonnegative(),
    rotation: BoxRotationSchema,
    labelFace: nonEmptyText,
  })
  .strict()

export const LayerPatternSchema = z
  .object({
    key: nonEmptyText,
    placements: z.array(BoxPlacementSchema),
  })
  .strict()

export const LayerRuleSchema = z
  .object({
    kind: LayerRuleKindSchema,
    primaryPatternKey: nonEmptyText,
    alternatePatternKey: nonEmptyText.nullable(),
    layerCount: z.number().int().positive(),
  })
  .strict()

export const AutoLayoutCandidateSchema = z
  .object({
    key: nonEmptyText,
    displayName: z.string().nullable().optional(),
    topologyFamily: z.string().nullable().optional(),
    boxCount: z.number().int().nonnegative(),
    areaUtilizationRatio: z.number().nullable().optional(),
    centerOfMassOffsetMm: z.number().nullable().optional(),
    diagnostics: z.array(z.string()).nullable().optional(),
    placements: z.array(BoxPlacementSchema),
    alternatePlacements: z.array(BoxPlacementSchema).nullable().optional(),
    interlockingRatio: z.number().nullable().optional(),
    interlockingDescription: z.string().nullable().optional(),
  })
  .strict()

export const AutoLayoutResponseSchema = z
  .object({
    packagingMaterialId: nonEmptyText,
    packagingMaterialVersion: version,
    candidates: z.array(AutoLayoutCandidateSchema),
  })
  .strict()

const MaterialRevisionSnapshotSchema = z
  .object({
    materialId: nonEmptyText,
    version,
    code: nonEmptyText,
    name: nonEmptyText,
    kind: nonEmptyText,
    status: nonEmptyText,
  })
  .strict()

const PackagingMaterialRevisionSnapshotSchema = z
  .object({
    materialId: nonEmptyText,
    version,
    code: nonEmptyText,
    name: nonEmptyText,
    kind: nonEmptyText,
    status: nonEmptyText,
    lengthMm: z.number().positive(),
    widthMm: z.number().positive(),
    heightMm: z.number().positive(),
    enabledForPalletizing: z.boolean(),
    labelFace: z.enum(['Front', 'Back', 'Left', 'Right']).nullable().optional(),
  })
  .strict()

const CapabilityRevisionSnapshotSchema = z
  .object({
    profileId: nonEmptyText,
    revision: version,
    version,
    dimensionPolicy: nonEmptyText,
    minLengthMm: z.number().positive(),
    maxLengthMm: z.number().positive(),
    minWidthMm: z.number().positive(),
    maxWidthMm: z.number().positive(),
    minHeightMm: z.number().positive(),
    maxHeightMm: z.number().positive(),
  })
  .strict()

const RecipeDependencySnapshotSchema = z
  .object({
    finishedMaterial: MaterialRevisionSnapshotSchema,
    packagingMaterial: PackagingMaterialRevisionSnapshotSchema,
    operationalCapability: CapabilityRevisionSnapshotSchema,
  })
  .strict()

const PalletSpecificationSnapshotSchema = z
  .object({
    version: nonEmptyText,
    usableLengthMm: z.number().positive(),
    usableWidthMm: z.number().positive(),
    maximumHeightMm: z.number().positive(),
    maximumLoadKg: z.number().positive(),
  })
  .strict()

const RecipeConstraintSnapshotSchema = z
  .object({
    gripperAndLabelRulesVersion: nonEmptyText.nullable(),
    allowedLabelFaces: z.array(nonEmptyText),
    minimumSupportRatio: z.number().min(0).max(1).nullable(),
    minimumBoxGapMm: z.number().min(0).nullable().optional(),
    maximumCenterOfMassOffsetMm: z.number().nonnegative().nullable(),
    palletSpecification: PalletSpecificationSnapshotSchema.nullable(),
  })
  .strict()

const ExpandedBoxPlacementSchema = z
  .object({
    globalSequence: z.number().int().positive(),
    layerNumber: z.number().int().positive(),
    patternKey: nonEmptyText,
    placementId: nonEmptyText,
    layerSequence: z.number().int().positive(),
    xMm: z.number().nonnegative(),
    yMm: z.number().nonnegative(),
    zMm: z.number().nonnegative(),
    rotation: BoxRotationSchema,
    labelFace: nonEmptyText,
  })
  .strict()

const ExpandedPalletLayoutSchema = z
  .object({
    nominalPalletLengthMm: z.number().positive(),
    nominalPalletWidthMm: z.number().positive(),
    layerCount: z.number().int().positive(),
    totalBoxes: z.number().int().nonnegative(),
    totalHeightMm: z.number().nonnegative(),
    placements: z.array(ExpandedBoxPlacementSchema),
  })
  .strict()

const RecipeValidationIssueSchema = z
  .object({
    code: nonEmptyText,
    severity: RecipeValidationSeveritySchema,
    path: nonEmptyText,
    message: nonEmptyText,
  })
  .strict()

export const ProductionEligibilitySchema = z
  .object({
    status: ProductionEligibilityStatusSchema,
    reasonCodes: z.array(nonEmptyText),
  })
  .strict()

export const RecipePublicationSchema = z
  .object({
    ruleSetVersion: nonEmptyText,
    dependencies: RecipeDependencySnapshotSchema,
    constraints: RecipeConstraintSnapshotSchema,
    layout: ExpandedPalletLayoutSchema,
    issues: z.array(RecipeValidationIssueSchema),
    productionEligibility: ProductionEligibilitySchema,
    contentHash: nonEmptyText,
  })
  .strict()

export const RecipeSummarySchema = z
  .object({
    id: nonEmptyText,
    recipeId: nonEmptyText,
    revision: version,
    version,
    code: nonEmptyText,
    name: nonEmptyText,
    lifecycle: RecipeLifecycleSchema,
    finishedMaterialCode: nonEmptyText,
    packagingMaterialCode: nonEmptyText,
    layerCount: z.number().int().positive(),
    boxesPerLayer: z.number().int().nonnegative(),
    totalBoxes: z.number().int().nonnegative(),
    nominalPackedUnitWeightKg: z.number().nonnegative().nullable(),
    productionEligibility: ProductionEligibilitySchema,
    contentHash: nonEmptyText.nullable(),
    updatedAt: timestamp,
  })
  .strict()

export const RecipeVersionSchema = z
  .object({
    id: nonEmptyText,
    recipeId: nonEmptyText,
    revision: version,
    version,
    code: nonEmptyText,
    name: nonEmptyText,
    lifecycle: RecipeLifecycleSchema,
    finishedMaterialId: nonEmptyText,
    packagingMaterialId: nonEmptyText,
    nominalPackedUnitWeightKg: z.number().nonnegative().nullable(),
    patterns: z.array(LayerPatternSchema),
    layerRule: LayerRuleSchema,
    publication: RecipePublicationSchema.nullable(),
    currentEvaluation: RecipePublicationSchema.nullable(),
    createdBy: nonEmptyText,
    publishedBy: nonEmptyText.nullable(),
    publishReason: z.string().nullable(),
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp.nullable(),
  })
  .strict()

export const PalletStationStateSchema = z.enum([
  'Empty',
  'Active',
  'Full',
  'Clearing',
  'Reconciling',
  'Blocked',
])
export const PalletCycleStatusSchema = z.enum([
  'Active',
  'Clearing',
  'Completed',
  'ForceEnded',
  'Terminated',
  'Deleted',
])

export const PalletPositionSnapshotSchema = z
  .object({
    globalSequence: z.number().int().positive(),
    layerNumber: z.number().int().positive(),
    placementId: nonEmptyText,
    layerSequence: z.number().int().positive(),
    xMm: z.number(),
    yMm: z.number(),
    zMm: z.number(),
    rotation: BoxRotationSchema,
    labelFace: nonEmptyText,
  })
  .strict()

export const RecipeProductionSnapshotSchema = z
  .object({
    recipeVersionId: nonEmptyText,
    recipeId: nonEmptyText,
    recipeRevision: version,
    recipeVersion: version,
    recipeCode: nonEmptyText,
    recipeName: nonEmptyText,
    finishedMaterialId: nonEmptyText,
    finishedMaterialVersion: version,
    finishedMaterialCode: nonEmptyText,
    packagingMaterialId: nonEmptyText,
    packagingMaterialVersion: version,
    packagingMaterialCode: nonEmptyText,
    layerCount: z.number().int().positive(),
    totalBoxes: z.number().int().positive(),
    nominalPackedUnitWeightKg: z.number().positive().nullable(),
    contentHash: nonEmptyText,
    ruleSetVersion: nonEmptyText,
    positions: z.array(PalletPositionSnapshotSchema),
    packagingMaterialLengthMm: z.number(),
    packagingMaterialWidthMm: z.number(),
    packagingMaterialHeightMm: z.number(),
  })
  .strict()

export const PalletPlacementSchema = z
  .object({
    globalSequence: z.number().int().positive(),
    layerNumber: z.number().int().positive(),
    placementId: nonEmptyText,
    committedAt: timestamp,
  })
  .strict()

export const PalletBindingSnapshotSchema = z
  .object({
    palletId: nonEmptyText,
    code: nonEmptyText,
    name: nonEmptyText,
    area: nonEmptyText,
    lengthMm: z.number().nullable(),
    widthMm: z.number().nullable(),
    heightMm: z.number().nullable(),
    maxLoadKg: z.number().nullable(),
  })
  .strict()

export const PalletCycleSchema = z
  .object({
    palletCycleId: nonEmptyText,
    palletStationId: nonEmptyText,
    finishedMaterialCode: nonEmptyText,
    finishedMaterialName: z.string().nullable(),
    recipeVersionId: nonEmptyText,
    recipe: RecipeProductionSnapshotSchema,
    status: PalletCycleStatusSchema,
    totalPlacedCount: z.number().int().nonnegative(),
    currentLayer: z.number().int().nonnegative(),
    currentLayerCount: z.number().int().nonnegative(),
    placements: z.array(PalletPlacementSchema),
    startedBy: nonEmptyText,
    clearReason: z.string().nullable(),
    clearedBy: nonEmptyText.nullable(),
    clearDeviceResult: z.string().nullable(),
    version,
    startedAt: timestamp,
    updatedAt: timestamp,
    endedAt: timestamp.nullable(),
    clearedAt: timestamp.nullable(),
    documentNo: z.string().default(''),
    businessDate: z.string().default(''),
    palletId: nonEmptyText.nullable().default(null),
    palletCode: z.string().nullable().default(null),
    palletName: z.string().nullable().default(null),
    palletLengthMm: z.number().nullable().default(null),
    palletWidthMm: z.number().nullable().default(null),
    palletHeightMm: z.number().nullable().default(null),
    palletMaxLoadKg: z.number().nullable().default(null),
    // 编辑与软删除相关字段。必须同步声明，否则 .strict() 校验会因
    // 后端多出字段而整体拒绝响应（与 P1-01 托盘限高同类缺陷）。
    remark: z.string().nullable().default(null),
    deletedAt: timestamp.nullable().default(null),
    deletedBy: z.string().nullable().default(null),
    deleteReason: z.string().nullable().default(null),
  })
  .strict()

export const ProductionOrderPageSchema = z
  .object({
    items: z.array(PalletCycleSchema),
    page: z.number().int().positive(),
    pageSize: z.number().int().positive(),
    total: z.number().int().nonnegative(),
    summary: z
      .object({
        totalOrders: z.number().int().nonnegative(),
        activeOrders: z.number().int().nonnegative(),
        completedOrders: z.number().int().nonnegative(),
        totalBoxes: z.number().int().nonnegative(),
      })
      .strict(),
  })
  .strict()

export const CompletedPalletCyclePageSchema = z
  .object({
    items: z.array(PalletCycleSchema),
    page: z.number().int().positive(),
    pageSize: z.number().int().positive(),
    total: z.number().int().nonnegative(),
    materialTotals: z.array(
      z
        .object({
          finishedMaterialCode: nonEmptyText,
          finishedMaterialName: z.string().nullable(),
          pallets: z.number().int().nonnegative(),
          boxes: z.number().int().nonnegative(),
        })
        .strict(),
    ),
  })
  .strict()

export const PalletStationSchema = z
  .object({
    palletStationId: nonEmptyText,
    state: PalletStationStateSchema,
    stateVersion: version,
    currentCycle: PalletCycleSchema.nullable(),
    blockedReason: z.string().nullable(),
    createdAt: timestamp,
    updatedAt: timestamp,
    recipeCode: nonEmptyText.nullable().optional(),
    routeDomain: z.enum(['Upper', 'Lower', 'ManualOrAgv']),
    zoneName: nonEmptyText,
    displayOrder: z.number().int().nonnegative(),
    plcIndex: z.number().int().positive().nullable(),
    isEnabled: z.boolean(),
    isPalletPresent: z.boolean(),
    dispatchMode: z.enum(['Auto', 'Locked']),
    lockedMaterialCode: nonEmptyText.nullable(),
    pallet: PalletBindingSnapshotSchema.nullable().optional(),
    observedPalletPresent: z.boolean().nullable().optional(),
  })
  .strict()

export const PalletStationPageSchema = z.object({ items: z.array(PalletStationSchema) }).strict()

export const LabelSourceSchema = z.enum(['MesSync', 'ExcelImport', 'LineScan', 'Manual'])

export const LabelStatusSchema = z.enum(['Created', 'InProgress', 'Completed', 'Ng', 'Voided'])

export const LinePassStageSchema = z.enum([
  'Idle',
  'Identified',
  'Weighing',
  'Judged',
  'Weighed',
  'RejectedNg',
  'Routing',
  'RouteCommitted',
  'Routed',
  'Picking',
  'HeldByRobot',
  'Placing',
  'Placed',
  'Blocked',
])

export const LabelBlockReasonSchema = z.enum([
  'WeightEvidenceInvalid',
  'WeightPolicyUnconfigured',
  'WeightBaselineMissing',
  'ScaleResultUnknown',
  'CompletionConflict',
  'RouteIdentityMismatch',
  'RouteReadFailed',
  'RoutePolicyUnconfigured',
  'RouteDomainUnavailable',
  'RouteCompletionConflict',
  'PickIdentityMismatch',
  'RobotBusy',
  'PickFailed',
  'PlaceTargetUnavailable',
  'PlaceFailed',
])

export const PalletRouteSchema = z.enum(['Upper', 'Lower', 'Manual'])

export const WeightVerdictSchema = z.enum(['Continue', 'Ng'])

export const RecoveryTargetKindSchema = z.enum(['PickTask', 'PlaceTask', 'BarcodeLabel'])

export const RecoveryCaseStatusSchema = z.enum(['Open', 'Resolved', 'Cancelled'])

export const RecoveryVerdictSchema = z.enum([
  'ConfirmedStillAtPickStation',
  'ConfirmedHeldByRobot',
  'ConfirmedPlaced',
])

export const ControlLeaseStatusSchema = z.enum(['Held', 'Released', 'Expired', 'TakenOver'])

export const RecoveryReasonSchema = z.enum(['RobotTaskUnknown', 'HeldByRobotStalled', 'BarcodeLabelBlocked'])

export const RecoveryCaseSchema = z
  .object({
    caseId: nonEmptyText,
    targetKind: RecoveryTargetKindSchema,
    targetId: nonEmptyText,
    barcode: z.string().nullable(),
    reason: RecoveryReasonSchema,
    reasonDetail: z.string(),
    status: RecoveryCaseStatusSchema,
    verdict: RecoveryVerdictSchema.nullable(),
    resolvedBy: z.string().nullable(),
    resolutionReason: z.string().nullable(),
    version,
    createdAt: timestamp,
    updatedAt: timestamp,
    resolvedAt: timestamp.nullable(),
  })
  .strict()

export const RecoveryCaseChangedSchema = z
  .object({
    caseId: nonEmptyText,
    targetKind: RecoveryTargetKindSchema,
    targetId: nonEmptyText,
    status: RecoveryCaseStatusSchema,
    verdict: RecoveryVerdictSchema.nullable(),
    changedAt: timestamp,
  })
  .strict()

export const ControlLeaseSnapshotSchema = z
  .object({
    leaseId: nonEmptyText,
    target: nonEmptyText,
    ownerUserId: nonEmptyText,
    status: ControlLeaseStatusSchema,
    lastHeartbeatAt: timestamp,
    endedAt: timestamp.nullable(),
    version,
  })
  .strict()

export const RobotTaskStatusSchema = z.enum([
  'Planned',
  'Submitted',
  'Executing',
  'Done',
  'Failed',
  'Unknown',
])

export const TracePickTaskSchema = z
  .object({
    taskId: nonEmptyText,
    barcode: nonEmptyText,
    area: PalletRouteSchema,
    robotId: nonEmptyText,
    pickReqSeq: version,
    taskSeq: version.nullable(),
    status: RobotTaskStatusSchema,
    failureDetail: z.string().nullable(),
    version,
    createdAt: timestamp,
    updatedAt: timestamp,
    finishedAt: timestamp.nullable(),
  })
  .strict()

export const TracePlaceTaskSchema = z
  .object({
    taskId: nonEmptyText,
    barcode: nonEmptyText,
    area: PalletRouteSchema,
    robotId: nonEmptyText,
    palletStationId: nonEmptyText,
    globalSequence: z.number().int().min(1),
    layerNumber: z.number().int().min(1),
    placementId: nonEmptyText,
    taskSeq: version.nullable(),
    status: RobotTaskStatusSchema,
    failureDetail: z.string().nullable(),
    version,
    createdAt: timestamp,
    updatedAt: timestamp,
    finishedAt: timestamp.nullable(),
  })
  .strict()

export const SystemRoleSchema = z
  .object({
    roleId: nonEmptyText,
    name: nonEmptyText,
    displayName: z.string(),
    isSystemRole: z.boolean(),
    permissions: z.array(z.string()),
    userCount: z.number().int().min(0),
    rowVersion: version,
  })
  .strict()

export const SystemUserSchema = z
  .object({
    userId: nonEmptyText,
    userName: nonEmptyText,
    displayName: z.string(),
    roles: z.array(z.string()),
    isDisabled: z.boolean(),
    requiresPasswordChange: z.boolean(),
    createdAt: timestamp,
    lastLoginAt: timestamp.nullable(),
    version,
  })
  .strict()

export const SystemUsersSchema = z
  .object({
    items: z.array(SystemUserSchema),
  })
  .strict()

export const SystemRolesSchema = z
  .object({
    items: z.array(SystemRoleSchema),
    permissionCatalog: z.array(z.string()),
  })
  .strict()

export const SystemConfigSchema = z
  .object({
    code: nonEmptyText,
    name: nonEmptyText,
    value: z.string().nullable(),
    groupCode: z.string().nullable(),
    isSystem: z.boolean(),
    orderNo: z.number().int(),
    remark: z.string().nullable(),
    version,
    updatedBy: z.string().nullable(),
    updatedAt: timestamp,
  })
  .strict()

export const SystemConfigsSchema = z
  .object({
    items: z.array(SystemConfigSchema),
    page: z.number().int().min(1),
    pageSize: z.number().int().min(1),
    total: z.number().int().min(0),
  })
  .strict()

export const DictTypeResponseSchema = z
  .object({
    code: nonEmptyText,
    name: nonEmptyText,
    isSystem: z.boolean(),
    isClosed: z.boolean(),
    orderNo: z.number().int(),
    remark: z.string().nullable(),
    typeInstanceId: nonEmptyText,
    version: version,
    updatedBy: z.string().nullable(),
    updatedAt: timestamp,
  })
  .strict()

export const DictTypesResponseSchema = z
  .object({
    items: z.array(DictTypeResponseSchema),
    page: z.number().int().min(1),
    pageSize: z.number().int().min(1),
    total: z.number().int().min(0),
  })
  .strict()

export const DictDataResponseSchema = z
  .object({
    id: nonEmptyText,
    typeCode: nonEmptyText,
    typeInstanceId: nonEmptyText,
    label: nonEmptyText,
    value: nonEmptyText,
    isEnabled: z.boolean(),
    isSystem: z.boolean(),
    isCore: z.boolean(),
    orderNo: z.number().int(),
    remark: z.string().nullable(),
    version: version,
    updatedBy: z.string().nullable(),
    updatedAt: timestamp,
  })
  .strict()

export const DictSnapshotResponseSchema = z
  .object({
    typeCode: nonEmptyText,
    typeInstanceId: nonEmptyText,
    typeVersion: version,
    items: z.array(DictDataResponseSchema),
  })
  .strict()

export const DeploymentSettingsSchema = z
  .object({
    transportMode: nonEmptyText,
    sessionLifetimeMinutesDefault: z.number().int().min(0),
    runtimeQueueCapacity: z.number().int().min(0),
    executionQueueCapacity: z.number().int().min(0),
    outboxBatchSize: z.number().int().min(0),
    outboxPollIntervalMilliseconds: z.number().int().min(0),
    communicationDefaultTimeoutMs: z.number().int().min(0),
    communicationReconnectMinMs: z.number().int().min(0),
    communicationReconnectMaxMs: z.number().int().min(0),
    persistenceBusyTimeoutSeconds: z.number().int().min(0),
    serverReleaseId: nonEmptyText,
    hmiReleaseId: nonEmptyText,
    apiContractVersion: nonEmptyText,
    realtimeContractVersion: nonEmptyText,
    siteConstraints: z.array(z.object({ key: nonEmptyText, value: z.string() }).strict()),
  })
  .strict()

export const ControlLeaseStateSchema = z
  .object({
    lease: ControlLeaseSnapshotSchema.nullable(),
    remoteControlEnabled: z.boolean(),
    heartbeatTimeoutSeconds: z.number().int().min(1),
    generatedAt: timestamp,
  })
  .strict()

export const ControlLeaseChangedSchema = z
  .object({
    lease: ControlLeaseSnapshotSchema.nullable(),
    remoteControlEnabled: z.boolean().nullable(),
    heartbeatTimeoutSeconds: z.number().int().min(1),
    changedAt: timestamp,
  })
  .strict()

export const BarcodeLabelChangedSchema = z
  .object({
    barcode: nonEmptyText,
    version,
    status: LabelStatusSchema,
    lineStage: LinePassStageSchema,
    verdict: WeightVerdictSchema.nullable(),
    route: PalletRouteSchema.nullable(),
    blockedReason: LabelBlockReasonSchema.nullable(),
    changedAt: timestamp,
  })
  .strict()

export const BarcodeLabelSchema = z
  .object({
    barcode: nonEmptyText,
    workOrderCode: z.string().nullable(),
    finishedMaterialCode: z.string().nullable(),
    finishedMaterialName: z.string().nullable(),
    producedAt: timestamp.nullable(),
    grossWeightKg: z.number().nullable(),
    netWeightKg: z.number().nullable(),
    weightKg: z.number().nullable(),
    remark: z.string().nullable(),
    source: LabelSourceSchema,
    materialBindingStatus: nonEmptyText,
    status: LabelStatusSchema,
    lineStage: LinePassStageSchema,
    mesSyncedAt: timestamp.nullable(),
    recipeVersionId: nonEmptyText.nullable(),
    recipeCode: z.string().nullable(),
    weightUnit: z.string().nullable(),
    weightQuality: nonEmptyText,
    weightFreshness: nonEmptyText,
    weightStable: z.boolean(),
    weightObservedAt: timestamp.nullable(),
    nominalPackedUnitWeightKg: z.number().nonnegative().nullable(),
    deviationKg: z.number().nullable(),
    deviationPercent: z.number().nullable(),
    verdict: WeightVerdictSchema.nullable(),
    judgmentReason: z.string().nullable(),
    policyVersion: z.string().nullable(),
    route: PalletRouteSchema.nullable(),
    routingPolicyVersion: z.string().nullable(),
    routedAt: timestamp.nullable(),
    blockedReason: LabelBlockReasonSchema.nullable(),
    blockDetail: z.string().nullable(),
    // S2 扫码时分配的具体托盘工位；放料前改派以事件留痕。
    reservedPalletStationId: z.string().nullable(),
    targetBoxSequence: z.number().int().positive().nullable(),
    pickStationBlockDetail: z.string().nullable(),
    pickStationBlockReason: z.string().nullable(),
    createdBy: z.string().nullable(),
    createdAt: timestamp,
    identifiedAt: timestamp.nullable(),
    updatedAt: timestamp,
    endedAt: timestamp.nullable(),
    version,
  })
  .strict()

export const BarcodeLabelPageSchema = z
  .object({
    items: z.array(BarcodeLabelSchema),
    page: z.number().int().positive(),
    pageSize: z.number().int().positive(),
    total: z.number().int().nonnegative(),
    pendingBindingCount: z.number().int().nonnegative().optional(),
    boundCount: z.number().int().nonnegative().optional(),
    inProgressCount: z.number().int().nonnegative().optional(),
    mesConnected: z.boolean().optional(),
  })
  .strict()

export const BarcodeLabelImportItemSchema = z
  .object({
    barcode: nonEmptyText,
    workOrderCode: z.string().nullable().optional(),
    finishedMaterialCode: z.string().nullable().optional(),
    finishedMaterialName: z.string().nullable().optional(),
    grossWeightKg: z.number().nullable().optional(),
    netWeightKg: z.number().nullable().optional(),
    measuredWeightKg: z.number().nullable().optional(),
    producedAt: timestamp.nullable().optional(),
    remark: z.string().nullable().optional(),
  })
  .strict()

export const MesWorkOrderLabelsPreviewResponseSchema = z
  .object({
    success: z.boolean(),
    statusCode: z.number().int(),
    message: z.string(),
    items: z.array(BarcodeLabelImportItemSchema),
  })
  .strict()

export const LabelCreatePayloadSchema = z
  .object({
    barcode: nonEmptyText,
    workOrderCode: z.string().nullable().optional(),
    finishedMaterialCode: z.string().nullable().optional(),
    recipeVersionId: z.string().nullable().optional(),
    grossWeightKg: z.number().nullable().optional(),
    netWeightKg: z.number().nullable().optional(),
    measuredWeightKg: z.number().nullable().optional(),
    remark: z.string().nullable().optional(),
  })
  .strict()

export const LabelRemovePayloadSchema = z
  .object({
    barcode: nonEmptyText,
    reason: z.string().nullable().optional(),
    physicalDelete: z.boolean().optional(),
  })
  .strict()

export const LabelBatchRemovePayloadSchema = z
  .object({
    barcodes: z.array(nonEmptyText).min(1),
    reason: z.string().nullable().optional(),
    physicalDelete: z.boolean().optional(),
  })
  .strict()

export const LabelUpdatePayloadSchema = z
  .object({
    barcode: nonEmptyText,
    workOrderCode: z.string().nullable().optional(),
    finishedMaterialCode: z.string().nullable().optional(),
    recipeVersionId: z.string().nullable().optional(),
    grossWeightKg: z.number().nullable().optional(),
    netWeightKg: z.number().nullable().optional(),
    measuredWeightKg: z.number().nullable().optional(),
    remark: z.string().nullable().optional(),
  })
  .strict()

export const TraceDetailSchema = z
  .object({
    label: BarcodeLabelSchema,
    pickTasks: z.array(TracePickTaskSchema),
    placeTasks: z.array(TracePlaceTaskSchema),
  })
  .strict()

export function PagedResultSchema<T extends z.ZodType>(itemSchema: T) {
  return z.object({
    items: z.array(itemSchema),
    page: z.number().int().positive(),
    pageSize: z.number().int().positive(),
    total: z.number().int().nonnegative(),
  })
}

export const DeviceHealthSchema = z.object({
  deviceId: nonEmptyText,
  runtimeState: nonEmptyText,
  quality: DataQualitySchema,
  freshness: FreshnessStateSchema,
  sourceTimestamp: timestamp.nullable(),
  receivedAt: timestamp.nullable(),
  connectionEpoch: version,
  version,
  disabledReason: z.string().nullable(),
})

export const CommandProjectionSchema = z.object({
  commandId: nonEmptyText,
  commandType: nonEmptyText,
  state: CommandStateSchema,
  version,
  updatedAt: timestamp,
  correlationId: nonEmptyText,
  failureCode: z.string().nullable(),
  failureDetail: z.string().nullable(),
})

export const CommandStateChangedSchema = z.object({
  commandId: nonEmptyText,
  commandType: nonEmptyText,
  state: CommandStateSchema,
  version,
  correlationId: nonEmptyText,
  failureCode: z.string().nullable(),
  failureDetail: z.string().nullable(),
})

export const RecipeVersionChangedSchema = z
  .object({
    recipeVersionId: nonEmptyText,
    recipeId: nonEmptyText,
    revision: version,
    version,
    lifecycle: RecipeLifecycleSchema,
    productionEligibility: ProductionEligibilityStatusSchema,
    contentHash: nonEmptyText.nullable(),
    updatedAt: timestamp,
  })
  .strict()

export const PalletStationChangedSchema = z
  .object({
    palletStationId: nonEmptyText,
    stateVersion: version,
    state: PalletStationStateSchema,
    palletCycleId: nonEmptyText.nullable(),
    totalPlacedCount: z.number().int().nonnegative(),
    isEnabled: z.boolean(),
    isPalletPresent: z.boolean(),
    changedAt: timestamp,
  })
  .strict()

export const AlarmProjectionSchema = z.object({
  alarmId: nonEmptyText,
  severity: nonEmptyText,
  code: nonEmptyText,
  message: z.string(),
  source: z.string().default(''),
  raisedAt: timestamp,
  acknowledged: z.boolean(),
  version: z.number().int().nonnegative().default(1),
  state: z.string().optional(),
  acknowledgedAt: timestamp.nullable().optional(),
  acknowledgedBy: z.string().nullable().optional(),
  resetAt: timestamp.nullable().optional(),
  resetBy: z.string().nullable().optional(),
})

export const RuntimeSnapshotSchema = z
  .object({
    serverEpoch: nonEmptyText,
    snapshotVersion: version,
    lastStreamSeq: version,
    generatedAt: timestamp,
    operatingMode: OperatingModeSchema,
    runtimeState: RuntimeStateSchema,
    serviceReady: z.boolean(),
    operationalReady: z.boolean(),
    operationalDisabledReasons: z.array(nonEmptyText),
    devices: z.array(DeviceHealthSchema),
    activeCommandCount: z.number().int().nonnegative(),
    activeCommandsTruncated: z.boolean(),
    activeCommands: z.array(CommandProjectionSchema),
    activeAlarms: z.array(AlarmProjectionSchema),
  })
  .superRefine((snapshot, context) => {
    if (snapshot.activeCommandCount < snapshot.activeCommands.length) {
      context.addIssue({
        code: 'custom',
        path: ['activeCommandCount'],
        message: 'activeCommandCount cannot be smaller than the projected command array.',
      })
    }
    if (!snapshot.activeCommandsTruncated && snapshot.activeCommandCount !== snapshot.activeCommands.length) {
      context.addIssue({
        code: 'custom',
        path: ['activeCommandsTruncated'],
        message: 'A non-truncated active command projection must contain the declared count.',
      })
    }
  })

export const CommandReceiptSchema = z.object({
  commandId: nonEmptyText,
  correlationId: nonEmptyText,
  currentState: CommandStateSchema,
  acceptedAt: timestamp,
  version,
  duplicate: z.boolean(),
})

export const CommandStatusSchema = z.object({
  commandId: nonEmptyText,
  commandType: nonEmptyText,
  state: CommandStateSchema,
  version,
  createdAt: timestamp,
  updatedAt: timestamp,
  correlationId: nonEmptyText,
  failureCode: z.string().nullable(),
  failureDetail: z.string().nullable(),
})

export const CommandAuditItemSchema = z
  .object({
    commandId: nonEmptyText,
    commandType: nonEmptyText,
    state: CommandStateSchema,
    actorUserId: nonEmptyText,
    reason: z.string().nullable(),
    expectedVersion: version.nullable(),
    version,
    createdAt: timestamp,
    updatedAt: timestamp,
    correlationId: nonEmptyText,
    failureCode: z.string().nullable(),
  })
  .strict()

const ObservabilityDatabaseSchema = z
  .object({
    schemaVersion: nonEmptyText,
    writable: z.boolean(),
    disabledReason: z.string().nullable(),
  })
  .strict()

const RealtimeDeliveryObservabilitySchema = z
  .object({
    ready: z.boolean(),
    lastSuccessfulCycleAt: timestamp.nullable(),
    lastAttemptAt: timestamp.nullable(),
    consecutiveFailures: version,
    lastBatchSize: version,
    lastBatchSaturated: z.boolean(),
    disabledReason: z.string().nullable(),
  })
  .strict()

const ProcessResourceObservabilitySchema = z
  .object({
    startedAt: timestamp,
    uptime: nonEmptyText,
    workingSetBytes: version,
    managedHeapBytes: version,
    threadCount: version,
  })
  .strict()

export const RuntimeObservabilitySchema = z
  .object({
    serverEpoch: nonEmptyText,
    snapshotVersion: version,
    lastStreamSeq: version,
    generatedAt: timestamp,
    operatingMode: OperatingModeSchema,
    runtimeState: RuntimeStateSchema,
    serviceReady: z.boolean(),
    operationalReady: z.boolean(),
    disabledReasons: z.array(nonEmptyText),
    dpsDatabase: ObservabilityDatabaseSchema,
    identityDatabase: ObservabilityDatabaseSchema,
    realtimeDelivery: RealtimeDeliveryObservabilitySchema,
    process: ProcessResourceObservabilitySchema,
  })
  .strict()

const envelopeMetadata = {
  serverEpoch: nonEmptyText,
  snapshotVersion: version,
  streamSeq: version,
  occurredAt: timestamp,
}

export const SystemDictUpdatedSchema = z
  .object({
    typeCode: nonEmptyText,
    typeInstanceId: nonEmptyText,
    version: version,
    action: nonEmptyText,
    occurredAt: timestamp,
  })
  .strict()

export const PlcDialogChangedSchema = z
  .object({
    area: nonEmptyText,
    dialogCode: nonEmptyText,
    dialogType: nonEmptyText,
    dialogMessage: nonEmptyText,
    isRequested: z.boolean(),
    changedAt: timestamp,
  })
  .strict()

export const BomChangedSchema = z
  .object({
    bomId: nonEmptyText,
    bomCode: nonEmptyText,
    packagingMaterialCode: nonEmptyText,
    changeKind: nonEmptyText,
    version,
    changedAt: timestamp,
  })
  .strict()

export const RealtimeEnvelopeSchema = z.discriminatedUnion('type', [
  z.object({
    ...envelopeMetadata,
    type: z.literal('CommandStateChanged'),
    data: CommandStateChangedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('RecipeVersionChanged'),
    data: RecipeVersionChangedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('PalletStationChanged'),
    data: PalletStationChangedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('BarcodeLabelChanged'),
    data: BarcodeLabelChangedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('RecoveryCaseChanged'),
    data: RecoveryCaseChangedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('ControlLeaseChanged'),
    data: ControlLeaseChangedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('SystemDictUpdated'),
    data: SystemDictUpdatedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('PlcDialogChanged'),
    data: PlcDialogChangedSchema,
  }),
  z.object({
    ...envelopeMetadata,
    type: z.literal('BomChanged'),
    data: BomChangedSchema,
  }),
])

export type ValidatedRealtimeEnvelope = z.infer<typeof RealtimeEnvelopeSchema>

export const DeviceLedgerItemSchema = z.object({
  deviceId: nonEmptyText,
  name: nonEmptyText,
  deviceType: nonEmptyText,
  deviceProfile: nonEmptyText,
  protocol: nonEmptyText,
  connectionProfile: z.string(),
  bindingProfile: z.string(),
  timingProfile: z.string().nullable(),
  enabled: z.boolean(),
  criticality: z.enum(['Normal', 'Critical']),
  revision: z.number().int(),
  activeRevision: z.number().int().nullable(),
  configurationSha256: z.string().nullable(),
  activationPhase: z.string(),
  createdAtUtc: timestamp,
  updatedAtUtc: timestamp,
  observationSummary: z.string().nullable().optional(),
})

export const DeviceLedgerPageResponseSchema = z.object({
  items: z.array(DeviceLedgerItemSchema),
  page: z.number().int(),
  pageSize: z.number().int(),
  total: z.number().int(),
})

export const DeviceProfileTemplateSchema = z.object({
  profileId: nonEmptyText,
  displayName: nonEmptyText,
  supportedProtocols: z.array(z.string()),
  defaultConnectionProfileJson: z.string(),
  defaultBindingProfileJson: z.string(),
  defaultTimingProfileJson: z.string().nullable(),
})

export const DeviceProfilesResponseSchema = z.object({
  profiles: z.array(DeviceProfileTemplateSchema),
})

export const DeviceWriteAuditItemSchema = z.object({
  auditId: nonEmptyText,
  deviceId: nonEmptyText,
  operationKind: nonEmptyText,
  logicalKey: nonEmptyText,
  valueSummary: z.string(),
  resultTransportStatus: nonEmptyText,
  protocolStatus: z.string().nullable(),
  requestedAtUtc: timestamp,
  durationMs: z.number(),
})

export const DeviceDiagnosticsResponseSchema = z.object({
  deviceId: nonEmptyText,
  name: nonEmptyText,
  deviceType: nonEmptyText,
  protocol: nonEmptyText,
  activeRevision: z.number().int().nullable(),
  configurationSha256: z.string().nullable(),
  runtimeState: nonEmptyText,
  quality: nonEmptyText,
  freshness: nonEmptyText,
  connected: z.boolean(),
  reconnectCount: z.number().int(),
  consecutiveFailures: z.number().int(),
  lastHeartbeatUtc: timestamp.nullable(),
  latencyMs: z.number(),
  lastError: z.string().nullable(),
  isSuspended: z.boolean(),
  latestWriteAudits: z.array(DeviceWriteAuditItemSchema),
})

export const PeripheralRecordItemSchema = z.object({
  sequence: z.number(),
  deviceId: nonEmptyText,
  timestampUtc: timestamp,
  barcode: z.string().nullable(),
  weight: z.number().nullable(),
  unit: z.string().nullable(),
  stable: z.boolean().nullable(),
  quality: nonEmptyText,
  freshness: nonEmptyText,
  detail: z.string().nullable(),
})

export const PeripheralLiveResponseSchema = z.object({
  deviceId: nonEmptyText,
  deviceType: nonEmptyText,
  protocol: nonEmptyText,
  connected: z.boolean(),
  sampledAtUtc: timestamp,
  currentWeight: z.number().nullable(),
  weightUnit: z.string().nullable(),
  isStable: z.boolean().nullable(),
  lastBarcode: z.string().nullable(),
  lastScanTimeUtc: timestamp.nullable(),
  quality: nonEmptyText,
  history: z.array(PeripheralRecordItemSchema),
  decimals: z.number().int().optional(),
})

export const PeripheralHistoryResponseSchema = z.object({
  deviceId: nonEmptyText,
  page: z.number().int(),
  pageSize: z.number().int(),
  totalCount: z.number().int(),
  items: z.array(PeripheralRecordItemSchema),
})

export const PeripheralTriggerResponseSchema = z.object({
  success: z.boolean(),
  message: z.string(),
  barcode: z.string().nullable().optional(),
  weight: z.number().nullable().optional(),
  unit: z.string().nullable().optional(),
  stable: z.boolean().nullable().optional(),
  latencyMs: z.number().optional(),
  decimals: z.number().int().optional(),
})

export const PalletStationCalibrationResponseSchema = z.object({
  stationId: nonEmptyText,
  area: z.enum(['A', 'B']),
  stationIndex: z.number().int(),
  originX: z.number(),
  originY: z.number(),
  originZ: z.number(),
  originR: z.number(),
  version: version,
  updatedAt: timestamp,
  updatedBy: z.string().nullable(),
  notes: z.string().nullable(),
})

export const PickPointCalibrationResponseSchema = z.object({
  area: z.enum(['A', 'B']),
  pickX: z.number(),
  pickY: z.number(),
  pickZ: z.number(),
  pickR: z.number(),
  version: version,
  updatedAt: timestamp,
  updatedBy: z.string().nullable(),
  notes: z.string().nullable(),
})

export const CalibrationSnapshotResponseSchema = z.object({
  stations: z.array(PalletStationCalibrationResponseSchema),
  pickPoints: z.array(PickPointCalibrationResponseSchema),
  timestamp: timestamp,
})

export const CalibrationSavePayloadSchema = z.object({
  targetType: z.enum(['Station', 'PickPoint']),
  targetId: nonEmptyText,
  x: z.number(),
  y: z.number(),
  z: z.number(),
  r: z.number(),
  notes: z.string().nullable().optional(),
  frameKind: z.enum(['LegacyTeachPoint', 'LocatingFaces']).nullable().optional(),
  inwardUDeg: z.number().nullable().optional(),
  inwardVDeg: z.number().nullable().optional(),
  approachRDeg: z.number().nullable().optional(),
  entrySwapLengthWidth: z.boolean().nullable().optional(),
})

export const DeviceSuctionCupStatusSchema = z.object({
  cupIndex: z.number().int(),
  suctionActive: z.boolean(),
  breakActive: z.boolean(),
  vacuumOk: z.boolean(),
})

export const DeviceTelemetryResponseSchema = z.object({
  deviceId: nonEmptyText,
  robotId: nonEmptyText,
  actualX: z.number(),
  actualY: z.number(),
  actualZ: z.number(),
  actualR: z.number(),
  targetX: z.number(),
  targetY: z.number(),
  targetZ: z.number(),
  targetR: z.number(),
  emergencyStop: z.boolean(),
  safetyDoorInterlock: z.boolean(),
  servoEnabled: z.boolean(),
  flowReset: z.boolean(),
  materialPresent: z.boolean(),
  inMotion: z.boolean(),
  inPosition: z.boolean(),
  error: z.boolean(),
  errorCode: z.number().int(),
  suctionCups: z.array(DeviceSuctionCupStatusSchema),
  sampledAtUtc: timestamp,
})

export const AlarmHistoryResponseSchema = z.array(AlarmProjectionSchema)
export const DeviceConnectionProbeResponseSchema = z.object({
  success: z.boolean(),
  latencyMs: z.number(),
  message: z.string(),
  details: z.string().nullable().optional(),
})

export const DeviceJogRenewLeaseResponseSchema = z.object({
  success: z.boolean(),
  deviceId: nonEmptyText,
  remainingMs: z.number(),
  message: z.string(),
})

export const DeviceReconnectResponseSchema = z.object({
  success: z.boolean(),
  deviceId: nonEmptyText,
  message: z.string(),
})

export const DevicePointItemDtoSchema = z.object({
  pointKey: nonEmptyText,
  nodeId: z.string(),
  category: z.string(),
  area: z.string(),
  dataType: z.string(),
  access: z.enum(['ReadOnly', 'WriteOnly', 'ReadWrite']),
  currentValue: z.unknown(),
  sampledAtUtc: timestamp.nullable().optional(),
})

export const DevicePointsResponseSchema = z.object({
  deviceId: nonEmptyText,
  sampledAtUtc: timestamp,
  totalCount: z.number().int(),
  points: z.array(DevicePointItemDtoSchema),
})

export const SubscriptionMetricsSchema = z.object({
  totalPlanned: z.number().int(),
  establishedCount: z.number().int(),
  abnormalCount: z.number().int(),
  unestablishedCount: z.number().int(),
})

export const SubscriptionAssociatedDeviceSchema = z.object({
  deviceId: z.string(),
  deviceName: z.string(),
  deviceType: z.string(),
  revision: z.number().int(),
  activeRevision: z.number().int().nullable(),
  hasDraft: z.boolean(),
})

export const SubscriptionStatusSchema = z.enum([
  'NormalCollecting',
  'Connecting',
  'Creating',
  'PartialAbnormal',
  'Unestablished',
  'Faulted',
  'Stale',
  'Closed',
])

export const PointQualitySchema = z.enum(['Good', 'Bad', 'Uncertain', 'Unknown'])

export const SubscriptionItemSchema = z.object({
  subscriptionId: z.string(),
  subscriptionName: z.string(),
  endpointUrl: z.string(),
  associatedDevices: z.array(SubscriptionAssociatedDeviceSchema),
  status: SubscriptionStatusSchema,
  statusText: z.string(),
  activePointsCount: z.number().int(),
  totalPointsCount: z.number().int(),
  publishingIntervalMs: z.number().int(),
  lastPublishTimeUtc: timestamp.nullable().optional(),
  hasPendingDraft: z.boolean(),
})

export const SubscriptionPageResponseSchema = z.object({
  metrics: SubscriptionMetricsSchema,
  items: z.array(SubscriptionItemSchema),
  page: z.number().int(),
  pageSize: z.number().int(),
  total: z.number().int(),
})

export const SubscriptionDetailResponseSchema = z.object({
  subscriptionId: z.string(),
  subscriptionName: z.string(),
  endpointUrl: z.string(),
  status: z.string(),
  statusText: z.string(),
  associatedDevices: z.array(SubscriptionAssociatedDeviceSchema),
  activePointsCount: z.number().int(),
  totalPointsCount: z.number().int(),
  publishingIntervalMs: z.number().int(),
  keepAliveCount: z.number().int(),
  lifetimeCount: z.number().int(),
  maxNotificationsPerPublish: z.number().int(),
  lastPublishTimeUtc: timestamp.nullable().optional(),
  hasPendingDraft: z.boolean(),
  pendingDraftSummary: z.string().nullable().optional(),
  connectionEpoch: z.string().nullable().optional(),
  lastError: z.string().nullable().optional(),
})

export const SubscriptionPointItemSchema = z.object({
  pointId: z.string(),
  pointName: z.string(),
  nodeId: z.string(),
  dataType: z.string(),
  quality: PointQualitySchema,
  qualityText: z.string(),
  value: z.unknown().optional(),
  samplingIntervalMs: z.number().int(),
  assignedDevices: z.array(z.string()),
  isRequired: z.boolean(),
  isAbnormal: z.boolean(),
  failureReason: z.string().nullable().optional(),
  lastUpdatedUtc: timestamp.nullable().optional(),
})

export const SubscriptionPointsPageResponseSchema = z.object({
  items: z.array(SubscriptionPointItemSchema),
  page: z.number().int(),
  pageSize: z.number().int(),
  total: z.number().int(),
})

export const SubscriptionParameterItemSchema = z.object({
  name: z.string(),
  displayName: z.string(),
  activeValue: z.unknown().optional(),
  revisedValue: z.unknown().optional(),
  draftValue: z.unknown().optional(),
  unit: z.string(),
  description: z.string(),
})

export const SubscriptionParametersResponseSchema = z.object({
  subscriptionId: z.string(),
  parameters: z.array(SubscriptionParameterItemSchema),
})

export const SubscriptionAuditItemSchema = z.object({
  auditId: z.string(),
  timestampUtc: timestamp,
  operator: z.string(),
  actionType: z.string(),
  reason: z.string(),
  scope: z.string(),
  result: z.string(),
  detail: z.string(),
})

export const SubscriptionAuditsPageResponseSchema = z.object({
  items: z.array(SubscriptionAuditItemSchema),
  page: z.number().int(),
  pageSize: z.number().int(),
  total: z.number().int(),
})

export const SubscriptionDiagnosticsExportResponseSchema = z.object({
  subscriptionId: z.string(),
  content: z.string(),
  fileName: z.string(),
  exportedAtUtc: timestamp,
})

export const DeviceLogItemSchema = z.object({
  logId: z.number(),
  correlationId: z.string().nullable(),
  deviceId: z.string(),
  stationId: z.string().nullable(),
  interactionType: z.string(),
  direction: z.string(),
  status: z.string(),
  durationMs: z.number(),
  payloadSummary: z.string().nullable(),
  detail: z.string().nullable(),
  occurredAtUtc: timestamp,
  barcode: z.string().nullable(),
  rawData: z.string().nullable(),
})

export const DeviceLogItemListSchema = z.array(DeviceLogItemSchema)

export const DeviceLogPageResponseSchema = z.object({
  items: z.array(DeviceLogItemSchema),
  page: z.number().int(),
  pageSize: z.number().int(),
  totalCount: z.number().int(),
})

export const BomHeaderResponseSchema = z
  .object({
    bomId: nonEmptyText,
    bomCode: nonEmptyText,
    packagingMaterialId: nonEmptyText,
    packagingMaterialCode: nonEmptyText,
    packagingMaterialName: nonEmptyText,
    packagingMaterialStatus: nonEmptyText,
    lengthMm: z.number().nullable(),
    widthMm: z.number().nullable(),
    heightMm: z.number().nullable(),
    tareWeightKg: z.number().nullable(),
    isEnabled: z.boolean(),
    notes: z.string().nullable(),
    enabledItemCount: z.number().int().nonnegative(),
    totalItemCount: z.number().int().nonnegative(),
    version,
    createdAt: timestamp,
    updatedAt: timestamp,
  })
  .strict()

export const BomKpiSummaryResponseSchema = z
  .object({
    totalHeaderCount: z.number().int().nonnegative(),
    enabledHeaderCount: z.number().int().nonnegative(),
    boundFinishedMaterialCount: z.number().int().nonnegative(),
    unboundFinishedMaterialCount: z.number().int().nonnegative(),
  })
  .strict()

export const BomHeaderPageResponseSchema = z
  .object({
    items: z.array(BomHeaderResponseSchema),
    page: z.number().int().positive(),
    pageSize: z.number().int().positive(),
    total: z.number().int().nonnegative(),
    kpi: BomKpiSummaryResponseSchema,
  })
  .strict()

export const BomItemResponseSchema = z
  .object({
    itemId: nonEmptyText,
    bomId: nonEmptyText,
    finishedMaterialId: nonEmptyText,
    finishedMaterialCode: nonEmptyText,
    finishedMaterialName: nonEmptyText,
    finishedMaterialSpec: z.string().nullable(),
    finishedMaterialStatus: nonEmptyText,
    unitOfMeasure: nonEmptyText,
    packQuantity: z.number().int().positive(),
    nominalGrossWeightKg: z.number().nullable(),
    nominalNetWeightKg: z.number().nullable(),
    isEnabled: z.boolean(),
    notes: z.string().nullable(),
    version,
    createdAt: timestamp,
    updatedAt: timestamp,
  })
  .strict()

export const BomDetailResponseSchema = z
  .object({
    header: BomHeaderResponseSchema,
    items: z.array(BomItemResponseSchema),
  })
  .strict()

export const UnboundFinishedMaterialResponseSchema = z
  .object({
    materialId: nonEmptyText,
    code: nonEmptyText,
    name: nonEmptyText,
    spec: z.string().nullable(),
    status: nonEmptyText,
    unitOfMeasure: nonEmptyText,
  })
  .strict()

export const UnboundFinishedMaterialPageResponseSchema = z
  .object({
    items: z.array(UnboundFinishedMaterialResponseSchema),
    page: z.number().int().positive(),
    pageSize: z.number().int().positive(),
    total: z.number().int().nonnegative(),
  })
  .strict()

export const ResolvedMaterialBomResponseSchema = z
  .object({
    bomId: nonEmptyText,
    bomCode: nonEmptyText,
    packagingMaterialId: nonEmptyText,
    packagingMaterialCode: nonEmptyText,
    packagingMaterialName: nonEmptyText,
    packagingLengthMm: z.number().nullable(),
    packagingWidthMm: z.number().nullable(),
    packagingHeightMm: z.number().nullable(),
    packagingTareWeightKg: z.number().nullable(),
    finishedMaterialId: nonEmptyText,
    finishedMaterialCode: nonEmptyText,
    finishedMaterialName: nonEmptyText,
    packQuantity: z.number().int().positive(),
    nominalGrossWeightKg: z.number().nullable(),
    nominalNetWeightKg: z.number().nullable(),
  })
  .strict()

export const OrderableFinishedMaterialResponseSchema = z
  .object({
    materialId: nonEmptyText,
    code: nonEmptyText,
    name: nonEmptyText,
    spec: z.string().nullable(),
    packagingMaterialCode: nonEmptyText,
    recipeCode: nonEmptyText,
  })
  .strict()

export const OrderableFinishedMaterialPageResponseSchema = z
  .object({
    items: z.array(OrderableFinishedMaterialResponseSchema),
    total: z.number().int().nonnegative(),
  })
  .strict()

export const DeviceLogStatisticsResponseSchema = z.object({
  todayTotal: z.number(),
  avgScanLatencyMs: z.number(),
  avgScaleLatencyMs: z.number(),
  watchdogRescueCount: z.number(),
})
