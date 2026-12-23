<script setup lang="ts">
import { ref } from 'vue'
import { api, messageOf, type SeriesRow, type WorkRow } from '../api'
import { spine } from '../theme'
import WorkShelf from './WorkShelf.vue'

defineProps<{ series: SeriesRow[] }>()
const linking = defineModel<WorkRow | null>('linking', { required: true })
const emit = defineEmits<{ changed: []; error: [message: string] }>()
const open = ref('')
const works = ref<WorkRow[]>([])
const busy = ref(false)
let run = 0

async function load() {
  const mine = ++run
  busy.value = true
  try {
    const all: WorkRow[] = []
    for (;;) {   // API 一次最多給 200 本
      const r = await api.books({ series: open.value, limit: 200, offset: all.length })
      if (mine !== run) return   // 已經改看別的系列
      all.push(...r.items)
      if (!r.items.length || all.length >= r.total) break
    }
    works.value = all
  } catch (e) { if (mine === run) emit('error', messageOf(e)) } finally { if (mine === run) busy.value = false }
}
function toggle(id: string) {
  open.value = open.value === id ? '' : id
  works.value = []
  if (open.value) load()
  else run++
}
function changed() { load(); emit('changed') }
</script>

<template>
  <ul class="shelf folds">
    <li v-for="s in series" :key="s.id" :style="{ '--spine': spine(s.name) }">
      <button class="book" :aria-expanded="open === s.id" @click="toggle(s.id)">
        <span class="title">{{ s.name }}</span>
        <span class="side"><span class="sub">{{ s.count }} 本</span></span>
      </button>
      <template v-if="open === s.id">
        <p v-if="busy && !works.length" class="hint">載入中…</p>
        <WorkShelf v-model:linking="linking" :works="works" @changed="changed" @error="emit('error', $event)" />
      </template>
    </li>
  </ul>
</template>
