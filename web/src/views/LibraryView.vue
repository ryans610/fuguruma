<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, messageOf, statusLabel, type Named, type SeriesRow, type WorkRow } from '../api'
import PageHeader from '../components/PageHeader.vue'
import SeriesShelf from '../components/SeriesShelf.vue'
import WorkShelf from '../components/WorkShelf.vue'

const route = useRoute()
const router = useRouter()
const bySeries = computed(() => route.query.view === 'series')
const seriesQ = ref('')

const f = reactive({ q: '', status: '', person: '', publisher: '', group: '', series: '', kind: '' })
const options = reactive({ person: [] as Named[], publisher: [] as Named[], group: [] as Named[], series: [] as SeriesRow[] })
const optionsLoaded = ref(false)
const works = ref<WorkRow[]>([])
const total = ref(0)
const busy = ref(true)
const error = ref('')
const showFilters = ref(false)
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
  Object.assign(options, { person: a.targets, publisher: p.targets, group: p.groups, series: s.filter((x) => x.count) })
  optionsLoaded.value = true
}
let timer = 0
watch(f, () => { clearTimeout(timer); timer = window.setTimeout(() => load(), 250) })
watch(bySeries, (on) => { error.value = ''; if (!on) load() })   // 在系列裡改過的狀態要反映回來
onMounted(() => { load(); loadOptions().catch((e) => { if (bySeries.value) error.value = messageOf(e) }) })
const seriesShown = computed(() => { const q = seriesQ.value.trim().toLowerCase(); return options.series.filter((s) => s.name.toLowerCase().includes(q)) })

const filterLabels = { person: '作者', publisher: '出版社', group: '集團', series: '系列' } as const
const active = () => [f.person, f.publisher, f.group, f.series, f.kind].filter(Boolean).length
const clear = () => Object.assign(f, { person: '', publisher: '', group: '', series: '', kind: '' })
function changed() { load(); loadOptions().catch(() => {}) }
</script>

<template>
  <main :class="{ linking }">
    <PageHeader title="藏書">
      <span v-if="bySeries && optionsLoaded">{{ seriesShown.length }} 個系列</span>
      <span v-else-if="!bySeries && (!busy || works.length)">{{ total }} 本</span>
    </PageHeader>
    <div class="segment" role="radiogroup" aria-label="檢視方式">
      <label><input type="radio" name="view" :checked="!bySeries" @change="router.replace('/')" />書</label>
      <label><input type="radio" name="view" :checked="bySeries" @change="router.replace('/?view=series')" />系列</label>
    </div>
    <p v-if="error" role="alert">{{ error }}</p>
    <template v-if="bySeries">
      <input v-model="seriesQ" type="search" placeholder="系列名稱" aria-label="搜尋系列" />
      <SeriesShelf v-model:linking="linking" :series="seriesShown" @changed="changed" @error="error = $event" />
      <p v-if="!optionsLoaded && !error" class="empty">載入中…</p>
      <p v-else-if="optionsLoaded && !seriesShown.length" class="empty">{{ seriesQ ? '沒有符合的系列。' : '還沒有任何系列。' }}</p>
    </template>
    <template v-else>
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

      <WorkShelf v-model:linking="linking" :works="works" @changed="changed" @error="error = $event" />
      <p v-if="busy && !works.length" class="empty">載入中…</p>
      <p v-else-if="!works.length && !error" class="empty">
        <template v-if="f.q || f.status || active()">沒有符合的書。</template>
        <template v-else>還沒有書。<RouterLink to="/scan">掃第一本</RouterLink>，或<RouterLink to="/import">匯入讀墨書櫃</RouterLink>。</template>
      </p>
      <button v-if="works.length < total" class="more" :disabled="busy" @click="load(true)">再載入一些</button>
    </template>
    <div v-if="linking" class="sheet row">
      <span class="grow">選出和「{{ linking.title }}」同一本的書，也可以先搜尋。</span>
      <button @click="linking = null">取消</button>
    </div>
  </main>
</template>
