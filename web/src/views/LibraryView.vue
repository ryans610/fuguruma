<script setup lang="ts">
import { onMounted, reactive, ref, watch } from 'vue'
import { api, groupLabel, messageOf, statusLabel, type Edition, type Named, type Status, type WorkRow } from '../api'
import PageHeader from '../components/PageHeader.vue'

const f = reactive({ q: '', status: '', person: '', publisher: '', group: '', series: '', kind: '' })
const options = reactive({ person: [] as Named[], publisher: [] as Named[], group: [] as Named[], series: [] as Named[] })
const works = ref<WorkRow[]>([])
const total = ref(0)
const busy = ref(true)
const error = ref('')
const showFilters = ref(false)
const open = ref('')
const linking = ref<WorkRow | null>(null)
let run = 0

async function load(more = false) {
  const mine = ++run
  busy.value = true
  error.value = ''
  try {
    const r = await api.books({ ...f, offset: more ? works.value.length : 0, limit: 50 })
    if (mine !== run) return   // 使用者又改了條件，丟掉舊結果
    works.value = more ? [...works.value, ...r.items] : r.items
    total.value = more ? r.total || total.value : r.total
  } catch (e) { if (mine === run) error.value = messageOf(e) } finally { if (mine === run) busy.value = false }
}
async function loadOptions() {
  const [a, p, s] = await Promise.all([api.authors(), api.publishers(), api.series()])
  Object.assign(options, { person: a.targets, publisher: p.targets, group: p.groups, series: s })
}
let timer = 0
watch(f, () => { clearTimeout(timer); timer = window.setTimeout(() => load(), 250) })
onMounted(() => { load(); loadOptions().catch(() => {}) })

const filterLabels = { person: '作者', publisher: '出版社', group: '集團', series: '系列' } as const
const active = () => [f.person, f.publisher, f.group, f.series, f.kind].filter(Boolean).length
const clear = () => Object.assign(f, { person: '', publisher: '', group: '', series: '', kind: '' })
/** 同一系列用同一個書背顏色 */
const spine = (w: WorkRow) => { let h = 0; for (const c of w.series ?? w.authors ?? w.title) h = (h * 31 + c.codePointAt(0)!) >>> 0; return `var(--spine-${(h % 6) + 1})` }
const place = (w: WorkRow) => [w.series && [w.series, w.seriesNo].filter((x) => x !== null).join(' '), w.editions[0]?.publisherCanonical ?? w.editions[0]?.publisher].filter(Boolean).join('・')
const kinds = (w: WorkRow) => (w.kinds ?? '').split(',').map((k) => (k === 'ebook' ? '電子' : k === 'paper' ? '紙本' : '')).filter(Boolean).join('・')
const copyText = (e: Edition) => e.copies.map((c) => [c.kind === 'ebook' ? '電子書' : '紙本', c.platform || c.location].filter(Boolean).join(' ')).join('、')

async function act(work: () => Promise<unknown>) { try { await work(); await load() } catch (e) { error.value = messageOf(e) } }
async function setStatus(w: WorkRow, s: Status) {
  const before = w.status
  w.status = s
  try { await api.setStatus(w.workId, s) } catch (e) { w.status = before; error.value = messageOf(e) }
}
function tap(w: WorkRow) {
  const from = linking.value
  if (!from) { open.value = open.value === w.workId ? '' : w.workId; return }
  if (from.workId === w.workId) return
  linking.value = null
  open.value = from.workId
  act(() => api.linkWorks([from.workId, w.workId]))
}
function remove(e: Edition) {
  if (confirm(`刪除「${e.title}」這個版本？這個動作無法復原。`)) act(() => api.deleteBook(e.id))
}
</script>

<template>
  <main :class="{ linking }">
    <PageHeader title="藏書"><span v-if="!busy || works.length">{{ total }} 本</span></PageHeader>
    <div class="row">
      <input v-model="f.q" class="grow" type="search" placeholder="書名、任何筆名、出版社、系列" aria-label="搜尋" />
      <button :aria-expanded="showFilters" @click="showFilters = !showFilters">篩選{{ active() ? `（${active()}）` : '' }}</button>
    </div>
    <div class="tabs" role="radiogroup" aria-label="閱讀狀態">
      <label v-for="[v, label] in [['', '全部'], ...Object.entries(statusLabel)]" :key="v"><input v-model="f.status" type="radio" class="sr" :value="v" />{{ label }}</label>
    </div>
    <section v-if="showFilters" class="filters">
      <label v-for="(label, key) in filterLabels" :key="key">{{ label }}
        <select v-model="f[key]"><option value="">全部</option><option v-for="o in options[key]" :key="o.id" :value="o.id">{{ o.name }}</option></select>
      </label>
      <label>版本<select v-model="f.kind"><option value="">全部</option><option value="paper">紙本</option><option value="ebook">電子書</option></select></label>
      <button class="quiet" @click="clear">清除篩選</button>
    </section>
    <p v-if="error" role="alert">{{ error }}</p>

    <ul class="shelf">
      <li v-for="w in works" :key="w.workId" :style="{ '--spine': spine(w) }">
        <button class="book" :aria-expanded="open === w.workId" :disabled="linking?.workId === w.workId" @click="tap(w)">
          <span class="title">{{ w.title }}</span>
          <span v-if="w.authors" class="sub">{{ w.authors }}</span>
          <span v-if="place(w)" class="sub">{{ place(w) }}</span>
          <span class="side"><span class="state" :class="w.status">{{ statusLabel[w.status] }}</span><span class="sub">{{ kinds(w) }}</span></span>
        </button>
        <div v-if="open === w.workId && !linking" class="detail">
          <div class="segment three" role="radiogroup" aria-label="閱讀狀態">
            <label v-for="(label, s) in statusLabel" :key="s"><input type="radio" :name="w.workId" :checked="w.status === s" @change="setStatus(w, s)" />{{ label }}</label>
          </div>
          <p v-if="w.finishedOn && w.status === 'finished'" class="sub">{{ w.finishedOn }} 讀完</p>
          <ul class="plain editions">
            <li v-for="e in w.editions" :key="e.id">
              <strong v-if="w.editions.length > 1">{{ e.title }}</strong>
              <span>{{ copyText(e) }}</span>
              <span class="sub">{{ [e.publisher, e.groupName && groupLabel(e.groupName), e.pubDate, e.isbn && `ISBN ${e.isbn}`].filter(Boolean).join('・') }}</span>
              <span class="row">
                <button v-if="w.editions.length > 1" class="quiet" @click="act(() => api.splitBook(e.id))">拆開</button>
                <button class="quiet danger" @click="remove(e)">刪除</button>
              </span>
            </li>
          </ul>
          <button @click="linking = w">和另一個版本連在一起</button>
        </div>
      </li>
    </ul>
    <p v-if="busy && !works.length" class="empty">載入中…</p>
    <p v-else-if="!works.length && !error" class="empty">
      <template v-if="f.q || f.status || active()">沒有符合的書。</template>
      <template v-else>還沒有書。<RouterLink to="/scan">掃第一本</RouterLink>，或<RouterLink to="/import">匯入讀墨書櫃</RouterLink>。</template>
    </p>
    <button v-if="works.length < total" class="more" :disabled="busy" @click="load(true)">再載入一些</button>
    <div v-if="linking" class="sheet row">
      <span class="grow">選出和「{{ linking.title }}」同一本的書，也可以先搜尋。</span>
      <button @click="linking = null">取消</button>
    </div>
  </main>
</template>
