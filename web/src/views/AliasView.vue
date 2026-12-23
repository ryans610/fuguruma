<script setup lang="ts">
import { computed, inject, onMounted, reactive, ref, watch, type Ref } from 'vue'
import { useRoute } from 'vue-router'
import { api, messageOf, type Named } from '../api'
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
onMounted(load)
watch(tab, () => { picked.clear(); goal.value = ''; filter.value = ''; names.value = []; load() })

const targetName = (id: string | null) => targets.value.find((t) => t.id === id)?.name
const shown = computed(() => { const q = filter.value.trim().toLowerCase(); return names.value.filter((n) => !q || n.name.toLowerCase().includes(q) || targetName(n.targetId)?.toLowerCase().includes(q)) })
const linked = computed(() => targets.value.map((t) => ({ ...t, names: names.value.filter((n) => n.targetId === t.id) })).filter((t) => t.names.length))

function toggle(n: Row) {
  if (picked.has(n.id)) picked.delete(n.id)
  else { picked.add(n.id); if (!goal.value) goal.value = targetName(n.targetId) ?? n.name }
  if (!picked.size) goal.value = ''
}
async function act(work: () => Promise<void>) {
  busy.value = true
  error.value = ''
  try { await work(); picked.clear(); goal.value = ''; await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
function link(clear = false) {
  const name = goal.value.trim()
  // 名稱和現有的完全相同就併過去，否則建立新的
  const existing = clear ? null : targets.value.find((t) => t.name === name)
  return act(() => (tab.value === 'authors' ? api.linkAuthors : api.linkPublishers)([...picked], existing?.id ?? null, clear || existing ? null : name))
}
function group(t: Named & { groupId?: string | null }) {
  const now = groups.value.find((g) => g.id === t.groupId)?.name ?? ''
  const name = prompt(`「${t.name}」屬於哪個集團？留空代表不屬於任何集團。`, now)
  if (name !== null && name.trim() !== now) act(() => api.setGroup(t.id, name.trim() || null))
}
</script>

<template>
  <main :class="{ picking: picked.size }">
    <header class="bar"><h1>整理</h1></header>
    <div class="segment three" role="radiogroup" aria-label="類型">
      <label><input v-model="tab" type="radio" value="authors" />作者</label>
      <label><input v-model="tab" type="radio" value="publishers" />出版社</label>
      <label><input v-model="tab" type="radio" value="works" />版本</label>
    </div>
    <SameBooks v-if="tab === 'works'" />
    <template v-else>
      <p class="hint">勾選其實是{{ word.one }}的名稱，再指定一個代表名稱。{{ isAdmin ? '你的設定會套用到所有人。' : '你的設定只影響自己。' }}</p>
      <p v-if="error" role="alert">{{ error }}</p>

      <section v-if="linked.length">
        <h2>已整理</h2>
        <ul class="plain">
          <li v-for="t in linked" :key="t.id">
            <strong>{{ t.name }}</strong>
            <span class="sub">{{ t.names.map((n) => n.name).join('、') }}</span>
            <button v-if="tab === 'publishers' && isAdmin" class="quiet" :disabled="busy" @click="group(t)">{{ groups.find((g) => g.id === t.groupId)?.name ?? '設定集團' }}</button>
            <span v-else-if="t.groupId" class="sub">{{ groups.find((g) => g.id === t.groupId)?.name }}</span>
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
              <span v-if="n.isOverride" class="sub">（只有你）</span>
            </label>
          </li>
        </ul>
        <p v-if="!names.length && !error" class="empty">加入藏書後，名稱會出現在這裡。</p>
      </section>

      <form v-if="picked.size" class="sheet" @submit.prevent="link()">
        <label>這 {{ picked.size }} 個名稱是{{ word.one }}，代表名稱：<input v-model="goal" list="targets" required /></label>
        <datalist id="targets"><option v-for="t in targets" :key="t.id" :value="t.name" /></datalist>
        <div class="row actions">
          <button type="button" :disabled="busy" @click="link(true)">取消對應</button>
          <button class="primary grow" :disabled="busy">設為{{ word.one }}</button>
        </div>
      </form>
    </template>
  </main>
</template>
