import { readdir, readFile } from 'node:fs/promises'
import { basename, join, relative } from 'node:path'

const allowDraftArtifact = process.env.DPS_ALLOW_DRAFT_CONTRACT === 'true'
const requestedArtifactClass = process.env.DPS_ARTIFACT_CLASS?.trim() || 'Development'
const developmentIdentity = /(?:^|[-._])(dev|draft|smoke)(?:$|[-._])/i
const productionReleaseId = /^\d+\.\d+\.\d+(?:-(?:rc|candidate)\.\d+)?(?:\+[0-9A-Za-z.-]+)?$/
const forbidden = [
  'VITE_ENABLE_CONTRACT_SIMULATOR',
  'createSimulatorServices',
  'SIM-ADMIN',
  'SIM-EPOCH',
  'sim-admin',
  'admin / 12345678',
  'cdnjs.cloudflare.com',
  'http://192.168.',
  'navigator.serviceWorker.register',
  'DevSimulationDock',
  'http://127.0.0.1:15000',
  'sim-dock-wrapper',
]

if (!allowDraftArtifact) forbidden.push('0.1.0-dev', '3.0.0-candidate')

const forbiddenFileNames = [
  /(?:^|[-_.])simulator(?:[-_.]|$)/i,
  /(?:^|[-_.])simulation-dock(?:[-_.]|$)/i,
  /(?:^|[-_.])service-worker(?:[-_.]|$)/i,
  /(?:^|[-_.])sw\.js$/i,
  /\.map$/i,
  /manifest\.webmanifest$/i,
]

async function filesIn(directory) {
  const entries = await readdir(directory, { withFileTypes: true })
  return (
    await Promise.all(
      entries.map(async (entry) => {
        const path = join(directory, entry.name)
        return entry.isDirectory() ? filesIn(path) : [path]
      }),
    )
  ).flat()
}

const allFiles = await filesIn('dist')
const files = allFiles.filter((file) => /\.(?:html|js|css|json)$/.test(file))
const violations = []

try {
  const manifest = JSON.parse(await readFile(join('dist', 'release-manifest.json'), 'utf8'))
  if (!['Development', 'ProductionCandidate'].includes(requestedArtifactClass)) {
    violations.push('DPS_ARTIFACT_CLASS must be Development or ProductionCandidate')
  } else if (
    typeof manifest.releaseId !== 'string' ||
    typeof manifest.contractVersion !== 'string' ||
    typeof manifest.artifactClass !== 'string'
  ) {
    violations.push('release-manifest.json: invalid ReleaseId/ContractVersion')
  } else {
    if (manifest.artifactClass !== requestedArtifactClass) {
      violations.push('release-manifest.json: artifact class does not match DPS_ARTIFACT_CLASS')
    }
    const developmentRelease = developmentIdentity.test(manifest.releaseId)
    const draftContract = /draft/i.test(manifest.contractVersion)
    if (
      requestedArtifactClass === 'ProductionCandidate' &&
      (allowDraftArtifact ||
        developmentRelease ||
        draftContract ||
        !productionReleaseId.test(manifest.releaseId))
    ) {
      violations.push('release-manifest.json: invalid ProductionCandidate identity')
    }
    if (
      requestedArtifactClass === 'Development' &&
      (developmentRelease || draftContract) &&
      !allowDraftArtifact
    ) {
      violations.push('release-manifest.json: Draft Development artifact lacks explicit allowance')
    }
  }
} catch {
  violations.push('release-manifest.json: missing or invalid release manifest')
}

for (const file of allFiles) {
  if (forbiddenFileNames.some((pattern) => pattern.test(basename(file)))) {
    violations.push(`${relative('dist', file)}: forbidden production asset`)
  }
}
for (const file of files) {
  const content = await readFile(file, 'utf8')
  for (const token of forbidden) {
    if (content.includes(token)) violations.push(`${relative('dist', file)}: ${token}`)
  }
}

if (violations.length > 0) {
  throw new Error(`Production artifact contains forbidden content:\n${violations.join('\n')}`)
}

console.log(`${requestedArtifactClass} artifact scan passed (${files.length} text assets).`)
