<script setup lang="ts">
import { computed, inject, onMounted, reactive, ref, watch, type Ref } from 'vue'
import { useRoute } from 'vue-router'
import { api, groupLabel, messageOf, type Named } from '../api'
import PageHeader from '../components/PageHeader.vue'
import SameBooks from '../components/SameBooks.vue'

interface Row extends Named { targetId: string | null; isOverride: boolean }
const isAdmin = inject<Ref<boolean>>('isAdmin')!
const tab = ref<'authors' | 'publishers' | 'works'>(useRoute().query.tab === 'works' ? 'works' : 'authors')
const names = ref<Row[]>([])
const targets = ref<(Named & { groupId?: string | null })[]>([])
const groups = ref<Named[]>([])
const picked = reactive(new Set<string>())
const filter = ref('')
const goal = ref('')
const mode = ref<'same' | 'group'>('same')
const groupGoal = ref('')
const error = ref('')
const busy = ref(false)
const word = computed(() => (tab.value === 'authors' ? { one: '同一人', target: '作者' } : { one: '同一家', target: '出版社' }))

async function load() {
  error.value = ''
  if (tab.value === 'works') return
  try {
    if (tab.value === 'authors') {
      const r = await api.authors()
      names.value = r.names.map((n) => ({ ...n, targetId: n.personId })); targets.value = r.targets; groups.value = []
    } else {
      const r = await api.publishers()
      names.value = r.names.map((n) => ({ ...n, targetId: n.publisherId })); targets.value = r.targets; groups.value = r.groups
    }
  } catch (e) { error.value = messageOf(e) }
}
const reset = () => { picked.clear(); goal.value = ''; groupGoal.value = '' }
onMounted(load)
watch(tab, () => { reset(); mode.value = 'same'; filter.value = ''; names.value = []; load() })

const targetName = (id: string | null) => targets.value.find((t) => t.id === id)?.name
const groupName = (id: string | null) => { const t = targets.value.find((t) => t.id === id); return groups.value.find((g) => g.id === t?.groupId)?.name }
const shown = computed(() => { const q = filter.value.trim().toLowerCase(); return names.value.filter((n) => !q || n.name.toLowerCase().includes(q) || targetName(n.targetId)?.toLowerCase().includes(q) || groupName(n.targetId)?.toLowerCase().includes(q)) })
const linked = computed(() => targets.value.map((t) => ({ ...t, names: names.value.filter((n) => n.targetId === t.id) })).filter((t) => t.names.length))
// 設集團時會替名稱建立同名的出版社，那種不算「同一家」的整理結果
const merged = computed(() => linked.value.filter((t) => tab.value === 'authors' || t.names.some((n) => n.name !== t.name)))
const grouped = computed(() => groups.value.map((g) => ({ ...g, members: linked.value.filter((t) => t.groupId === g.id) })).filter((g) => g.members.length))

function toggle(n: Row) {
  if (picked.has(n.id)) picked.delete(n.id)
  else { picked.add(n.id); if (!goal.value) goal.value = targetName(n.targetId) ?? n.name; if (!groupGoal.value) groupGoal.value = groupName(n.targetId) ?? '' }
  if (!picked.size) reset()
}
async function act(work: () => Promise<void>) {
  busy.value = true
  error.value = ''
  try { await work(); reset(); await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
function link(clear = false) {
  const name = goal.value.trim()
  // 名稱和現有的完全相同就併過去，否則建立新的
  const existing = clear ? null : targets.value.find((t) => t.name === name)
  return act(() => (tab.value === 'authors' ? api.linkAuthors : api.linkPublishers)([...picked], existing?.id ?? null, clear || existing ? null : name))
}
const group = (clear = false) => act(() => api.groupPublishers([...picked], clear ? null : groupGoal.value.trim()))
</script>

<template>
  <main :class="{ picking: picked.size }">
    <PageHeader title="整理" />
    <div class="segment three" role="radiogroup" aria-label="類型">
      <label><input v-model="tab" type="radio" value="authors" />作者</label>
      <label><input v-model="tab" type="radio" value="publishers" />出版社</label>
      <label><input v-model="tab" type="radio" value="works" />版本</label>
    </div>
    <SameBooks v-if="tab === 'works'" />
    <template v-else>
      <p class="hint">勾選其實是{{ word.one }}的名稱，再指定一個代表名稱。{{ tab === 'publishers' && isAdmin ? '同一個集團的出版社也在這裡一起勾選。' : '' }}{{ isAdmin ? '你的設定會套用到所有人。' : '你的設定只影響自己。' }}</p>
      <p v-if="error" role="alert">{{ error }}</p>

      <section v-if="grouped.length">
        <h2>集團</h2>
        <ul class="plain">
          <li v-for="g in grouped" :key="g.id">
            <strong>{{ groupLabel(g.name) }}</strong>
            <span class="sub">{{ g.members.map((t) => t.name).join('、') }}</span>
          </li>
        </ul>
      </section>

      <section v-if="merged.length">
        <h2>{{ word.one }}</h2>
        <ul class="plain">
          <li v-for="t in merged" :key="t.id">
            <strong>{{ t.name }}</strong>
            <span class="sub">{{ t.names.map((n) => n.name).join('、') }}</span>
          </li>
        </ul>
      </section>

      <section>
        <h2>書上出現的名稱</h2>
        <input v-model="filter" type="search" placeholder="找名稱" aria-label="找名稱" />
        <ul class="plain checks">
          <li v-for="n in shown" :key="n.id">
            <label><input type="checkbox" :checked="picked.has(n.id)" @change="toggle(n)" />
              <span>{{ n.name }}</span>
              <span v-if="n.targetId && targetName(n.targetId) !== n.name" class="sub">→ {{ targetName(n.targetId) }}</span>
              <span v-if="groupName(n.targetId)" class="sub">{{ groupLabel(groupName(n.targetId)!) }}</span>
              <span v-if="n.isOverride" class="sub">（只有你）</span>
            </label>
          </li>
        </ul>
        <p v-if="!names.length && !error" class="empty">加入藏書後，名稱會出現在這裡。</p>
      </section>

      <form v-if="picked.size" class="sheet" @submit.prevent="mode === 'group' ? group() : link()">
        <div v-if="tab === 'publishers' && isAdmin" class="segment" role="radiogroup" aria-label="這些出版社是">
          <label><input v-model="mode" type="radio" value="same" />同一家</label>
          <label><input v-model="mode" type="radio" value="group" />同一集團</label>
        </div>
        <template v-if="mode === 'group'">
          <label>這 {{ picked.size }} 個名稱屬於集團：<input v-model="groupGoal" list="groups" pattern=".*\S.*" placeholder="集團名稱" required /></label>
          <datalist id="groups"><option v-for="g in groups" :key="g.id" :value="g.name" /></datalist>
        </template>
        <label v-else>這 {{ picked.size }} 個名稱是{{ word.one }}，代表名稱：<input v-model="goal" list="targets" required /></label>
        <datalist id="targets"><option v-for="t in targets" :key="t.id" :value="t.name" /></datalist>
        <div class="row actions">
          <button type="button" :disabled="busy" @click="mode === 'group' ? group(true) : link(true)">{{ mode === 'group' ? '移出集團' : '取消對應' }}</button>
          <button class="primary grow" :disabled="busy">設為{{ mode === 'group' ? '同一集團' : word.one }}</button>
        </div>
      </form>
    </template>
  </main>
</template>
