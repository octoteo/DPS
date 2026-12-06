import { fileURLToPath, URL } from 'node:url'
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [vue()],
  define: {
    __HMI_RELEASE_ID__: JSON.stringify('test-release'),
    __CONTRACT_VERSION__: JSON.stringify('4.0.0-candidate'),
    __API_CONTRACT_VERSION__: JSON.stringify('4.0.0-candidate'),
    __REALTIME_CONTRACT_VERSION__: JSON.stringify('3.0.0-candidate'),
  },
  resolve: { alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) } },
  test: {
    environment: 'happy-dom',
    globals: true,
    setupFiles: ['./tests/setup.ts'],
    coverage: {
      provider: 'v8',
      reporter: ['text', 'html', 'json-summary'],
      include: ['src/**/*.{ts,vue}'],
      exclude: ['src/main.ts', 'src/simulator/**'],
    },
  },
})
