<script setup lang="ts">
import { computed, reactive, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, groupLabel, messageOf, statusLabel, type Edition, type Status, type WorkRow } from '../api'
import { covers, size } from '../layout'
import { spine } from '../theme'

defineProps<{ works: WorkRow[] }>()
type Linking = Pick<WorkRow, 'workId' | 'title'>
/** 正在找另一個版本的書。可以跨清單連結，所以由上層保管 */
const linking = defineModel<Linking | null>('linking', { required: true })
const emit = defineEmits<{ changed: []; error: [message: string] }>()
const open = ref('')
/** 只有手機的清單在原地展開，其他情況直接開詳細資料 */
const inline = computed(() => size.value === 'narrow' && !covers.value)
const broken = reactive(new Set<string>())   // 載入失敗的封面
const route = useRoute()
const router = useRouter()

const place = (w: WorkRow) => [w.series && [w.series, w.seriesNo].filter((x) => x !== null).join(' '), w.editions[0]?.publisherCanonical ?? w.editions[0]?.publisher].filter(Boolean).join('・')
const kinds = (w: WorkRow) => (w.kinds ?? '').split(',').map((k) => (k === 'ebook' ? '電子' : k === 'paper' ? '紙本' : '')).filter(Boolean).join('・')
const copyText = (e: Edition) => e.copies.map((c) => [c.kind === 'ebook' ? '電子書' : '紙本', c.platform || c.location, c.note && `（${c.note}）`].filter(Boolean).join(' ')).join('、')

async function act(work: () => Promise<unknown>) { try { await work(); emit('changed') } catch (e) { emit('error', messageOf(e)) } }
async function setStatus(w: WorkRow, s: Status) {
  const before = w.status
  w.status = s
  try { await api.setStatus(w.workId, s) } catch (e) { w.status = before; emit('error', messageOf(e)) }
}
function tap(w: WorkRow) {
  const from = linking.value
  if (!from) {
    if (!inline.value) return detail(w.workId)
    open.value = open.value === w.workId ? '' : w.workId
    return
  }
  if (from.workId === w.workId) return
  linking.value = null
  open.value = from.workId
  act(async () => {
    await api.linkWorks([from.workId, w.workId])
    // 連在一起後只留下其中一個，要看還在的那個
    if (!inline.value) detail(await api.work(from.workId).then(() => from.workId, () => w.workId))
  })
}
/** 已經開著一本時換書不留紀錄，按一次上一頁就回到清單 */
const detail = (book: string) => router[route.query.book ? 'replace' : 'push']({ query: { ...route.query, book } })
</script>

<template>
  <ul class="shelf" :class="{ covers }">
    <li v-for="w in works" :key="w.workId" :style="{ '--spine': spine(w.series ?? w.authors ?? w.title) }">
      <button class="book work" :aria-expanded="inline ? open === w.workId : undefined" :aria-current="!inline && route.query.book === w.workId ? 'true' : undefined" :disabled="!!linking && (linking.workId === w.workId || !!w.owner)" @click="tap(w)">
        <template v-if="covers">
          <img v-if="w.coverUrl && !broken.has(w.coverUrl)" class="art" :src="w.coverUrl" alt="" loading="lazy" decoding="async" referrerpolicy="no-referrer" @error="broken.add(w.coverUrl)" />
          <span v-else class="art plain-art" aria-hidden="true">{{ w.title }}</span>
        </template>
        <span class="title">{{ w.title }}</span>
        <span v-if="w.authors" class="sub">{{ w.authors }}</span>
        <span v-if="place(w)" class="sub">{{ place(w) }}</span>
        <span v-if="w.tags.length" class="sub">{{ w.tags.map((t) => `#${t}`).join(' ') }}</span>
        <span class="side"><span v-if="w.owner" class="owner">{{ w.owner.name }}</span><span class="state" :class="w.status">{{ statusLabel[w.status] }}</span><span class="sub">{{ kinds(w) }}</span></span>
      </button>
      <div v-if="inline && open === w.workId && !linking" class="detail">
        <p v-if="w.owner" class="sub">{{ w.owner.name }}的書，只能看。</p>
        <div v-else class="segment three" role="radiogroup" aria-label="閱讀狀態">
          <label v-for="(label, s) in statusLabel" :key="s"><input type="radio" :name="w.workId" :checked="w.status === s" @change="setStatus(w, s)" />{{ label }}</label>
        </div>
        <p v-if="w.finishedOn && w.status === 'finished'" class="sub">{{ w.finishedOn }} 讀完</p>
        <ul class="plain editions">
          <li v-for="e in w.editions" :key="e.id">
            <strong v-if="w.editions.length > 1">{{ e.title }}</strong>
            <span>{{ copyText(e) }}</span>
            <span class="sub">{{ [e.publisher, e.groupName && groupLabel(e.groupName), e.pubDate, e.isbn && `ISBN ${e.isbn}`].filter(Boolean).join('・') }}</span>
            <button v-if="w.editions.length > 1 && !w.owner" class="quiet" @click="act(() => api.splitBook(e.id))">拆開</button>
          </li>
        </ul>
        <div class="row wrap">
          <button @click="detail(w.workId)">詳細資料</button>
          <button v-if="!w.owner" @click="linking = w">和另一個版本連在一起</button>
        </div>
      </div>
    </li>
  </ul>
</template>
