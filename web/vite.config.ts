import { execSync } from 'node:child_process'
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'
import { VitePWA } from 'vite-plugin-pwa'

/** 這個前端需要的 API 版本，見 src/version.ts。只在 Cloudflare 上打包時寫入，算法和 deploy.yml 相同 */
function apiVersion() {
  if (!process.env.WORKERS_CI) return ''
  const git = (args: string) => execSync(`git ${args}`, { encoding: 'utf8' }).trim()
  try { return `${git('rev-parse HEAD:src')}.${git('log -1 --format=%ct')}` } catch (e) { console.warn('讀不到 git 版本，不檢查 API 版本', e); return '' }
}

export default defineConfig({
  plugins: [
    vue(),
    { name: 'api-version', transformIndexHtml: (html) => html.replace('%API_VERSION%', apiVersion()) },
    VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['apple-touch-icon.png', 'icon.svg'],
      manifest: {
        name: 'FUGURUMA 積ん読文車', short_name: 'FUGURUMA', description: '個人與親友的藏書目錄', lang: 'zh-Hant-TW',
        display: 'standalone', start_url: '/', theme_color: '#f3f3f1', background_color: '#f3f3f1',
        icons: [
          { src: 'icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: 'icon-512.png', sizes: '512x512', type: 'image/png' },
          { src: 'icon-maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      workbox: {
        globPatterns: ['**/*.{js,css,html,png,wasm}'],
        // 只有匯入 Kobo 時才需要，不要每個人都下載
        globIgnores: ['**/node_modules/**/*', '**/sql-wasm*.wasm'],
        // 登入轉址必須真的送到伺服器，不能被 service worker 攔下來回傳首頁
        navigateFallbackDenylist: [/^\/api\//],
      },
    }),
  ],
  server: { proxy: { '/api': 'http://localhost:5080' } },
})
