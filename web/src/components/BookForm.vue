<script setup lang="ts">
import { ref } from 'vue'
import { api, cleanTag, messageOf, platforms, statusLabel, type BookInfo, type Kind, type Status, type Suggestion } from '../api'
import BookFields from './BookFields.vue'
import TagEditor from './TagEditor.vue'

const props = defineProps<{ isbn: string; info: BookInfo | null; ownedKinds: Kind[]; ownedTitle?: string }>()
const emit = defineEmits<{ saved: [title: string, workId: string, similar: Suggestion[]]; cancel: [] }>()

// 記住上次的位置與平台，連續掃同一櫃的書時不用重填
const memory = (() => { try { return JSON.parse(localStorage.getItem('last-copy') ?? '{}') } catch { return {} } })()
const f = ref({
  isbn: props.isbn,
  title: props.info?.title ?? props.ownedTitle ?? '',
  authors: props.info?.authors.length ? props.info.authors.map((a) => ({ ...a })) : [{ name: '', role: '著' }],
  publisher: props.info?.publisher ?? '',
  series: '', seriesNo: '' as string | number,
  pubDate: props.info?.pubDate ?? '',
  kind: (props.ownedKinds.includes('paper') ? 'ebook' : memory.kind ?? 'paper') as Kind,
  platform: memory.platform ?? '', location: memory.location ?? '', copyNote: '',
  status: 'unread' as Status,
})
const tags = ref<string[]>([])
const tagText = ref('')
const busy = ref(false)
const error = ref('')

async function save() {
  const b = f.value
  busy.value = true
  error.value = ''
  try {
    const no = b.seriesNo === '' ? null : Number(b.seriesNo)
    const r = await api.addBook({ ...b, tags: [...new Set([...tags.value, cleanTag(tagText.value)])].filter(Boolean), authors: b.authors.filter((a) => a.name.trim()), seriesNo: no, coverUrl: props.info?.coverUrl ?? null,
      platform: b.kind === 'ebook' ? b.platform : '', location: b.kind === 'paper' ? b.location : '' })
    try { localStorage.setItem('last-copy', JSON.stringify({ kind: b.kind, platform: b.platform, location: b.location })) } catch { /* 無痕模式 */ }
    emit('saved', b.title, r.workId, r.similar)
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

    <BookFields v-if="!ownedTitle" v-model="f" :isbn-locked="!!isbn" :hints="info?.series" />

    <div class="segment" role="radiogroup" aria-label="版本">
      <label><input v-model="f.kind" type="radio" value="paper" />紙本</label>
      <label><input v-model="f.kind" type="radio" value="ebook" />電子書</label>
    </div>
    <label v-if="f.kind === 'paper'">放在哪裡<input v-model="f.location" placeholder="書房 A 櫃第 3 層" /></label>
    <label v-else>平台<input v-model="f.platform" list="platforms" placeholder="Readmoo 讀墨" /></label>
    <label>這本的說明<input v-model="f.copyNote" placeholder="錯印版、簽名書" /></label>
    <datalist id="platforms"><option v-for="p in platforms" :key="p" :value="p" /></datalist>

    <div v-if="!ownedTitle" class="segment three" role="radiogroup" aria-label="閱讀狀態">
      <label v-for="(label, s) in statusLabel" :key="s"><input v-model="f.status" type="radio" :value="s" />{{ label }}</label>
    </div>

    <TagEditor v-if="!ownedTitle" v-model:text="tagText" :tags="tags" :busy="busy" @change="tags = $event" />

    <p v-if="error" role="alert">{{ error }}</p>
    <p v-if="info" class="source">資料來源：{{ info.source }}</p>
    <div class="row actions">
      <button type="button" @click="emit('cancel')">略過</button>
      <button class="primary grow" :disabled="busy" :aria-busy="busy">{{ busy ? '儲存中…' : ownedTitle ? '加入這個版本' : '加入藏書' }}</button>
    </div>
  </form>
</template>
