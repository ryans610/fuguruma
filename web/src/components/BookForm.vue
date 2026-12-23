<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { api, messageOf, statusLabel, type BookInfo, type Kind, type Status, type Suggestion } from '../api'

const props = defineProps<{ isbn: string; info: BookInfo | null; ownedKinds: Kind[]; ownedTitle?: string }>()
const emit = defineEmits<{ saved: [title: string, workId: string, similar: Suggestion[]]; cancel: [] }>()

// 記住上次的位置與平台，連續掃同一櫃的書時不用重填
const memory = (() => { try { return JSON.parse(localStorage.getItem('last-copy') ?? '{}') } catch { return {} } })()
const f = reactive({
  isbn: props.isbn,
  title: props.info?.title ?? props.ownedTitle ?? '',
  authors: props.info?.authors.length ? props.info.authors.map((a) => ({ ...a })) : [{ name: '', role: '著' }],
  publisher: props.info?.publisher ?? '',
  series: '', seriesNo: '' as string | number,
  pubDate: props.info?.pubDate ?? '',
  kind: (props.ownedKinds.includes('paper') ? 'ebook' : memory.kind ?? 'paper') as Kind,
  platform: memory.platform ?? '', location: memory.location ?? '',
  status: 'unread' as Status,
})
const roles = ['著', '譯', '編', '編著', '主編', '繪', '文', '圖', '攝影']
const seriesNames = ref<string[]>([])
const busy = ref(false)
const error = ref('')
onMounted(async () => { seriesNames.value = (await api.series().catch(() => [])).map((s) => s.name) })

async function save() {
  busy.value = true
  error.value = ''
  try {
    const no = f.seriesNo === '' ? null : Number(f.seriesNo)
    const r = await api.addBook({ ...f, authors: f.authors.filter((a) => a.name.trim()), seriesNo: no, coverUrl: props.info?.coverUrl ?? null,
      platform: f.kind === 'ebook' ? f.platform : '', location: f.kind === 'paper' ? f.location : '' })
    try { localStorage.setItem('last-copy', JSON.stringify({ kind: f.kind, platform: f.platform, location: f.location })) } catch { /* 無痕模式 */ }
    emit('saved', f.title, r.workId, r.similar)
  } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
</script>

<template>
  <form class="card" @submit.prevent="save">
    <p v-if="ownedTitle" class="notice">你已經有這本的{{ ownedKinds.map((k) => (k === 'paper' ? '紙本' : '電子書')).join('和') }}。儲存會再加一個版本。</p>
    <p v-else-if="isbn && !info" class="notice">各個來源都查不到這本書，請自己填寫。</p>
    <div class="head">
      <img v-if="info?.coverUrl" :src="info.coverUrl" alt="" width="64" />
      <label class="grow">書名<input v-model="f.title" required :readonly="!!ownedTitle" /></label>
    </div>

    <template v-if="!ownedTitle">
      <fieldset>
        <legend>作者</legend>
        <div v-for="(a, i) in f.authors" :key="i" class="row">
          <input v-model="a.name" class="grow" :aria-label="`第 ${i + 1} 位作者`" />
          <select v-model="a.role" :aria-label="`第 ${i + 1} 位的職責`"><option v-for="r in roles.includes(a.role) ? roles : [a.role, ...roles]" :key="r">{{ r }}</option></select>
          <button type="button" class="quiet" :aria-label="`移除第 ${i + 1} 位`" @click="f.authors.splice(i, 1)">移除</button>
        </div>
        <button type="button" class="quiet" @click="f.authors.push({ name: '', role: '譯' })">新增作者或譯者</button>
      </fieldset>
      <label>出版社<input v-model="f.publisher" /></label>
      <div class="row">
        <label class="grow">系列<input v-model="f.series" list="series-names" /></label>
        <label class="short">集數<input v-model="f.seriesNo" type="number" inputmode="decimal" step="any" min="0" /></label>
      </div>
      <datalist id="series-names"><option v-for="s in seriesNames" :key="s" :value="s" /></datalist>
      <div class="row">
        <label class="grow">ISBN<input v-model="f.isbn" inputmode="numeric" :readonly="!!isbn" /></label>
        <label class="short wide">出版日<input v-model="f.pubDate" /></label>
      </div>
    </template>

    <div class="segment" role="radiogroup" aria-label="版本">
      <label><input v-model="f.kind" type="radio" value="paper" />紙本</label>
      <label><input v-model="f.kind" type="radio" value="ebook" />電子書</label>
    </div>
    <label v-if="f.kind === 'paper'">放在哪裡<input v-model="f.location" placeholder="書房 A 櫃第 3 層" /></label>
    <label v-else>平台<input v-model="f.platform" list="platforms" placeholder="Readmoo 讀墨" /></label>
    <datalist id="platforms"><option v-for="p in ['Readmoo 讀墨', 'Kobo', 'Kindle', 'Google Play 圖書', '博客來', '檔案']" :key="p" :value="p" /></datalist>

    <div v-if="!ownedTitle" class="segment three" role="radiogroup" aria-label="閱讀狀態">
      <label v-for="(label, s) in statusLabel" :key="s"><input v-model="f.status" type="radio" :value="s" />{{ label }}</label>
    </div>

    <p v-if="error" role="alert">{{ error }}</p>
    <p v-if="info" class="source">資料來源：{{ info.source }}</p>
    <div class="row actions">
      <button type="button" @click="emit('cancel')">略過</button>
      <button class="primary grow" :disabled="busy">{{ busy ? '儲存中…' : ownedTitle ? '加入這個版本' : '加入藏書' }}</button>
    </div>
  </form>
</template>
