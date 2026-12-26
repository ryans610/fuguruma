<script setup lang="ts">
import { ref } from 'vue'
import { api, messageOf } from '../api'
import AppLogo from './AppLogo.vue'
import InstallGuide from './InstallGuide.vue'
import LibrarySeal from './LibrarySeal.vue'
import Wordmark from './Wordmark.vue'
import { scheme, schemes, setScheme, setTheme, theme, themes } from '../theme'

const emit = defineEmits<{ leave: [] }>()
const error = ref('')
async function logout() {
  try { await api.logout(); location.assign('/') } catch (e) { error.value = messageOf(e) }
}
</script>

<template>
  <section>
    <h2>主題</h2>
    <div class="themes" role="radiogroup" aria-label="主題">
      <label v-for="t in themes" :key="t.id" :data-palette="t.id">
        <input type="radio" name="theme" class="sr" :value="t.id" :checked="theme === t.id" @change="setTheme(t.id)" />
        <AppLogo />
        <span class="name"><strong lang="ja">{{ t.name }}</strong><span class="sub" lang="ja">{{ t.kana }}</span></span>
        <span class="chips" aria-hidden="true"><i v-for="n in 5" :key="n" :style="{ background: `var(--spine-${n})` }" /></span>
      </label>
    </div>
    <div class="segment three" role="radiogroup" aria-label="深淺">
      <label v-for="(label, s) in schemes" :key="s"><input type="radio" name="scheme" :checked="scheme === s" @change="setScheme(s)" />{{ label }}</label>
    </div>
    <p class="hint">只影響這台裝置。主畫面的圖示固定是朱印。</p>
  </section>
  <section class="install">
    <h2>安裝到主畫面</h2>
    <InstallGuide />
  </section>
  <section>
    <h2>資料</h2>
    <RouterLink class="button" to="/import" @click="emit('leave')">匯入讀墨書櫃</RouterLink>
  </section>
  <p v-if="error" role="alert">{{ error }}</p>
  <button class="quiet danger" @click="logout">登出</button>
  <footer class="about">
    <Wordmark />
    <LibrarySeal />
    <p>部分書目資料來自國家圖書館「臺灣出版新書預告書訊」「全國圖書書目資訊網(NBINet)」「國家圖書館館藏書目資訊」，依政府資料開放授權條款第 1 版使用。</p>
    <a href="/privacy">隱私權政策</a>
  </footer>
</template>
