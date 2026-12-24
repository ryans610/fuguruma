<script setup lang="ts">
import { computed, reactive, ref } from 'vue'
import { onBeforeRouteLeave } from 'vue-router'
import { messageOf, type Edit, type Named } from '../api'
import { mayLeave, useUnsaved } from '../unsaved'
import FullPage from './FullPage.vue'
import NamePicker from './NamePicker.vue'
import SearchBox from './SearchBox.vue'

/** 編輯已經設定好的一組：同一人、同一家、集團或主系列。slot 放額外的欄位 */
const props = defineProps<{
  title: string; name: string; nameLabel: string
  /** 有給就從裡面挑名稱，沒給就直接輸入 */
  options?: string[]
  members: Named[]; memberLabel: string
  /** 一定在裡面、不能移出的一項 */
  fixed?: { name: string; note: string }
  candidates: (Named & { sub?: string })[]
  save: (e: Edit) => Promise<void>
  /** slot 裡的欄位有沒有改過 */
  touched?: boolean
}>()
const emit = defineEmits<{ close: []; saved: [] }>()
const MAX = 30

const name = ref(props.name)
const removed = reactive(new Set<string>())
const added = reactive(new Map<string, Named>())
const q = ref('')
const busy = ref(false)
const error = ref('')

useUnsaved(() => !!props.touched || name.value !== props.name || removed.size > 0 || added.size > 0)
onBeforeRouteLeave(() => mayLeave())   // 每次都要是新的函式：路由用函式本身登記，共用的話前一個元件卸載時會一起移除
const close = () => { if (mayLeave()) emit('close') }

const matches = computed(() => { const t = q.value.trim().toLowerCase(); return props.candidates.filter((c) => c.name.toLowerCase().includes(t)) })
const found = computed(() => matches.value.filter((c) => !added.has(c.id)))
const choices = computed(() => [...new Set([props.name, ...props.members.filter((m) => !removed.has(m.id)).map((m) => m.name), ...[...added.values()].map((m) => m.name)])])

async function submit(remove = [...removed], add = [...added.keys()], newName = name.value.trim()) {
  busy.value = true
  error.value = ''
  try { await props.save({ name: newName, add, remove }); emit('saved') } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
function dissolve() {
  if (confirm(`把「${props.name}」裡的${props.memberLabel}全部移出？`)) submit(props.members.map((m) => m.id), [], props.name)
}
</script>

<template>
  <FullPage :title="title" dock dismissable @close="close">
    <form @submit.prevent="submit()">
      <NamePicker v-if="options" v-model="name" :label="nameLabel" :options="choices" :suggestions="options" />
      <label v-else>{{ nameLabel }}<input v-model="name" pattern=".*\S.*" required /></label>
      <slot />

      <section>
        <h2>{{ memberLabel }}</h2>
        <ul class="plain pick">
          <li v-if="fixed"><span>{{ fixed.name }} <span class="sub">{{ fixed.note }}</span></span></li>
          <li v-for="m in members" :key="m.id"><span :class="{ gone: removed.has(m.id) }">{{ m.name }}</span>
            <button v-if="removed.has(m.id)" type="button" class="quiet" :aria-label="`復原 ${m.name}`" @click="removed.delete(m.id)">復原</button>
            <button v-else type="button" class="quiet danger" :aria-label="`移出 ${m.name}`" @click="removed.add(m.id)">移出</button></li>
          <li v-for="m in added.values()" :key="m.id"><span>{{ m.name }}<span class="sub">（新加入）</span></span>
            <button type="button" class="quiet danger" :aria-label="`移出 ${m.name}`" @click="added.delete(m.id)">移出</button></li>
        </ul>
        <p v-if="!members.length && !added.size" class="hint">目前沒有。</p>
      </section>

      <section>
        <h2>加入{{ memberLabel }}</h2>
        <SearchBox v-model="q" label="找要加入的名稱" />
        <ul v-if="q.trim()" class="plain pick">
          <li v-for="c in found.slice(0, MAX)" :key="c.id"><span>{{ c.name }} <span v-if="c.sub" class="sub">{{ c.sub }}</span></span>
            <button type="button" class="quiet" :aria-label="`加入 ${c.name}`" @click="added.set(c.id, c)">加入</button></li>
        </ul>
        <p v-if="q.trim() && !matches.length" class="hint">沒有符合的名稱。</p>
        <p v-else-if="q.trim() && found.length > MAX" class="hint">還有 {{ found.length - MAX }} 個，請多打幾個字。</p>
      </section>

      <p v-if="error" role="alert">{{ error }}</p>
      <div class="row actions">
        <button v-if="members.length" type="button" class="danger" :disabled="busy" @click="dissolve">全部移出</button>
        <button class="primary grow" :disabled="busy">{{ busy ? '儲存中…' : '儲存' }}</button>
      </div>
    </form>
  </FullPage>
</template>
