<script setup lang="ts">
import { computed, inject, onMounted, reactive, ref, watch, type Ref } from 'vue'
import { useRoute } from 'vue-router'
import { api, groupLabel, messageOf } from '../api'
import DockHint from '../components/DockHint.vue'
import FillTranslators from '../components/FillTranslators.vue'
import NameEditor from '../components/NameEditor.vue'
import NamePicker from '../components/NamePicker.vue'
import PageHeader from '../components/PageHeader.vue'
import PickedNames from '../components/PickedNames.vue'
import SameBooks from '../components/SameBooks.vue'
import SearchBox from '../components/SearchBox.vue'
import SeriesGroups from '../components/SeriesGroups.vue'
import TagNames from '../components/TagNames.vue'
import { entityOf, linkTo, linkedOf, loadNames, oneOf, type Entity, type NameKind, type NameRow, type Names } from '../names'
import { inGroup } from '../sharing'
import { mayLeave } from '../unsaved'

const isAdmin = inject<Ref<boolean>>('isAdmin')!
const route = useRoute()
const tab = ref<'authors' | 'publishers' | 'series' | 'tags' | 'works'>(route.query.tab === 'works' ? 'works' : 'authors')
const tabs = { authors: '作者', publishers: '出版社', series: '系列', tags: '標籤', works: '版本' } as const
const tabRun = ref(0)
/** 最寬時編輯畫面不會擋住分類，換分類前先問。取消時重畫，選取的分類才會回到原來那個 */
function turn(t: typeof tab.value) { if (mayLeave()) { editing.value = null; tab.value = t } else tabRun.value++ }
const data = ref<Names>({ names: [], targets: [], groups: [] })
const names = computed(() => data.value.names), targets = computed(() => data.value.targets), groups = computed(() => data.value.groups)
const picked = reactive(new Set<string>())
const filter = ref('')
const goal = ref('')
const mode = ref<'same' | 'group'>('same')
const groupGoal = ref('')
const error = ref('')
const busy = ref(false)
const loaded = ref(false)
const one = computed(() => oneOf[tab.value as NameKind])

async function load() {
  error.value = ''
  const kind = tab.value
  if (kind !== 'authors' && kind !== 'publishers') return
  try {
    const found = await loadNames(kind)
    if (tab.value !== kind) return   // 已經換到別的分類
    data.value = found
    loaded.value = true
  } catch (e) { error.value = messageOf(e) }
}
const reset = () => { picked.clear(); goal.value = ''; groupGoal.value = '' }
onMounted(load)
watch(tab, () => { reset(); mode.value = 'same'; filter.value = ''; data.value = { names: [], targets: [], groups: [] }; loaded.value = false; load() })

const targetName = (id: string | null) => targets.value.find((t) => t.id === id)?.name
const groupName = (id: string | null) => { const t = targets.value.find((t) => t.id === id); return groups.value.find((g) => g.id === t?.groupId)?.name }
/** 書上的名稱。用別名、代表名稱或集團都找得到 */
const shown = computed(() => {
  const q = filter.value.trim().toLowerCase(), has = (s?: string) => !!s?.toLowerCase().includes(q)
  const byAlias = new Set(names.value.filter((n) => has(n.name)).map((n) => n.targetId))
  return names.value.filter((n) => n.inBooks && (!q || has(n.name) || (n.targetId && byAlias.has(n.targetId)) || has(targetName(n.targetId)) || has(groupName(n.targetId))))
})
const linked = computed(() => linkedOf(data.value))
// 只有自己一個、名稱又相同的，不算整理結果（例如設集團時替名稱建立的同名出版社）
const merged = computed(() => linked.value.filter((t) => t.names.some((n) => n.name !== t.name)))
const grouped = computed(() => groups.value.map((g) => ({ ...g, members: linked.value.filter((t) => t.groupId === g.id) })).filter((g) => g.members.length))

const choices = computed(() => { const p = names.value.filter((n) => picked.has(n.id)); return [...new Set([...p.map((n) => targetName(n.targetId)), ...p.map((n) => n.name)])].filter((x) => x !== undefined) })

const editing = ref<Entity | null>(null)
const editRun = ref(0)   // 放棄修改後再點同一個，要從頭開始
function edit(e: Entity) { if (mayLeave()) { editing.value = e; editRun.value++ } }
/** 最寬時清單和編輯畫面並排，勾選別的就收起編輯 */
function tick(e: MouseEvent) { if (editing.value) { if (mayLeave()) editing.value = null; else e.preventDefault() } }
function toggle(n: NameRow) {
  if (picked.has(n.id)) picked.delete(n.id)
  else { picked.add(n.id); if (!goal.value) goal.value = targetName(n.targetId) ?? n.name; if (!groupGoal.value) groupGoal.value = groupName(n.targetId) ?? '' }
  if (!picked.size) reset()
}
async function act(work: () => Promise<void>) {
  busy.value = true
  error.value = ''
  try { await work(); reset(); await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
const link = (clear = false) => act(() => linkTo(tab.value as NameKind, data.value, [...picked], clear ? null : goal.value.trim()))
const group = (clear = false) => act(() => api.groupPublishers([...picked], clear ? null : groupGoal.value.trim()))
</script>

<template>
  <FillTranslators v-if="route.query.fill" />
  <main v-else class="split" :class="{ picking: picked.size }">
    <PageHeader title="整理" />
    <div :key="tabRun" class="segment five" role="radiogroup" aria-label="類型">
      <label v-for="(label, t) in tabs" :key="t"><input type="radio" name="tab" :checked="tab === t" @change="turn(t)" />{{ label }}</label>
    </div>
    <SameBooks v-if="tab === 'works'" />
    <SeriesGroups v-else-if="tab === 'series'" />
    <TagNames v-else-if="tab === 'tags'" />
    <template v-else>
      <p class="hint">勾選其實是{{ one }}的名稱，再指定一個代表名稱。點「編輯」可以加上書上沒有的別名，搜尋時用別名也找得到。{{ tab === 'publishers' && isAdmin ? '同一個集團的出版社也在這裡一起勾選。' : '' }}{{ isAdmin ? '你的設定會套用到所有人。' : '你的設定只影響自己。' }}</p>
      <RouterLink v-if="tab === 'authors'" class="button done" to="/names?fill=translators">替書補上譯者</RouterLink>
      <p v-if="error" role="alert">{{ error }}</p>

      <section v-if="grouped.length">
        <h2>集團</h2>
        <ul class="plain entries">
          <li v-for="g in grouped" :key="g.id">
            <component :is="isAdmin ? 'button' : 'div'" :aria-current="editing?.id === g.id ? 'true' : undefined" @click="isAdmin && edit({ id: g.id, name: g.name, group: true })">
              <strong>{{ groupLabel(g.name) }}</strong>
              <span class="sub">{{ g.members.map((t) => t.name).join('、') }}</span>
            </component>
          </li>
        </ul>
      </section>

      <section v-if="merged.length">
        <h2>{{ one }}</h2>
        <ul class="plain entries">
          <li v-for="t in merged" :key="t.id">
            <button :aria-current="editing?.id === t.id ? 'true' : undefined" @click="edit({ id: t.id, name: t.name, group: false })">
              <strong>{{ t.name }}</strong>
              <span class="sub">{{ t.names.map((n) => n.name).join('、') }}</span>
            </button>
          </li>
        </ul>
      </section>

      <section>
        <h2>書上出現的名稱</h2>
        <SearchBox v-model="filter" label="找名稱" />
        <ul class="plain checks">
          <li v-for="n in shown" :key="n.id">
            <label><input type="checkbox" :checked="picked.has(n.id)" @click="tick" @change="toggle(n)" />
              <span>{{ n.name }}</span>
              <span v-if="n.targetId && targetName(n.targetId) !== n.name" class="sub">→ {{ targetName(n.targetId) }}</span>
              <span v-if="groupName(n.targetId)" class="sub">{{ groupLabel(groupName(n.targetId)!) }}</span>
              <span v-if="inGroup && typeof n.shared === 'number'" class="sub">{{ n.shared ? '開放' : '不開放' }}</span>
              <span v-if="n.isOverride" class="sub">（只有你）</span>
            </label>
            <button class="quiet" :aria-label="`編輯 ${n.name}`" @click="edit(entityOf(data, n))">編輯</button>
          </li>
        </ul>
        <p v-if="!loaded && !error" class="empty loading">載入中…</p>
        <p v-if="loaded && !names.length" class="empty">加入藏書後，名稱會出現在這裡。</p>
      </section>

      <form v-if="picked.size" class="sheet" @submit.prevent="mode === 'group' ? group() : link()">
        <PickedNames :names="names.filter((n) => picked.has(n.id))" @drop="toggle(names.find((n) => n.id === $event)!)" />
        <div v-if="tab === 'publishers' && isAdmin" class="segment" role="radiogroup" aria-label="這些出版社是">
          <label><input v-model="mode" type="radio" value="same" />同一家</label>
          <label><input v-model="mode" type="radio" value="group" />同一集團</label>
        </div>
        <NamePicker v-if="mode === 'group'" key="group" v-model="groupGoal" :label="`這 ${picked.size} 個名稱屬於集團`" :options="grouped.map((g) => g.name)" :suggestions="groups.map((g) => g.name)" />
        <NamePicker v-else key="same" v-model="goal" :label="`這 ${picked.size} 個名稱是${one}，代表名稱`" :options="choices" :suggestions="targets.map((t) => t.name)" />
        <div class="row actions">
          <button type="button" :disabled="busy" @click="mode === 'group' ? group(true) : link(true)">{{ mode === 'group' ? '移出集團' : '取消對應' }}</button>
          <button class="primary grow" :disabled="busy" :aria-busy="busy">設為{{ mode === 'group' ? '同一集團' : one }}</button>
        </div>
      </form>

      <DockHint v-else-if="!editing"><p>勾選名稱後在這裡設定，或點已經設定好的一組來編輯。</p></DockHint>

      <NameEditor v-if="editing" :key="editRun" :kind="tab" :data="data" :entity="editing" @close="editing = null" @saved="editing = null; load()" />
    </template>
  </main>
</template>
