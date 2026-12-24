<script setup lang="ts">
import { onMounted, provide, ref } from 'vue'
import { api, ApiError, messageOf } from './api'
import AppLogo from './components/AppLogo.vue'
import Wordmark from './components/Wordmark.vue'
import { outdated } from './update'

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
  } catch (e) {
    if (e instanceof ApiError && e.status === 401) state.value = 'out'
    else { error.value = messageOf(e); state.value = 'error' }
  }
}
onMounted(load)
const reload = () => location.reload()
</script>

<template>
  <button v-if="outdated" class="primary update" @click="reload">有新版本，點這裡更新</button>
  <main v-if="state !== 'in'" class="gate">
    <AppLogo />
    <h1><Wordmark /></h1>
    <p v-if="state === 'loading'">正在喚醒伺服器，第一次可能要等幾秒…</p>
    <template v-else-if="state === 'error'">
      <p role="alert">{{ error }}</p>
      <button class="primary" @click="load">再試一次</button>
    </template>
    <template v-else>
      <p v-if="reason === 'denied'" role="alert">這個 Google 帳號還沒有被加入，請聯絡管理者。</p>
      <p v-else-if="reason" role="alert">登入沒有完成，請再試一次。</p>
      <a class="button primary" href="/api/auth/login">用 Google 登入</a>
    </template>
  </main>
  <template v-else>
    <RouterView />
    <nav>
      <RouterLink to="/">藏書</RouterLink>
      <RouterLink to="/scan" class="scan">掃描</RouterLink>
      <RouterLink to="/names">整理</RouterLink>
      <RouterLink to="/settings">設定</RouterLink>
    </nav>
  </template>
</template>
