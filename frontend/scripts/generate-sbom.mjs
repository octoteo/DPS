import { mkdir, readFile, writeFile } from 'node:fs/promises'
import { execFileSync } from 'node:child_process'

const packageJson = JSON.parse(await readFile('package.json', 'utf8'))
const dependencyNames = Object.keys(packageJson.dependencies ?? {}).sort()
const lockText = await readFile('pnpm-lock.yaml', 'utf8')

const components = dependencyNames.map((name) => {
  const escaped = name.replace('/', '\\/')
  const match = lockText.match(new RegExp(`\\n\\s{2}${escaped}@([^:]+):`))
  return {
    type: 'library',
    name,
    version: match?.[1]?.replace(/\(.+$/, '') ?? 'locked',
    purl: `pkg:npm/${encodeURIComponent(name)}@${match?.[1]?.replace(/\(.+$/, '') ?? 'locked'}`,
  }
})

const sbom = {
  bomFormat: 'CycloneDX',
  specVersion: '1.5',
  version: 1,
  metadata: {
    timestamp: new Date().toISOString(),
    component: { type: 'application', name: packageJson.name, version: packageJson.version },
    tools: [{ vendor: 'Domec', name: 'dps-front-sbom-script', version: '1' }],
  },
  components,
}

await mkdir('artifacts', { recursive: true })
await writeFile('artifacts/sbom.cdx.json', `${JSON.stringify(sbom, null, 2)}\n`)
const pnpmCmd = process.platform === 'win32' ? 'pnpm.cmd' : 'pnpm'
execFileSync(pnpmCmd, ['licenses', 'list', '--json'], {
  shell: process.platform === 'win32',
  stdio: [
    'ignore',
    await import('node:fs').then((m) => m.openSync('artifacts/licenses.json', 'w')),
    'inherit',
  ],
})
console.log(`Generated artifacts/sbom.cdx.json with ${components.length} runtime components.`)
