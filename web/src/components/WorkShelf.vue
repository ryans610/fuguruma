<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, groupLabel, messageOf, statusLabel, type Edition, type Status, type WorkRow } from '../api'
import { size } from '../layout'
import { spine } from '../theme'

defineProps<{ works: WorkRow[] }>()
type Linking = Pick<WorkRow, 'workId' | 'title'>
/** 正在找另一個版本的書。可以跨清單連結，所以由上層保管 */
const linking = defineModel<Linking | null>('linking', { required: true })
const emit = defineEmits<{ changed: []; error: [message: string] }>()
const open = ref('')
const route = useRoute()
const router = useRouter()

const place = (w: WorkRow) => [w.series && [w.series, w.seriesNo].filter((x) => x !== null).join(' '), w.editions[0]?.publisherCanonical ?? w.editions[0]?.publisher].filter(Boolean).join('・')
const kinds = (w: WorkRow) => (w.kinds ?? '').split(',').map((k) => (k === 'ebook' ? '電子' : k === 'paper' ? '紙本' : '')).filter(Boolean).join('・')
const copyText = (e: Edition) => e.copies.map((c) => [c.kind === 'ebook' ? '電子書' : '紙本', c.platform || c.location].filter(Boolean).join(' ')).join('、')

async function act(work: () => Promise<unknown>) { try { await work(); emit('changed') } catch (e) { emit('error', messageOf(e)) } }
async function setStatus(w: WorkRow, s: Status) {
  const before = w.status
  w.status = s
  try { await api.setStatus(w.workId, s) } catch (e) { w.status = before; emit('error', messageOf(e)) }
}
function tap(w: WorkRow) {
  const from = linking.value
  if (!from) {
    if (size.value !== 'narrow') return detail(w.workId)   // 有空間就直接開詳細資料，不在清單裡展開
    open.value = open.value === w.workId ? '' : w.workId
    return
  }
  if (from.workId === w.workId) return
  linking.value = null
  open.value = from.workId
  act(async () => {
    await api.linkWorks([from.workId, w.workId])
    // 連在一起後只留下其中一個，要看還在的那個
    if (size.value !== 'narrow') detail(await api.work(from.workId).then(() => from.workId, () => w.workId))
  })
}
/** 已經開著一本時換書不留紀錄，按一次上一頁就回到清單 */
const detail = (book: string) => router[route.query.book ? 'replace' : 'push']({ query: { ...route.query, book } })
</script>

<template>
  <ul class="shelf">
    <li v-for="w in works" :key="w.workId" :style="{ '--spine': spine(w.series ?? w.authors ?? w.title) }">
      <button class="book" :aria-expanded="size === 'narrow' ? open === w.workId : undefined" :aria-current="size !== 'narrow' && route.query.book === w.workId ? 'true' : undefined" :disabled="linking?.workId === w.workId" @click="tap(w)">
        <span class="title">{{ w.title }}</span>
        <span v-if="w.authors" class="sub">{{ w.authors }}</span>
        <span v-if="place(w)" class="sub">{{ place(w) }}</span>
        <span v-if="w.tags.length" class="sub">{{ w.tags.map((t) => `#${t}`).join(' ') }}</span>
        <span class="side"><span class="state" :class="w.status">{{ statusLabel[w.status] }}</span><span class="sub">{{ kinds(w) }}</span></span>
      </button>
      <div v-if="size === 'narrow' && open === w.workId && !linking" class="detail">
        <div class="segment three" role="radiogroup" aria-label="閱讀狀態">
          <label v-for="(label, s) in statusLabel" :key="s"><input type="radio" :name="w.workId" :checked="w.status === s" @change="setStatus(w, s)" />{{ label }}</label>
        </div>
        <p v-if="w.finishedOn && w.status === 'finished'" class="sub">{{ w.finishedOn }} 讀完</p>
        <ul class="plain editions">
          <li v-for="e in w.editions" :key="e.id">
            <strong v-if="w.editions.length > 1">{{ e.title }}</strong>
            <span>{{ copyText(e) }}</span>
            <span class="sub">{{ [e.publisher, e.groupName && groupLabel(e.groupName), e.pubDate, e.isbn && `ISBN ${e.isbn}`].filter(Boolean).join('・') }}</span>
            <button v-if="w.editions.length > 1" class="quiet" @click="act(() => api.splitBook(e.id))">拆開</button>
          </li>
        </ul>
        <div class="row wrap">
          <button @click="detail(w.workId)">詳細資料</button>
          <button @click="linking = w">和另一個版本連在一起</button>
        </div>
      </div>
    </li>
  </ul>
</template>
