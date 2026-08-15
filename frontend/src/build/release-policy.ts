export type ArtifactClass = 'Development' | 'ProductionCandidate'

export interface ReleasePolicy {
  releaseId: string
  contractVersion: string
  artifactClass: ArtifactClass
  allowDraftArtifact: boolean
}

type BuildEnvironment = Record<string, string | undefined>

const developmentIdentity = /(?:^|[-._])(dev|draft|smoke)(?:$|[-._])/i
const productionReleaseId = /^\d+\.\d+\.\d+(?:-(?:rc|candidate)\.\d+)?(?:\+[0-9A-Za-z.-]+)?$/

export function resolveReleasePolicy(environment: BuildEnvironment, packageVersion: string): ReleasePolicy {
  const requestedClass = environment.DPS_ARTIFACT_CLASS?.trim() || 'Development'
  if (requestedClass !== 'Development' && requestedClass !== 'ProductionCandidate') {
    throw new Error('DPS_ARTIFACT_CLASS must be Development or ProductionCandidate.')
  }

  const explicitReleaseId = environment.DPS_RELEASE_ID?.trim()
  const explicitContractVersion = environment.DPS_CONTRACT_VERSION?.trim()
  const releaseId = explicitReleaseId || `${packageVersion}-dev`
  const contractVersion = explicitContractVersion || '2.0.0-candidate'
  const allowDraftArtifact = environment.DPS_ALLOW_DRAFT_CONTRACT === 'true'
  const draftContract = /draft/i.test(contractVersion)
  const developmentRelease = developmentIdentity.test(releaseId)

  if (requestedClass === 'ProductionCandidate') {
    if (!explicitReleaseId || !explicitContractVersion) {
      throw new Error('ProductionCandidate requires explicit DPS_RELEASE_ID and DPS_CONTRACT_VERSION.')
    }
    if (allowDraftArtifact || draftContract || developmentRelease || !productionReleaseId.test(releaseId)) {
      throw new Error('ProductionCandidate rejects Draft, Development and EngineeringSmoke identities.')
    }
  } else if ((draftContract || developmentRelease) && !allowDraftArtifact) {
    throw new Error('Draft/development artifacts require explicit DPS_ALLOW_DRAFT_CONTRACT=true.')
  }

  return {
    releaseId,
    contractVersion,
    artifactClass: requestedClass,
    allowDraftArtifact,
  }
}

export function isDevelopmentReleaseId(releaseId: string): boolean {
  return developmentIdentity.test(releaseId)
}

export function isPackProductionReleaseId(releaseId: string): boolean {
  return productionReleaseId.test(releaseId)
}
