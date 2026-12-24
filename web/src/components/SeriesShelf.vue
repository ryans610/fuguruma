<script setup lang="ts">
import { ref, watch } from 'vue'
import { api, messageOf, type SeriesRow, type WorkRow } from '../api'
import { spine } from '../theme'
import WorkShelf from './WorkShelf.vue'

/** series 是這一層要列出的，all 用來找下一層。revision 改變時重新載入展開的書 */
const props = defineProps<{ series: SeriesRow[]; all: SeriesRow[]; revision: number }>()
const linking = defineModel<WorkRow | null>('linking', { required: true })
const emit = defineEmits<{ changed: []; error: [message: string] }>()
const open = ref('')
const works = ref<WorkRow[]>([])
const busy = ref(false)
let run = 0

const children = (id: string) => props.all.filter((s) => s.parentId === id && s.count)

async function load() {
  const mine = ++run
  busy.value = true
  try {
    const all: WorkRow[] = []
    for (;;) {   // API 一次最多給 200 本
      const r = await api.books({ series: open.value, direct: true, limit: 200, offset: all.length })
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
watch(() => props.revision, () => { if (open.value) load() })
</script>

<template>
  <ul class="shelf folds">
    <li v-for="s in series" :key="s.id" :style="{ '--spine': spine(s.name) }">
      <button class="book" :aria-expanded="open === s.id" @click="toggle(s.id)">
        <span class="title">{{ s.name }}</span>
        <span v-if="children(s.id).length" class="sub">底下有 {{ children(s.id).length }} 個系列</span>
        <span class="side"><span class="sub">{{ s.count }} 本</span></span>
      </button>
      <template v-if="open === s.id">
        <SeriesShelf v-if="children(s.id).length" v-model:linking="linking" :series="children(s.id)" :all="all" :revision="revision" @changed="emit('changed')" @error="emit('error', $event)" />
        <p v-if="busy && !works.length" class="hint">載入中…</p>
        <WorkShelf v-model:linking="linking" :works="works" @changed="emit('changed')" @error="emit('error', $event)" />
      </template>
    </li>
  </ul>
</template>
