<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api, messageOf, statusLabel, type ImportItem, type ImportResult, type Status } from '../api'
import PageHeader from '../components/PageHeader.vue'

const code = ref('')
const bookmarklet = computed(() => 'javascript:' + encodeURIComponent(code.value))
const copied = ref(false)
const items = ref<ImportItem[]>([])
const magazines = ref(false)
const result = ref<ImportResult | null>(null)
const error = ref('')
const busy = ref(false)
onMounted(async () => { code.value = await fetch('/readmoo-export.js').then((r) => r.text()).catch(() => '') })

const chosen = computed(() => items.value.filter((i) => magazines.value || i.type !== 'magazine'))
const count = (s: Status) => chosen.value.filter((i) => i.status === s).length
const magazineCount = computed(() => items.value.filter((i) => i.type === 'magazine').length)

async function copy() {
  try { await navigator.clipboard.writeText(code.value); copied.value = true } catch { error.value = '複製失敗，請改用書籤。' }
}
async function pick(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  error.value = ''
  result.value = null
  items.value = []
  if (!file) return
  try {
    const data = JSON.parse(await file.text())
    if (data?.format !== 'fuguruma-readmoo-1' || !Array.isArray(data.items)) throw 0
    items.value = data.items
  } catch { error.value = '這不是讀墨書櫃的匯出檔，請選 readmoo-library.json。' }
}
async function run() {
  busy.value = true
  error.value = ''
  try { result.value = await api.importReadmoo(chosen.value) } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
</script>

<template>
  <main class="columns">
    <PageHeader title="匯入讀墨"><RouterLink to="/">回藏書</RouterLink></PageHeader>
    <section>
      <h2>1. 在電腦上匯出書櫃</h2>
      <p class="hint">用電腦的瀏覽器做一次就好。小程式只讀瀏覽器裡的書櫃清單，不會讀取密碼，也不會下載書的內容。</p>
      <ol>
        <li>把這個按鈕拖到書籤列：<a class="button" :href="bookmarklet" @click.prevent>匯出讀墨書櫃</a></li>
        <li>登入讀墨，打開<a href="https://next.readmoo.com/read#/library" target="_blank" rel="noopener">書櫃</a>，等書出現。</li>
        <li>按一下剛才的書籤，會下載 readmoo-library.json。</li>
      </ol>
      <button class="quiet" @click="copy">{{ copied ? '已複製。貼到書櫃頁的開發者主控台執行' : '書籤不能用？複製程式碼' }}</button>
    </section>
    <div>
      <section>
        <h2>2. 選擇檔案</h2>
        <input type="file" accept=".json,application/json" aria-label="匯出檔" @change="pick" />
      </section>
      <p v-if="error" role="alert">{{ error }}</p>
      <section v-if="items.length && !result" class="card">
        <p><strong>{{ chosen.length }} 本</strong></p>
        <p class="sub">{{ (['finished', 'reading', 'unread'] as const).map((s) => `${statusLabel[s]} ${count(s)}`).join('、') }}</p>
        <label v-if="magazineCount" class="check"><input v-model="magazines" type="checkbox" />也匯入 {{ magazineCount }} 本雜誌</label>
        <button class="primary" :disabled="busy || !chosen.length" :aria-busy="busy" @click="run">{{ busy ? '匯入中…' : `匯入 ${chosen.length} 本` }}</button>
      </section>
      <section v-if="result" class="card" aria-live="polite">
        <p><strong>匯入完成</strong></p>
        <p>新增 {{ result.added }} 本，{{ result.attached }} 本加到已有的書，更新 {{ result.updated }} 本的閱讀狀態<template v-if="result.unchanged">，{{ result.unchanged }} 本沒有變動</template>。</p>
        <RouterLink class="button primary" to="/names?tab=works">看看有沒有重複的版本</RouterLink>
      </section>
    </div>
    <p class="hint">之後買了新書，重做一次就好。已匯入的書不會重複，閱讀狀態只會往前更新，不會蓋掉你自己標的「已閱讀」。</p>
  </main>
</template>
