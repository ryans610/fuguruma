<script setup lang="ts">
import { onBeforeUnmount, onMounted, provide, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, ApiError, messageOf } from './api'
import AppLogo from './components/AppLogo.vue'
import FullPage from './components/FullPage.vue'
import LoadingBar from './components/LoadingBar.vue'
import SettingsPanel from './components/SettingsPanel.vue'
import Wordmark from './components/Wordmark.vue'
import { desk, size } from './layout'
import { loadSharing } from './sharing'
import { outdated } from './update'
import { ready, updating } from './version'

const state = ref<'loading' | 'out' | 'in' | 'error'>('loading')
const error = ref('')
const isAdmin = ref(false)
provide('isAdmin', isAdmin)
const reason = new URLSearchParams(location.search).get('signin')

async function load() {
  state.value = 'loading'
  try {
    isAdmin.value = (await api.me()).isAdmin
    state.value = 'in'
    loadSharing().catch(() => {})   // 讀不到時當作沒有群組，不影響自己的書
  } catch (e) {
    if (e instanceof ApiError && e.status === 401) state.value = 'out'
    else { error.value = messageOf(e); state.value = 'error' }
  }
}
onMounted(load)
const slow = ref(false)
let timer = 0
/** 等 API 換成新版，好了就自動繼續 */
watch(updating, (on) => {
  if (!on) return
  const start = Date.now()
  const check = async () => {
    if (await ready()) { updating.value = slow.value = false; return load() }
    slow.value = Date.now() - start > 10 * 60_000
    timer = window.setTimeout(check, 8000)
  }
  timer = window.setTimeout(check, 8000)
})
onBeforeUnmount(() => clearTimeout(timer))
const reload = () => location.reload()

const icons = {
  library: 'M4 4h4v16H4zM8 4h4v16H8zM13.5 5l3.8-1 3.7 15-3.8 1z', scan: 'M4 8V4h4M16 4h4v4M20 16v4h-4M8 20H4v-4M8 8v8M12 8v8M16 8v8',
  names: 'M4 6h9M4 12h9M4 18h5M14 17l2.5 2.5L21 14', settings: 'M4 7h9M17 7h3M4 17h3M11 17h9M15 5v4M9 15v4',
}
// 較寬時設定是側邊面板，換主題時看得到後面的樣子。直接開 /settings 或把手機轉橫也一樣
const route = useRoute()
const router = useRouter()
const settings = ref(false)
watch([size, () => route.path], async () => {
  if (size.value === 'narrow' || route.path !== '/settings') return
  await router.replace('/')
  settings.value = true
})
/** 按 / 跳到搜尋框 */
function slash(e: KeyboardEvent) {
  if (e.key !== '/' || e.ctrlKey || e.metaKey || e.altKey || document.querySelector('dialog:modal') || (e.target as Element).matches('input, select, textarea')) return
  const box = document.querySelector<HTMLInputElement>('main input[type=search]')
  if (box) { e.preventDefault(); box.focus(); box.select() }
}
onMounted(() => addEventListener('keydown', slash))
</script>

<template>
  <LoadingBar />
  <button v-if="outdated" class="primary update" @click="reload">有新版本，點這裡更新</button>
  <main v-if="state !== 'in'" class="gate">
    <AppLogo />
    <h1><Wordmark /></h1>
    <p v-if="state === 'loading'" class="loading">正在喚醒伺服器，第一次可能要等幾秒…</p>
    <template v-else-if="updating">
      <p class="loading" role="status">系統更新中，大約 5 分鐘</p>
      <p>{{ slow ? '這次比平常久，請晚一點再回來。' : '完成後會自動繼續，不用重新整理。' }}</p>
    </template>
    <template v-else-if="state === 'error'">
      <p role="alert">{{ error }}</p>
      <button class="primary" @click="load">再試一次</button>
    </template>
    <template v-else>
      <p v-if="reason === 'denied'" role="alert">這個 Google 帳號還沒有被加入，請聯絡管理者。</p>
      <p v-else-if="reason" role="alert">登入沒有完成，請再試一次。</p>
      <a class="button primary" href="/api/auth/login">用 Google 登入</a>
      <a href="/privacy">隱私權政策</a>
    </template>
  </main>
  <template v-else>
    <RouterView />
    <nav>
      <span class="brand"><AppLogo /><strong>FUGURUMA</strong></span>
      <RouterLink to="/"><svg viewBox="0 0 24 24" aria-hidden="true"><path :d="icons.library" /></svg>藏書</RouterLink>
      <RouterLink to="/scan"><svg viewBox="0 0 24 24" aria-hidden="true"><path :d="icons.scan" /></svg>{{ desk ? '新增' : '掃描' }}</RouterLink>
      <RouterLink to="/names"><svg viewBox="0 0 24 24" aria-hidden="true"><path :d="icons.names" /></svg>整理</RouterLink>
      <RouterLink v-if="size === 'narrow'" to="/settings">設定</RouterLink>
      <button v-else :aria-expanded="settings" @click="settings = true"><svg viewBox="0 0 24 24" aria-hidden="true"><path :d="icons.settings" /></svg>設定</button>
    </nav>
    <FullPage v-if="settings" title="設定" left dismissable @close="settings = false"><SettingsPanel @leave="settings = false" /></FullPage>
  </template>
</template>
