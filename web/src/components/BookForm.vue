<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { api, cleanTag, messageOf, platforms, statusLabel, type BookInfo, type Credit, type Kind, type Share, type Status, type Suggestion } from '../api'
import { inGroup, sharing } from '../sharing'
import AliasEditor from './AliasEditor.vue'
import BookFields from './BookFields.vue'
import CoverInput from './CoverInput.vue'
import ShareSelect from './ShareSelect.vue'
import TagEditor from './TagEditor.vue'

const props = defineProps<{ isbn: string; info: BookInfo | null; ownedKinds: Kind[]; ownedTitle?: string; peers?: string[] }>()
const emit = defineEmits<{ saved: [title: string, workId: string, similar: Suggestion[], warning: string]; cancel: [] }>()

// 記住上次的位置與平台，連續掃同一櫃的書時不用重填
const memory = (() => { try { return JSON.parse(localStorage.getItem('last-copy') ?? '{}') } catch { return {} } })()
const f = ref({
  isbn: props.isbn,
  title: props.info?.title ?? props.ownedTitle ?? '',
  authors: props.info?.authors.length ? props.info.authors.map((a) => ({ ...a })) : [{ name: '', role: '著' }],
  publisher: props.info?.publisher ?? '',
  series: '', seriesNo: '' as string | number,
  pubDate: props.info?.pubDate ?? '',
  kind: (props.ownedKinds.includes('paper') || props.info?.ebook ? 'ebook' : memory.kind ?? 'paper') as Kind,
  platform: memory.platform ?? '', location: memory.location ?? '', copyNote: '',
  status: 'unread' as Status, share: 'default' as Share,
})
const tags = ref<string[]>([])
const aliases = ref<string[]>(props.info?.originalTitle ? [props.info.originalTitle] : [])
const aliasText = ref('')
/** 還沒存，所以直接在表單上交換 */
function swap(alias: string) {
  const old = f.value.title.trim()
  aliases.value = [...new Set(aliases.value.map((a) => (a === alias ? old : a)))].filter(Boolean)
  f.value.title = alias
}
/** 自己選的封面，書存好後才上傳 */
const cover = ref<Blob | null>(null)
const preview = computed<string | null | undefined>((old) => { if (old?.startsWith('blob:')) URL.revokeObjectURL(old); return cover.value ? URL.createObjectURL(cover.value) : props.info?.coverUrl })
onBeforeUnmount(() => { cover.value = null; void preview.value })
const tagText = ref('')

/** 查不到譯者時，填了系列就照自己的上一集帶入。改過或移除過就不再動它 */
const filled = ref<{ credits: Credit[]; names: string[]; from: string } | null>(null)
let asked = 0, timer = 0, declined = false
watch(() => [f.value.series.trim(), f.value.seriesNo] as const, ([series, no]) => {
  clearTimeout(timer)
  const turn = ++asked
  timer = window.setTimeout(async () => {
    const found = series ? await api.seriesTranslators(series, no).catch(() => null) : null
    if (turn !== asked || declined) return
    const authors = f.value.authors, old = filled.value
    if (old && !untouched()) { declined = true; filled.value = null; return }
    f.value.authors = authors.filter((a) => !old?.credits.includes(a))
    filled.value = null
    // 有空白的譯者列就是正要打字，不能搶走那一列
    if (!found?.names.length || f.value.authors.some((a) => a.role === '譯')) return
    f.value.authors = [...f.value.authors, ...found.names.map((name) => ({ name, role: '譯' }))]
    filled.value = { credits: f.value.authors.slice(-found.names.length), names: found.names, from: found.no === null ? `《${found.title}》` : `第 ${found.no} 集` }
  }, 300)
})
const untouched = () => !!filled.value?.credits.every((c, i) => f.value.authors.includes(c) && c.role === '譯' && c.name === filled.value!.names[i])
onBeforeUnmount(() => clearTimeout(timer))
const busy = ref(false)
const error = ref('')

async function save() {
  const b = f.value
  busy.value = true
  error.value = ''
  try {
    const no = b.seriesNo === '' ? null : Number(b.seriesNo)
    const r = await api.addBook({ ...b, tags: [...new Set([...tags.value, cleanTag(tagText.value)])].filter(Boolean), aliases: [...aliases.value, aliasText.value], authors: b.authors.filter((a) => a.name.trim()), seriesNo: no, coverUrl: props.info?.coverUrl ?? null,
      platform: b.kind === 'ebook' ? b.platform : '', location: b.kind === 'paper' ? b.location : '' })
    try { localStorage.setItem('last-copy', JSON.stringify({ kind: b.kind, platform: b.platform, location: b.location })) } catch { /* 無痕模式 */ }
    // 書已經存好了，封面失敗不能讓人再按一次儲存
    const warning = cover.value ? await api.uploadCover(props.ownedTitle ? `copies/${r.copyId}` : `books/${r.id}`, cover.value).then(() => '', (e) => `書已加入，但封面沒有上傳：${messageOf(e)}。可以在詳細資料再試一次。`) : ''
    emit('saved', b.title, r.workId, r.similar, warning)
  } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
</script>

<template>
  <form class="card" @submit.prevent="save">
    <p v-if="ownedTitle" class="notice">你已經有這本的{{ ownedKinds.map((k) => (k === 'paper' ? '紙本' : '電子書')).join('和') }}。儲存會再加一個版本。</p>
    <p v-else-if="isbn && !info" class="notice">各個來源都查不到這本書，請自己填寫。</p>
    <p v-if="peers?.length" class="notice">{{ peers.join('、') }}也有這本。</p>
    <div class="head">
      <img v-if="preview" :src="preview" alt="" width="64" />
      <label class="grow">書名<input v-model="f.title" required :readonly="!!ownedTitle" /></label>
    </div>

    <div class="row wrap">
      <CoverInput :label="ownedTitle ? '上傳這本的封面' : preview ? '換封面' : '上傳封面'" :disabled="busy" @pick="cover = $event; error = ''" @error="error = $event" />
      <button v-if="cover" type="button" class="quiet" :disabled="busy" @click="cover = null">不用這張</button>
      <span v-if="ownedTitle" class="hint">外觀和原本那本不同時才需要，例如紀念版。</span>
    </div>
    <AliasEditor v-if="!ownedTitle" v-model:text="aliasText" :aliases="aliases" :busy="busy" @change="aliases = $event" @swap="swap" />
    <BookFields v-if="!ownedTitle" v-model="f" :isbn-locked="!!isbn" :hints="info?.series" />
    <p v-if="filled && untouched()" class="hint" role="status">譯者{{ filled.names.join('、') }}是照你的{{ filled.from }}帶入的，不對可以直接改或移除。</p>

    <div class="segment" role="radiogroup" aria-label="版本">
      <label><input v-model="f.kind" type="radio" value="paper" />紙本</label>
      <label><input v-model="f.kind" type="radio" value="ebook" />電子書</label>
    </div>
    <label v-if="f.kind === 'paper'">放在哪裡<input v-model="f.location" placeholder="書房 A 櫃第 3 層" /></label>
    <label v-else>平台<input v-model="f.platform" list="platforms" placeholder="Readmoo 讀墨" /></label>
    <label>這本的說明<input v-model="f.copyNote" placeholder="錯印版、簽名書" /></label>
    <div v-if="info?.binding && f.copyNote !== info.binding" class="hints" role="group" aria-label="這個 ISBN 的裝訂">
      <span class="hint">這個 ISBN 登記的裝訂，點一下填入</span><button type="button" @click="f.copyNote = info.binding">{{ info.binding }}</button>
    </div>
    <datalist id="platforms"><option v-for="p in platforms" :key="p" :value="p" /></datalist>

    <div v-if="!ownedTitle" class="segment three" role="radiogroup" aria-label="閱讀狀態">
      <label v-for="(label, s) in statusLabel" :key="s"><input v-model="f.status" type="radio" :value="s" />{{ label }}</label>
    </div>

    <TagEditor v-if="!ownedTitle" v-model:text="tagText" :tags="tags" :hint="info?.category" :busy="busy" @change="tags = $event" />
    <div v-if="info?.restricted && !ownedTitle" class="notice suggest"><span>這本是限制級。{{ inGroup && f.share !== 'closed' ? '要不要設為不開放，由你決定。' : '' }}</span>
      <button v-if="inGroup && f.share !== 'closed'" type="button" @click="f.share = 'closed'">不開放給群組</button></div>
    <ShareSelect v-if="inGroup && !ownedTitle" v-model="f.share" :hint="`沒有設定時，照系列、作者或出版社的設定，再來是你的預設（${sharing.shared ? '開放' : '不開放'}）。`" />

    <p v-if="error" role="alert">{{ error }}</p>
    <p v-if="info" class="source">資料來源：{{ info.source }}</p>
    <div class="row actions">
      <button type="button" @click="emit('cancel')">略過</button>
      <button class="primary grow" :disabled="busy" :aria-busy="busy">{{ busy ? '儲存中…' : ownedTitle ? '加入這個版本' : '加入藏書' }}</button>
    </div>
  </form>
</template>
