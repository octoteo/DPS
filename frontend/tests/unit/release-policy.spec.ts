import { describe, expect, it } from 'vitest'
import { resolveReleasePolicy } from '@/build/release-policy'

describe('release artifact policy', () => {
  it('defaults to Development and still requires an explicit Draft allowance', () => {
    expect(() => resolveReleasePolicy({}, '0.1.0')).toThrow('DPS_ALLOW_DRAFT_CONTRACT=true')
    expect(
      resolveReleasePolicy({ DPS_ARTIFACT_CLASS: 'Development', DPS_ALLOW_DRAFT_CONTRACT: 'true' }, '0.1.0')
        .artifactClass,
    ).toBe('Development')
  })

  it.each(['2.0.0_dev', '2.0.0_smoke', 'release-20260811.1', '2.0.0-rc1', '2.0.0-preview.1'])(
    'rejects pack-incompatible ProductionCandidate ReleaseId %s',
    (releaseId) => {
      expect(() =>
        resolveReleasePolicy(
          {
            DPS_ARTIFACT_CLASS: 'ProductionCandidate',
            DPS_RELEASE_ID: releaseId,
            DPS_CONTRACT_VERSION: '2.0.0',
          },
          '0.1.0',
        ),
      ).toThrow('ProductionCandidate rejects')
    },
  )

  it('rejects a Draft override for ProductionCandidate', () => {
    expect(() =>
      resolveReleasePolicy(
        {
          DPS_ARTIFACT_CLASS: 'ProductionCandidate',
          DPS_RELEASE_ID: '2.0.0-rc.1',
          DPS_CONTRACT_VERSION: '2.0.0-draft',
          DPS_ALLOW_DRAFT_CONTRACT: 'true',
        },
        '0.1.0',
      ),
    ).toThrow('ProductionCandidate rejects')
  })

  it.each(['2.0.0', '2.0.0-rc.1', '2.0.0-candidate.2', '2.0.0+build.7'])(
    'accepts pack-compatible frozen ProductionCandidate ReleaseId %s',
    (releaseId) => {
      expect(
        resolveReleasePolicy(
          {
            DPS_ARTIFACT_CLASS: 'ProductionCandidate',
            DPS_RELEASE_ID: releaseId,
            DPS_CONTRACT_VERSION: '2.0.0',
          },
          '0.1.0',
        ),
      ).toMatchObject({ artifactClass: 'ProductionCandidate', allowDraftArtifact: false })
    },
  )
})
