<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { api, messageOf, statusLabel, type ImportItem, type ImportResult, type ImportSource } from '../api'
import PageHeader from '../components/PageHeader.vue'
import { extras, ImportError, readLibrary, sources } from '../importers'

const from = useRoute().query.from
const source = ref<ImportSource>(sources.find((s) => s.id === from)?.id ?? 'readmoo')
const kindle = computed(() => ({ 'kindle-us': 'read.amazon.com', 'kindle-jp': 'read.amazon.co.jp' } as Partial<Record<ImportSource, string>>)[source.value])
const shop = computed(() => sources.find((s) => s.id === source.value)!.name)

/** 讀墨和 Kindle 要在他們的網頁上執行的小程式 */
const code = ref('')
const bookmarklet = computed(() => 'javascript:' + encodeURIComponent(code.value))
const copied = ref('')
watch(source, async (s) => {
  copied.value = code.value = ''
  if (s === 'kobo') return
  const js = await fetch(s === 'readmoo' ? '/readmoo-export.js' : '/kindle-export.js').then((r) => r.text()).catch(() => '')
  if (source.value === s) code.value = js
}, { immediate: true })

const items = ref<ImportItem[]>([])
const skipped = ref(0)
const check = ref<unknown>()
const types = ref<string[]>([])
const unwanted = ref(new Set<string>())
const result = ref<ImportResult | null>(null)
const error = ref('')
const reading = ref(false)
const busy = ref(false)

const listed = computed(() => items.value.filter((i) => !extras[i.type] || types.value.includes(i.type)))
const chosen = computed(() => listed.value.filter((i) => !unwanted.value.has(i.externalId)))
const others = computed(() => Object.entries(extras).map(([type, label]) => ({ type, label, count: items.value.filter((i) => i.type === type).length })).filter((o) => o.count))
const noProgress = computed(() => !!kindle.value && items.value.every((i) => i.status === 'unread'))

async function copy(what: string, text: string) {
  try { await navigator.clipboard.writeText(text); copied.value = what } catch { error.value = '複製失敗，請檢查瀏覽器的剪貼簿權限。' }
}
async function pick(e: Event) {
  const file = (e.target as HTMLInputElement).files?.[0]
  error.value = copied.value = ''
  result.value = null
  items.value = []
  types.value = []
  unwanted.value = new Set()
  check.value = undefined
  if (!file) return
  reading.value = true
  try {
    const r = await readLibrary(file)
    source.value = r.source
    items.value = r.items
    skipped.value = r.skipped
    check.value = r.check
    if (!r.items.length) error.value = '檔案裡沒有可以匯入的書。'
  } catch (x) {
    error.value = x instanceof ImportError ? x.message : `讀不到這個檔案：${messageOf(x)}`
    check.value = x instanceof ImportError ? x.check : undefined
  } finally { reading.value = false }
}
function toggle(id: string) { if (!unwanted.value.delete(id)) unwanted.value.add(id) }
async function run() {
  busy.value = true
  error.value = ''
  try { result.value = await api.importBooks(source.value, chosen.value) } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
</script>

<template>
  <main class="columns">
    <PageHeader title="匯入電子書"><RouterLink to="/">回藏書</RouterLink></PageHeader>
    <div class="segment from" role="radiogroup" aria-label="平台">
      <label v-for="s in sources" :key="s.id"><input v-model="source" type="radio" :value="s.id" />{{ s.name }}</label>
    </div>
    <section>
      <template v-if="source === 'kobo'">
        <h2>1. 在電腦上找到 Kobo 的資料檔</h2>
        <p class="hint">檔案只在你的瀏覽器裡讀取，不會上傳。送出的只有書目和閱讀狀態，沒有畫線、筆記和帳號資料。</p>
        <ol>
          <li>安裝 <a href="https://help.kobo.com/hc/zh-tw/articles/360017959314" target="_blank" rel="noopener">Kobo 桌面程式</a>，登入並同步，等書都出現後<strong>關閉程式</strong>。</li>
          <li>按「選擇檔案」。Windows 把這一行貼到「檔案名稱」再按 Enter，選 Kobo.sqlite：<code>%LOCALAPPDATA%\Kobo\Kobo Desktop Edition</code></li>
          <li>Mac 在選檔案的視窗按 ⌘⇧G，貼上這一行：<code>~/Library/Application Support/Kobo/Kobo Desktop Edition</code></li>
        </ol>
        <p class="hint">也可以把 Kobo 閱讀器接上電腦，選 .kobo 資料夾裡的 KoboReader.sqlite。</p>
      </template>
      <template v-else>
        <h2>1. 在電腦上匯出書櫃</h2>
        <p v-if="kindle" class="hint">小程式用 Kindle 網頁版自己的書櫃查詢讀書目，不會讀取密碼，也不會下載書的內容。</p>
        <p v-else class="hint">用電腦的瀏覽器做一次就好。小程式只讀瀏覽器裡的書櫃清單，不會讀取密碼，也不會下載書的內容。</p>
        <ol>
          <li>把這個按鈕拖到書籤列：<a class="button" :href="bookmarklet" @click.prevent>匯出{{ kindle ? ' Kindle ' : '讀墨' }}書櫃</a></li>
          <template v-if="kindle">
            <li>打開 <a :href="`https://${kindle}/kindle-library`" target="_blank" rel="noopener">{{ kindle }}</a>，登入買書的帳號，等書出現。</li>
            <li>按一下剛才的書籤，等一下會下載 {{ source }}-library.json。</li>
          </template>
          <template v-else>
            <li>登入讀墨，打開<a href="https://next.readmoo.com/read#/library" target="_blank" rel="noopener">書櫃</a>，等書出現。</li>
            <li>按一下剛才的書籤，會下載 readmoo-library.json。</li>
          </template>
        </ol>
        <button class="quiet" @click="copy('code', code)">{{ copied === 'code' ? '已複製。貼到書櫃頁的開發者主控台執行' : '書籤不能用？複製程式碼' }}</button>
      </template>
    </section>
    <div>
      <section>
        <h2>2. 選擇檔案</h2>
        <input type="file" accept=".json,.sqlite,application/json" aria-label="書櫃的檔案" :disabled="reading || busy" @change="pick" />
      </section>
      <p v-if="reading" role="status">讀取中…</p>
      <p v-if="error" role="alert">{{ error }}</p>
      <section v-if="items.length && !result" class="card">
        <p><strong>{{ shop }}：{{ chosen.length }} 本</strong></p>
        <p class="sub">{{ (['finished', 'reading', 'unread'] as const).map((s) => `${statusLabel[s]} ${chosen.filter((i) => i.status === s).length}`).join('、') }}</p>
        <p v-if="skipped" class="hint">略過 {{ skipped }} 本試閱、推薦或已刪除的書。</p>
        <p v-if="noProgress" class="hint">Kindle 沒有提供閱讀進度，所以全部是尚未閱讀，匯入後可以自己改。</p>
        <p v-else-if="kindle" class="hint">Kindle 沒有「讀完」的標記，這裡把讀到 95% 以上的當成已閱讀。</p>
        <label v-for="o in others" :key="o.type" class="check"><input v-model="types" type="checkbox" :value="o.type" />也匯入 {{ o.count }} 本{{ o.label }}</label>
        <details v-if="listed.length" class="booklist">
          <summary>看清單，取消不要的</summary>
          <button type="button" class="quiet" @click="unwanted = new Set(chosen.length ? listed.map((i) => i.externalId) : [])">{{ chosen.length ? '全部取消' : '全部選取' }}</button>
          <ul class="checks">
            <li v-for="i in listed" :key="i.externalId"><label><input type="checkbox" :checked="!unwanted.has(i.externalId)" @change="toggle(i.externalId)" /><span>{{ i.title }}<span class="sub">{{ [i.authors.map((a) => a.name).join('、'), statusLabel[i.status]].filter(Boolean).join('・') }}</span></span></label></li>
          </ul>
        </details>
        <button class="primary" :disabled="busy || !chosen.length" :aria-busy="busy" @click="run">{{ busy ? '匯入中…' : `匯入 ${chosen.length} 本` }}</button>
      </section>
      <section v-if="result" class="card" aria-live="polite">
        <p><strong>匯入完成</strong></p>
        <p>新增 {{ result.added }} 本，{{ result.attached }} 本加到已有的書，更新 {{ result.updated }} 本的閱讀狀態<template v-if="result.unchanged">，{{ result.unchanged }} 本沒有變動</template>。</p>
        <div class="row wrap">
          <RouterLink class="button primary" to="/names?tab=works">看看有沒有重複的版本</RouterLink>
          <RouterLink v-if="result.added" class="button" to="/names?fill=translators">替書補上譯者</RouterLink>
        </div>
      </section>
      <section v-if="check">
        <button class="quiet" @click="copy('check', JSON.stringify(check, null, 1))">{{ copied === 'check' ? '已複製檢查資訊' : '讀到的書不對？複製檢查資訊' }}</button>
        <p class="hint">只有欄位名稱和各種分類的數量，沒有書名和帳號，可以傳給幫你處理的人。請不要傳 Kobo 的資料檔。</p>
      </section>
    </div>
    <p class="hint">之後買了新書，重做一次就好。已匯入的書不會重複，閱讀狀態只會往前更新，不會蓋掉你自己標的「已閱讀」。</p>
  </main>
</template>
