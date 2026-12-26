<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { api, messageOf, type SeriesRow } from '../api'
import { flatten, labels } from '../seriesTree'
import { inGroup } from '../sharing'
import { mayLeave } from '../unsaved'
import DockHint from './DockHint.vue'
import NamePicker from './NamePicker.vue'
import PickedNames from './PickedNames.vue'
import SearchBox from './SearchBox.vue'
import SeriesEditor from './SeriesEditor.vue'

const all = ref<SeriesRow[]>([])
const loaded = ref(false)
const picked = reactive(new Set<string>())
const filter = ref('')
const goal = ref('')
const mode = ref<'main' | 'merge'>('main')
const error = ref('')
const busy = ref(false)
const editing = ref<SeriesRow | null>(null)
const editRun = ref(0)   // 放棄修改後再點同一個，要從頭開始

async function load() {
  try { all.value = await api.series(); loaded.value = true } catch (e) { error.value = messageOf(e) }
}
onMounted(load)

const byId = computed(() => new Map(all.value.map((s) => [s.id, s])))
const childrenOf = (id: string) => all.value.filter((s) => s.parentId === id)
const upper = (s: SeriesRow) => (s.parentId ? byId.value.get(s.parentId)?.name : undefined)
/** 有上下層關係的系列，照層次攤平 */
const tree = computed(() => flatten(all.value, all.value.filter((s) => !s.parentId && childrenOf(s.id).length)))
const label = computed(() => labels(all.value))
const shown = computed(() => { const q = filter.value.trim().toLowerCase(); return all.value.filter((s) => !q || s.name.toLowerCase().includes(q) || upper(s)?.toLowerCase().includes(q) || s.aliases.some((a) => a.toLowerCase().includes(q))) })
const choices = computed(() => { const p = [...picked].map((id) => byId.value.get(id)!); return [...new Set([...(mode.value === 'main' ? p.map(upper) : []), ...p.map((s) => s.name)])].filter((x) => x !== undefined) })

function reset() { picked.clear(); goal.value = '' }
function toggle(s: SeriesRow) {
  if (!picked.delete(s.id)) { picked.add(s.id); if (picked.size === 1) goal.value = upper(s) ?? s.name }
  if (!picked.size) reset()
}
async function act(run: () => Promise<void>) {
  busy.value = true
  error.value = ''
  try { await run(); reset(); await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
const group = (clear = false) => act(() => api.groupSeries([...picked], clear ? null : goal.value.trim()))
function merge() {
  const name = goal.value.trim(), ids = [...picked]
  const others = ids.map((id) => byId.value.get(id)!.name).filter((n) => n !== name)
  if (confirm(`把「${others.join('」「')}」合併成「${name}」？合併後無法自動拆開。`)) act(() => api.mergeSeries(ids, name))
}
/** 最寬時清單和編輯畫面並排，勾選別的就收起編輯 */
function tick(e: MouseEvent) { if (editing.value) { if (mayLeave()) editing.value = null; else e.preventDefault() } }
function edit(s: SeriesRow) { if (mayLeave()) { editing.value = s; editRun.value++ } }
</script>

<template>
  <p class="hint">勾選相關的系列，放在同一個主系列底下，或合併成一個系列。主系列的名稱可以和底下的系列相同，也可以再放進另一個主系列。</p>
  <p v-if="error" role="alert">{{ error }}</p>
  <section v-if="tree.length">
    <h2>主系列</h2>
    <ul class="plain entries nested">
      <li v-for="{ s, depth } in tree" :key="s.id" :style="{ paddingInlineStart: `${Math.min(depth, 6) * 1.25}rem` }">
        <button :aria-current="editing?.id === s.id ? 'true' : undefined" @click="edit(s)"><strong v-if="!depth">{{ s.name }}</strong><span v-else>{{ s.name }}</span><span class="sub">{{ s.count }} 本</span></button>
      </li>
    </ul>
  </section>
  <section>
    <h2>所有系列</h2>
    <SearchBox v-model="filter" label="找系列" />
    <ul class="plain checks">
      <li v-for="s in shown" :key="s.id">
        <label><input type="checkbox" :checked="picked.has(s.id)" @click="tick" @change="toggle(s)" /><span>{{ s.name }}</span><span v-if="s.isMain" class="sub">主系列</span><span v-if="upper(s)" class="sub">→ {{ upper(s) }}</span><span v-if="!s.count" class="sub">沒有書</span><span v-if="inGroup && typeof s.shared === 'boolean'" class="sub">{{ s.shared ? '開放' : '不開放' }}</span><span v-if="s.aliases.length" class="sub">別名：{{ s.aliases.join('、') }}</span></label>
        <button class="quiet" :aria-label="`編輯 ${label(s)}`" @click="edit(s)">編輯</button>
      </li>
    </ul>
    <p v-if="!loaded && !error" class="empty loading">載入中…</p>
    <p v-if="loaded && !all.length" class="empty">還沒有任何系列。</p>
  </section>
  <form v-if="picked.size" class="sheet" @submit.prevent="mode === 'merge' ? merge() : group()">
    <PickedNames :names="[...picked].map((id) => byId.get(id)!)" @drop="toggle(byId.get($event)!)" />
    <div class="segment" role="radiogroup" aria-label="這些系列要">
      <label><input v-model="mode" type="radio" value="main" />設主系列</label>
      <label><input v-model="mode" type="radio" value="merge" />合併成一個</label>
    </div>
    <NamePicker v-model="goal" :label="mode === 'merge' ? `這 ${picked.size} 個系列合併後的名稱` : `這 ${picked.size} 個系列的主系列`" :options="choices" :suggestions="[...new Set(all.map((s) => s.name))]" />
    <div class="row actions">
      <button v-if="mode === 'main'" type="button" :disabled="busy" @click="group(true)">移出主系列</button>
      <button class="primary grow" :disabled="busy" :aria-busy="busy">{{ mode === 'merge' ? '合併系列' : '設定主系列' }}</button>
    </div>
  </form>
  <DockHint v-else-if="!editing"><p>勾選系列來設定主系列或合併，或點一個系列來編輯。</p></DockHint>
  <SeriesEditor v-if="editing" :key="editRun" :all="all" :series="editing" @close="editing = null" @saved="editing = null; load()" />
</template>
