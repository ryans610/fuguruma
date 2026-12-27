<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, messageOf, statusLabel, type Named, type SeriesRow, type WorkRow } from '../api'
import DockHint from '../components/DockHint.vue'
import LookButton from '../components/LookButton.vue'
import PageHeader from '../components/PageHeader.vue'
import SearchBox from '../components/SearchBox.vue'
import SeriesBrowser from '../components/SeriesBrowser.vue'
import SeriesShelf from '../components/SeriesShelf.vue'
import WorkDetail from '../components/WorkDetail.vue'
import WorkShelf from '../components/WorkShelf.vue'
import { useFloating } from '../floating'
import { covers, desk, setCovers, size } from '../layout'
import { noQuery } from '../organize'
import { labels } from '../seriesTree'
import { inGroup, sharing } from '../sharing'

const route = useRoute()
const router = useRouter()
const bySeries = computed(() => route.query.view === 'series')
const seriesQ = ref('')
const revision = ref(0)
const text = (v: unknown) => (typeof v === 'string' ? v : '')

const f = reactive({ q: text(route.query.q), status: '', person: '', publisher: '', group: '', series: '', tag: '', kind: '', owner: '', share: '' })
const options = reactive({ person: [] as Named[], publisher: [] as Named[], group: [] as Named[], series: [] as SeriesRow[], tag: [] as Named[] })
const optionsLoaded = ref(false)
const works = ref<WorkRow[]>([])
/** 誰的書。沒有選時平常只列自己的，搜尋時也找群組的。挑開放或不開放是在看自己的設定，不加群組的 */
const owner = computed(() => (!inGroup.value || f.owner === 'mine' ? '' : f.owner || (f.q.trim() && !f.share ? 'all' : '')))
const total = ref(0)
const busy = ref(true)
const error = ref('')
const showFilters = ref(false)
const linking = ref<Pick<WorkRow, 'workId' | 'title'> | null>(null)
let run = 0

/** more：接著載入下一頁。keep：資料有變動時重新載入，本數維持和畫面上一樣多，捲動位置才不會跑掉 */
async function load(more = false, keep = false) {
  const mine = ++run
  busy.value = true
  error.value = ''
  try {
    const want = keep ? Math.max(50, works.value.length) : 50
    const all: WorkRow[] = more ? [...works.value] : []
    const goal = all.length + want
    for (;;) {   // API 一次最多給 200 本
      const r = await api.books({ ...f, owner: owner.value, offset: all.length, limit: Math.min(200, goal - all.length) })
      if (mine !== run) return   // 使用者又改了條件，丟掉舊結果
      all.push(...r.items)
      total.value = r.items.length ? r.total : all.length
      if (!r.items.length || all.length >= Math.min(goal, r.total)) break
    }
    works.value = all
  } catch (e) { if (mine === run) error.value = messageOf(e) } finally { if (mine === run) busy.value = false }
}
async function loadOptions() {
  const [a, p, s, t] = await Promise.all([api.authors(), api.publishers(), api.series(), api.tags().catch(() => [])])
  Object.assign(options, { person: a.targets, publisher: p.targets, group: p.groups, series: s.filter((x) => x.count), tag: t.map((x) => ({ id: x.name, name: x.name })) })
  optionsLoaded.value = true
}
watch(inGroup, () => { if (owner.value) load() })   // 帶著搜尋文字打開時，第一次搜尋可能比群組早
let timer = 0
let synced = f.q   // 已經寫進網址的搜尋文字
watch(f, () => {
  clearTimeout(timer)
  timer = window.setTimeout(() => {
    if (f.q !== synced) { synced = f.q; router.replace({ query: { ...route.query, q: f.q || undefined } }) }
    load().then(home)   // 換了條件就從頭看
  }, 250)
})
onBeforeUnmount(() => clearTimeout(timer))   // 離開後不能再改網址

// 手機往回捲一小段，搜尋和篩選就浮出來
const tools = ref<HTMLElement>()
const { floating, height, scroll, home } = useFloating(tools, () => { showFilters.value = false })
/** 捲到一半切換時，停在原本看到的那本 */
async function toggleLook() {
  const edge = tools.value!.getBoundingClientRect().bottom
  const first = floating.value ? [...document.querySelectorAll('.library .work')].find((b) => b.getBoundingClientRect().bottom > edge + 1) : undefined
  setCovers(!covers.value)
  if (!first) return
  await nextTick()
  scroll(first.getBoundingClientRect().top - edge)
}

// 捲到最下面就接著載入。每次載入完重新觀察，清單還不夠長時才會再載入。失敗時停下來，留著按鈕重試
const moreButton = ref<HTMLElement>()
let bottom: IntersectionObserver | undefined
watch([moreButton, busy, size], () => {
  bottom?.disconnect()
  if (!moreButton.value || busy.value || error.value) return
  // 最寬時是清單自己捲動，要指定它才能提早載入
  bottom = new IntersectionObserver((seen) => { if (seen.at(-1)!.isIntersecting && !busy.value) load(true) }, { root: size.value === 'wide' ? document.querySelector('.library') : null, rootMargin: '0px 0px 400px' })
  bottom.observe(moreButton.value)
}, { flush: 'post' })
onBeforeUnmount(() => bottom?.disconnect())
// 上一頁、下一頁或點「藏書」時，搜尋文字跟著網址走
watch(() => text(route.query.q), (q) => { if (q !== synced) f.q = synced = q })
watch(bySeries, () => { error.value = '' })
const view = (series: boolean) => router.replace({ query: { ...route.query, view: series ? 'series' : undefined } })
onMounted(() => { load(); loadOptions().catch((e) => { if (bySeries.value) error.value = messageOf(e) }) })
// 平常只列最上層，搜尋時每一層都找
const seriesShown = computed(() => { const q = seriesQ.value.trim().toLowerCase(); return options.series.filter((s) => (q ? [s.name, ...s.aliases].some((n) => n.toLowerCase().includes(q)) : !s.parentId)) })
const seriesLabel = computed(() => labels(options.series))

const filterLabels = { person: '作者', publisher: '出版社', group: '集團', series: '系列', tag: '標籤' } as const
const active = () => [f.person, f.publisher, f.group, f.series, f.tag, f.kind, f.owner, f.share].filter(Boolean).length
const clear = () => Object.assign(f, { person: '', publisher: '', group: '', series: '', tag: '', kind: '', owner: '', share: '' })
function changed() { revision.value++; load(false, true); loadOptions().catch(() => {}) }

// 詳細資料蓋在藏書上面，返回時清單還在原來的位置
const detail = computed(() => text(route.query.book))
function closeDetail() {
  // 右欄開著時可能已經改過檢視方式或搜尋，回上一頁會把那些也復原
  if (size.value !== 'wide' && router.options.history.state.back) router.back()
  else router.replace({ query: { ...route.query, ...noQuery, book: undefined } })
}
/** 方向鍵換書。一列有好幾本時（封面牆、2K 的清單）左右換一本，上下跳一整列 */
function arrows(e: KeyboardEvent) {
  const at = e.target as Element
  if (!['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(e.key) || size.value !== 'wide' || linking.value || e.repeat || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return
  if (document.querySelector('dialog:modal') || at.matches('input, select, textarea') || at.closest('.page')) return
  const books = [...document.querySelectorAll<HTMLElement>('.library .work')]
  const now = books.findIndex((b) => b.getAttribute('aria-current') === 'true' || b === at)
  if (now < 0) return   // 沒有選書時，方向鍵照常捲動
  const across = e.key === 'ArrowLeft' || e.key === 'ArrowRight'
  const list = getComputedStyle(books[now]!.closest('ul')!), columns = list.display === 'grid' ? list.gridTemplateColumns.split(' ').length : 1
  if (across && columns === 1) return
  e.preventDefault()
  const step = across ? 1 : columns
  const next = books[now + (e.key === 'ArrowUp' || e.key === 'ArrowLeft' ? -step : step)]
  if (!next) return
  next.focus()
  next.click()
}
onMounted(() => addEventListener('keydown', arrows))
onBeforeUnmount(() => removeEventListener('keydown', arrows))
function link(w: { workId: string; title: string }) { linking.value = w; closeDetail() }
function search(q: string) {
  const who = f.owner   // 看某個成員的書時，繼續找同一個人的
  clear()
  f.owner = who
  f.status = ''
  f.q = synced = q
  router.push({ path: '/', query: { q, book: size.value === 'wide' ? detail.value : undefined } })
  scrollTo(0, 0)
  document.querySelector('.library')?.scrollTo(0, 0)   // 最寬時是清單自己捲動
}
</script>

<template>
  <main class="library split" :class="{ linking }">
    <PageHeader title="藏書">
      <span v-if="bySeries && optionsLoaded">{{ seriesShown.length }} 個系列</span>
      <span v-else-if="!bySeries && (!busy || works.length)">{{ total }} 本</span>
      <LookButton v-if="size !== 'narrow'" @click="toggleLook" />
    </PageHeader>
    <div class="segment" role="radiogroup" aria-label="檢視方式">
      <label><input type="radio" name="view" :checked="!bySeries" @change="view(false)" />書</label>
      <label><input type="radio" name="view" :checked="bySeries" @change="view(true)" />系列</label>
    </div>
    <p v-if="error" role="alert">{{ error }}</p>
    <div ref="tools" class="tools" :class="{ floating }" :style="{ '--h': `${height}px` }">
      <div v-if="bySeries" class="row">
        <SearchBox v-model="seriesQ" class="grow" label="搜尋系列" placeholder="系列名稱" />
        <LookButton v-if="size === 'narrow'" @click="toggleLook" />
      </div>
      <template v-else>
        <div class="row">
          <SearchBox v-model="f.q" class="grow" label="搜尋" placeholder="書名、筆名、出版社、系列、標籤" />
          <button v-if="size !== 'wide'" :aria-expanded="showFilters" @click="showFilters = !showFilters">篩選{{ active() ? `（${active()}）` : '' }}</button>
          <LookButton v-if="size === 'narrow'" @click="toggleLook" />
        </div>
        <div class="tabs" role="radiogroup" aria-label="閱讀狀態">
          <label v-for="[v, label] in [['', '全部'], ...Object.entries(statusLabel)]" :key="v"><input v-model="f.status" type="radio" class="sr" :value="v" />{{ label }}</label>
        </div>
        <section v-if="showFilters || size === 'wide'" class="filters" :class="{ group: inGroup }">
          <label v-if="inGroup">誰的書
            <select v-model="f.owner"><option value="">我的（搜尋時加上群組）</option><option value="mine">只有我的</option><option value="all">我的和群組的</option><option v-for="p in sharing.peers" :key="p.id" :value="p.id">{{ p.name }}</option></select>
          </label>
          <label v-for="(label, key) in filterLabels" :key="key">{{ label }}
            <select v-model="f[key]"><option value="">全部</option><option v-if="key === 'series'" value="none">沒有系列</option><option v-for="o in options[key]" :key="o.id" :value="o.id">{{ key === 'series' ? seriesLabel(o as SeriesRow) : o.name }}</option></select>
          </label>
          <label>版本<select v-model="f.kind"><option value="">全部</option><option value="paper">紙本</option><option value="ebook">電子書</option></select></label>
          <label v-if="inGroup">開放<select v-model="f.share"><option value="">全部</option><option value="open">開放</option><option value="closed">不開放</option></select></label>
          <button v-if="active()" class="quiet" @click="clear">清除篩選</button>
        </section>
      </template>
    </div>
    <template v-if="bySeries">
      <SeriesBrowser v-if="size === 'wide'" v-model:linking="linking" :series="seriesShown" :all="options.series" :searching="!!seriesQ.trim()" :revision="revision" @changed="changed" @error="error = $event" />
      <SeriesShelf v-else v-model:linking="linking" :series="seriesShown" :all="options.series" :revision="revision" @changed="changed" @error="error = $event" />
      <p v-if="!optionsLoaded && !error" class="empty loading">載入中…</p>
      <p v-else-if="optionsLoaded && !seriesShown.length" class="empty">{{ seriesQ ? '沒有符合的系列。' : '還沒有任何系列。' }}</p>
    </template>
    <template v-else>
      <WorkShelf v-model:linking="linking" :works="works" @changed="changed" @error="error = $event" />
      <p v-if="busy && !works.length" class="empty loading">載入中…</p>
      <p v-else-if="!works.length && !error" class="empty">
        <template v-if="f.q || f.status || active()">沒有符合的書。</template>
        <template v-else>還沒有書。<RouterLink to="/scan">掃第一本</RouterLink>，或<RouterLink to="/import">匯入讀墨書櫃</RouterLink>。</template>
      </p>
      <button v-if="works.length < total" ref="moreButton" class="more" :disabled="busy" :aria-busy="busy" @click="load(true)">{{ busy ? '載入中…' : '再載入一些' }}</button>
    </template>
    <div v-if="linking" class="sheet row">
      <span class="grow">選出和「{{ linking.title }}」同一本的書，也可以先搜尋。</span>
      <button @click="linking = null">取消</button>
    </div>
    <WorkDetail v-if="detail" :id="detail" :key="detail" @close="closeDetail" @changed="changed" @search="search" @link="link" />
    <DockHint v-else>
      <p>{{ linking ? '點清單上的另一個版本。' : '點一本書，這裡會顯示詳細資料。' }}</p>
      <p v-if="desk && !linking" class="keys"><kbd>/</kbd> 搜尋　<kbd>↑</kbd> <kbd>↓</kbd> 換書　<kbd>Esc</kbd> 關閉</p>
    </DockHint>
  </main>
</template>
