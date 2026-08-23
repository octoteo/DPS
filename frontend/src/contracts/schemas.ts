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

export const RecipeSummarySchema = z.object({
  id: nonEmptyText,
  version,
  code: nonEmptyText,
  name: nonEmptyText,
  lifecycle: z.enum(['Draft', 'ReviewReady', 'Approved', 'Published']),
  finishedMaterialCode: nonEmptyText,
  packagingMaterialCode: nonEmptyText,
  layerCount: z.number().int().positive(),
  boxesPerLayer: z.number().int().positive(),
  totalBoxes: z.number().int().nonnegative(),
  nominalPackedUnitWeightKg: z.number().nonnegative(),
})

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

export const AlarmProjectionSchema = z.object({
  alarmId: nonEmptyText,
  severity: nonEmptyText,
  code: nonEmptyText,
  message: z.string(),
  raisedAt: timestamp,
  acknowledged: z.boolean(),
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

export const RealtimeEnvelopeSchema = z.discriminatedUnion('type', [
  z.object({
    ...envelopeMetadata,
    type: z.literal('CommandStateChanged'),
    data: CommandStateChangedSchema,
  }),
])

export type ValidatedRealtimeEnvelope = z.infer<typeof RealtimeEnvelopeSchema>
