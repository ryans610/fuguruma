<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { api, messageOf, toShare, type Edit, type SeriesRow, type Share } from '../api'
import { flatten, labels } from '../seriesTree'
import { onEnter } from '../keys'
import { inGroup } from '../sharing'
import { mayLeave } from '../unsaved'
import DockHint from './DockHint.vue'
import GroupEditor from './GroupEditor.vue'
import NamePicker from './NamePicker.vue'
import PickedNames from './PickedNames.vue'
import SearchBox from './SearchBox.vue'
import ShareSelect from './ShareSelect.vue'

const all = ref<SeriesRow[]>([])
const loaded = ref(false)
const picked = reactive(new Set<string>())
const filter = ref('')
const goal = ref('')
const mode = ref<'main' | 'merge'>('main')
const error = ref('')
const busy = ref(false)
const editing = ref<SeriesRow | null>(null)
const parent = ref('')
const dropped = reactive(new Set<string>())   // 要拿掉的別名
const typed = reactive(new Set<string>())   // 新加的別名
const alias = ref('')
const share = ref<Share>('default')

async function load() {
  try { all.value = await api.series(); loaded.value = true } catch (e) { error.value = messageOf(e) }
}
onMounted(load)

const byId = computed(() => new Map(all.value.map((s) => [s.id, s])))
const childrenOf = (id: string) => all.value.filter((s) => s.parentId === id)
const upper = (s: SeriesRow) => (s.parentId ? byId.value.get(s.parentId)?.name : undefined)
const below = (id: string): SeriesRow[] => childrenOf(id).flatMap((s) => [s, ...below(s.id)])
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
function edit(s: SeriesRow) { if (!mayLeave()) return; dropped.clear(); typed.clear(); alias.value = ''; parent.value = s.parentId ?? ''; share.value = toShare(s.shared); editing.value = s }
const members = computed(() => (editing.value ? childrenOf(editing.value.id) : []))
/** 不能選自己和底下的當上層，也不能把自己的上層加進來，否則會繞成一圈 */
const parents = computed(() => { const s = editing.value; if (!s) return []; const no = new Set([s.id, ...below(s.id).map((x) => x.id)]); const mains = new Set(all.value.filter((x) => x.isMain).map((x) => x.name)); return all.value.filter((x) => !no.has(x.id) && (x.isMain || !mains.has(x.name))) })
const candidates = computed(() => {
  const no = new Set([editing.value?.id, ...members.value.map((m) => m.id)])
  for (let at = parent.value; at && !no.has(at); at = byId.value.get(at)?.parentId ?? '') no.add(at)
  return all.value.filter((x) => !no.has(x.id)).map((x) => ({ ...x, sub: upper(x) && `目前在「${upper(x)}」底下` }))
})
function addAlias() { const a = alias.value.trim(); if (a && !editing.value!.aliases.includes(a)) typed.add(a); alias.value = '' }
function save({ name, add, remove }: Edit) {
  addAlias()   // 打好但忘了按加入的也算
  return api.editSeries(editing.value!.id, { name, add, remove, parentId: parent.value || null, addAliases: [...typed], removeAliases: [...dropped], share: share.value })
}
function remove(s: SeriesRow) { if (confirm(`刪除「${s.name}」？這個系列沒有書。`)) act(() => api.deleteSeries(s.id)).then(() => { if (!error.value) editing.value = null }) }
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
  <GroupEditor v-if="editing" :key="editing.id" :touched="parent !== (editing.parentId ?? '') || dropped.size > 0 || typed.size > 0 || !!alias.trim() || share !== toShare(editing.shared)" title="編輯系列" :name="editing.name" name-label="系列名稱" :members="members" member-label="底下的系列" :candidates="candidates" :save="save"
    @close="editing = null" @saved="editing = null; load()">
    <label>上層系列<select v-model="parent"><option value="">沒有</option><option v-for="p in parents" :key="p.id" :value="p.id">{{ p.name }}</option></select></label>
    <ShareSelect v-if="inGroup" v-model="share" hint="以後加進這個系列的書也算，底下沒有另外設定的系列也一樣。單獨設定過的書照書的設定，作者或出版社設成不開放的書不會開放。" />
    <section>
      <h2>別名</h2>
      <p class="hint">合併進來的名稱也在這裡。用別名搜尋得到，匯入或新增書時遇到這些名稱，會歸到這個系列。</p>
      <ul v-if="editing.aliases.length || typed.size" class="plain pick">
        <li v-for="a in editing.aliases" :key="a"><span :class="{ gone: dropped.has(a) }">{{ a }}</span>
          <button v-if="dropped.has(a)" type="button" class="quiet" :aria-label="`復原 ${a}`" @click="dropped.delete(a)">復原</button>
          <button v-else type="button" class="quiet danger" :aria-label="`移除 ${a}`" @click="dropped.add(a)">移除</button></li>
        <li v-for="a in typed" :key="a"><span>{{ a }}<span class="sub">（新加入）</span></span><button type="button" class="quiet danger" :aria-label="`移除 ${a}`" @click="typed.delete(a)">移除</button></li>
      </ul>
      <div class="row">
        <input v-model="alias" class="grow" maxlength="100" placeholder="新別名" aria-label="新別名" enterkeyhint="done" @keydown.enter="onEnter($event, addAlias)" />
        <button type="button" :disabled="!alias.trim()" @click="addAlias">加入</button>
      </div>
    </section>
    <button v-if="!editing.count && !members.length" type="button" class="quiet danger" :disabled="busy" @click="remove(editing)">刪除這個系列</button>
  </GroupEditor>
</template>
