<script setup lang="ts">
import { computed, reactive, ref } from 'vue'
import { onBeforeRouteLeave } from 'vue-router'
import { messageOf, type Edit, type Named } from '../api'
import { mayLeave, useUnsaved } from '../unsaved'
import FullPage from './FullPage.vue'
import NamePicker from './NamePicker.vue'
import SearchBox from './SearchBox.vue'
import { onEnter } from '../keys'

/** 編輯已經設定好的一組：同一人、同一家、集團或主系列。slot 放額外的欄位 */
const props = defineProps<{
  title: string; name: string; nameLabel: string
  /** 有給就從裡面挑名稱，沒給就直接輸入 */
  options?: string[]
  members: (Named & { sub?: string })[]; memberLabel: string
  candidates: (Named & { sub?: string })[]
  save: (e: Edit) => Promise<void>
  /** 可以加入書上沒有的名稱，當作別名 */
  typed?: boolean
  /** slot 裡的欄位有沒有改過 */
  touched?: boolean
  /** 只要表單，外框和關閉由外面負責 */
  bare?: boolean
}>()
const emit = defineEmits<{ close: []; saved: [] }>()
const MAX = 30

const name = ref(props.name)
const removed = reactive(new Set<string>())
const added = reactive(new Map<string, Named>())
const aliases = reactive(new Set<string>())
const q = ref('')
const busy = ref(false)
const error = ref('')

useUnsaved(() => !!props.touched || name.value !== props.name || removed.size > 0 || added.size > 0 || aliases.size > 0)
onBeforeRouteLeave(() => mayLeave())   // 每次都要是新的函式：路由用函式本身登記，共用的話前一個元件卸載時會一起移除
const close = () => { if (mayLeave()) emit('close') }

const matches = computed(() => { const t = q.value.trim().toLowerCase(); return props.candidates.filter((c) => c.name.toLowerCase().includes(t)) })
const found = computed(() => matches.value.filter((c) => !added.has(c.id)))
const choices = computed(() => [...new Set([props.name, ...props.members.filter((m) => !removed.has(m.id)).map((m) => m.name), ...[...added.values()].map((m) => m.name), ...aliases])])
const fresh = computed(() => { const t = q.value.trim(); return props.typed && t && !aliases.has(t) && ![...props.members, ...props.candidates].some((x) => x.name === t) ? t : '' })
function addTyped() { aliases.add(fresh.value); q.value = '' }

async function submit(remove = [...removed], add = [...added.keys()], newName = name.value.trim(), more = [...aliases]) {
  busy.value = true
  error.value = ''
  try { await props.save({ name: newName, add, remove, aliases: more }); emit('saved') } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
function dissolve() {
  if (confirm(`把「${props.name}」裡的${props.memberLabel}全部移出？`)) submit(props.members.map((m) => m.id), [], props.name, [])
}
</script>

<template>
  <component :is="bare ? 'div' : FullPage" v-bind="bare ? {} : { title, dock: true, dismissable: true, onClose: close }">
    <form @submit.prevent="submit()">
      <NamePicker v-if="options" v-model="name" :label="nameLabel" :options="choices" :suggestions="options" />
      <label v-else>{{ nameLabel }}<input v-model="name" pattern=".*\S.*" required /></label>
      <slot />

      <section>
        <h2>{{ memberLabel }}</h2>
        <ul class="plain pick">
          <li v-for="m in members" :key="m.id"><span :class="{ gone: removed.has(m.id) }">{{ m.name }}<span v-if="m.sub" class="sub">（{{ m.sub }}）</span></span>
            <button v-if="removed.has(m.id)" type="button" class="quiet" :aria-label="`復原 ${m.name}`" @click="removed.delete(m.id)">復原</button>
            <button v-else type="button" class="quiet danger" :aria-label="`移出 ${m.name}`" @click="removed.add(m.id)">移出</button></li>
          <li v-for="m in added.values()" :key="m.id"><span>{{ m.name }}<span class="sub">（新加入）</span></span>
            <button type="button" class="quiet danger" :aria-label="`移出 ${m.name}`" @click="added.delete(m.id)">移出</button></li>
          <li v-for="a in aliases" :key="a"><span>{{ a }}<span class="sub">（新別名）</span></span>
            <button type="button" class="quiet danger" :aria-label="`移出 ${a}`" @click="aliases.delete(a)">移出</button></li>
        </ul>
        <p v-if="!members.length && !added.size && !aliases.size" class="hint">目前沒有。</p>
      </section>

      <section>
        <h2>加入{{ memberLabel }}{{ typed ? '或別名' : '' }}</h2>
        <SearchBox v-model="q" :label="typed ? '找名稱，或輸入新的別名' : '找要加入的名稱'" @keydown.enter="fresh && onEnter($event, addTyped)" />
        <button v-if="fresh" type="button" class="fresh" @click="addTyped">加入別名「{{ fresh }}」</button>
        <ul v-if="q.trim()" class="plain pick">
          <li v-for="c in found.slice(0, MAX)" :key="c.id"><span>{{ c.name }} <span v-if="c.sub" class="sub">{{ c.sub }}</span></span>
            <button type="button" class="quiet" :aria-label="`加入 ${c.name}`" @click="added.set(c.id, c)">加入</button></li>
        </ul>
        <p v-if="q.trim() && !matches.length && !fresh" class="hint">沒有符合的名稱。</p>
        <p v-else-if="q.trim() && found.length > MAX" class="hint">還有 {{ found.length - MAX }} 個，請多打幾個字。</p>
      </section>

      <p v-if="error" role="alert">{{ error }}</p>
      <div class="row actions">
        <button v-if="members.length" type="button" class="danger" :disabled="busy" @click="dissolve">全部移出</button>
        <button class="primary grow" :disabled="busy" :aria-busy="busy">{{ busy ? '儲存中…' : '儲存' }}</button>
      </div>
    </form>
  </component>
</template>
