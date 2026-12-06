import { fileURLToPath, URL } from 'node:url'
import { readFileSync } from 'node:fs'
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'
import { resolveReleasePolicy } from './src/build/release-policy'

const packageJson = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8')) as {
  version: string
}
const { releaseId, contractVersion, artifactClass } = resolveReleasePolicy(process.env, packageJson.version)

export default defineConfig({
  root: fileURLToPath(new URL('.', import.meta.url)),
  plugins: [
    vue(),
    {
      name: 'dps-release-manifest',
      generateBundle() {
        this.emitFile({
          type: 'asset',
          fileName: 'release-manifest.json',
          source: `${JSON.stringify(
            {
              releaseId,
              contractVersion,
              artifactClass,
            },
            null,
            2,
          )}\n`,
        })
      },
    },
  ],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  define: {
    __HMI_RELEASE_ID__: JSON.stringify(releaseId),
    __CONTRACT_VERSION__: JSON.stringify(contractVersion),
    __API_CONTRACT_VERSION__: JSON.stringify(contractVersion),
    __REALTIME_CONTRACT_VERSION__: JSON.stringify(
      process.env.DPS_REALTIME_CONTRACT_VERSION?.trim() || '3.0.0-candidate',
    ),
  },
  build: {
    sourcemap: false,
    target: 'es2022',
    manifest: true,
    rollupOptions: {
      output: {
        manualChunks: {
          vue: ['vue', 'vue-router', 'pinia', 'vue-i18n'],
          signalr: ['@microsoft/signalr'],
          three: ['three'],
        },
      },
    },
  },
  server: {
    host: '127.0.0.1',
    port: 4173,
    strictPort: true,
    proxy: {
      '/api': {
        target: 'http://localhost:5043',
        changeOrigin: true,
      },
      '/hubs': {
        target: 'http://localhost:5043',
        ws: true,
        changeOrigin: true,
      },
      '/health': {
        target: 'http://localhost:5043',
        changeOrigin: true,
      },
    },
  },
})
