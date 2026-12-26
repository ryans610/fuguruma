<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api, messageOf } from '../api'
import AppLogo from './AppLogo.vue'
import InstallGuide from './InstallGuide.vue'
import LibrarySeal from './LibrarySeal.vue'
import Wordmark from './Wordmark.vue'
import { inGroup, loadSharing, sharing } from '../sharing'
import { scheme, schemes, setScheme, setTheme, theme, themes } from '../theme'

const emit = defineEmits<{ leave: [] }>()
const error = ref('')
async function logout() {
  try { await api.logout(); location.assign('/') } catch (e) { error.value = messageOf(e) }
}
const groups = computed(() => [...new Set(sharing.value.peers.flatMap((p) => p.groups))].sort().map((name) => ({ name, people: sharing.value.peers.filter((p) => p.groups.includes(name)).map((p) => p.name) })))
const name = ref(sharing.value.name)
const saved = ref(false)
onMounted(async () => {
  const before = name.value
  try { await loadSharing() } catch { return }
  if (name.value === before) name.value = sharing.value.name   // 讀取時已經開始打字就不要蓋掉
})
async function rename() {
  const next = name.value.trim()
  error.value = ''
  try { await api.setName(next); sharing.value.name = name.value = next; saved.value = true } catch (e) { error.value = messageOf(e) }
}
async function setDefault(shared: boolean) {
  const before = sharing.value.shared
  sharing.value.shared = shared
  error.value = ''
  try { await api.setShareDefault(shared ? 'open' : 'closed') } catch (e) { sharing.value.shared = before; error.value = messageOf(e) }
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
  <section class="share">
    <h2>群組</h2>
    <form class="row" @submit.prevent="rename">
      <label class="grow">我的顯示名稱<input v-model="name" maxlength="20" required autocomplete="nickname" enterkeyhint="done" @input="saved = false" /></label>
      <button :disabled="!name.trim() || name.trim() === sharing.name">儲存</button>
    </form>
    <p class="hint" role="status">{{ saved ? '已儲存。' : '群組成員看到的是這個名稱。' }}</p>
    <template v-if="inGroup">
      <ul class="plain">
        <li v-for="g in groups" :key="g.name"><strong>{{ g.name }}</strong><span class="sub">{{ g.people.join('、') }}</span></li>
      </ul>
      <p>我的藏書預設</p>
      <div class="segment" role="radiogroup" aria-label="我的藏書預設">
        <label><input type="radio" name="share-default" :checked="!sharing.shared" @change="setDefault(false)" />不開放</label>
        <label><input type="radio" name="share-default" :checked="sharing.shared" @change="setDefault(true)" />開放</label>
      </div>
      <p class="hint">開放的書，上面每個群組的人都看得到，包含閱讀狀態、標籤、說明、備註和放在哪裡，但不能修改。單獨一本可以在詳細資料設定，整個系列、作者或出版社在「整理」設定。</p>
    </template>
    <p v-else class="hint">你還沒有加入群組，所以沒有人看得到你的藏書。群組由管理者設定。</p>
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
