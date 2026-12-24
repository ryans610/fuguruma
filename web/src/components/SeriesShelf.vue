<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api, messageOf, type SeriesRow, type WorkRow } from '../api'
import { spine } from '../theme'
import WorkShelf from './WorkShelf.vue'

/** series 是這一層要列出的，all 用來找下一層，main 是這一層的主系列。revision 改變時重新載入展開的書 */
const props = defineProps<{ series: SeriesRow[]; all: SeriesRow[]; revision: number; main?: SeriesRow }>()
const linking = defineModel<Pick<WorkRow, 'workId' | 'title'> | null>('linking', { required: true })
const emit = defineEmits<{ changed: []; error: [message: string] }>()
const open = ref('')
const works = ref<WorkRow[]>([])
const busy = ref(false)
let run = 0

/** 主系列有直接屬於自己的書時，自己也列成一項，才不會和底下的系列混在一起 */
const rows = computed(() => (props.main?.own ? [{ ...props.main, count: props.main.own }, ...props.series] : props.series))
const children = (s: SeriesRow) => (s.id === props.main?.id ? [] : props.all.filter((x) => x.parentId === s.id && x.count))
const inside = (s: SeriesRow) => { const n = children(s).length; return n && s.own ? n + 1 : n }
/** 展開後直接列書的系列。底下還有系列的，書在下一層 */
const leaf = computed(() => { const s = rows.value.find((x) => x.id === open.value); return s && !children(s).length ? s.id : '' })

async function load() {
  const mine = ++run
  if (!leaf.value) { busy.value = false; return }
  busy.value = true
  try {
    const all: WorkRow[] = []
    for (;;) {   // API 一次最多給 200 本
      const r = await api.books({ series: leaf.value, direct: true, limit: 200, offset: all.length })
      if (mine !== run) return   // 已經改看別的系列
      all.push(...r.items)
      if (!r.items.length || all.length >= r.total) break
    }
    works.value = all
  } catch (e) { if (mine === run) emit('error', messageOf(e)) } finally { if (mine === run) busy.value = false }
}
watch(leaf, () => { works.value = []; load() })
watch(() => props.revision, load)
</script>

<template>
  <ul class="shelf folds">
    <li v-for="s in rows" :key="s.id" :style="{ '--spine': spine(s.name) }">
      <button class="book" :aria-expanded="open === s.id" @click="open = open === s.id ? '' : s.id">
        <span class="title">{{ s.name }}</span>
        <span v-if="inside(s)" class="sub">底下有 {{ inside(s) }} 個系列</span>
        <span class="side"><span class="sub">{{ s.count }} 本</span></span>
      </button>
      <template v-if="open === s.id">
        <SeriesShelf v-if="children(s).length" v-model:linking="linking" :main="s" :series="children(s)" :all="all" :revision="revision" @changed="emit('changed')" @error="emit('error', $event)" />
        <p v-else-if="busy && !works.length" class="hint">載入中…</p>
        <WorkShelf v-else v-model:linking="linking" :works="works" @changed="emit('changed')" @error="emit('error', $event)" />
      </template>
    </li>
  </ul>
</template>
