<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api, messageOf, type SeriesRow, type WorkRow } from '../api'
import { flatten } from '../seriesTree'
import { spine } from '../theme'
import WorkShelf from './WorkShelf.vue'

/** 最寬時的系列檢視：左邊選系列，右邊列出書。series 是搜尋後要列的，all 用來找下一層 */
const props = defineProps<{ series: SeriesRow[]; all: SeriesRow[]; searching: boolean; revision: number }>()
const linking = defineModel<Pick<WorkRow, 'workId' | 'title'> | null>('linking', { required: true })
const emit = defineEmits<{ changed: []; error: [message: string] }>()
const root = ref<HTMLElement>()
const picked = ref('')
const works = ref<WorkRow[]>([])
const busy = ref(false)
let run = 0

// 搜尋時只列符合的，不展開底下的
const nodes = computed(() => (props.searching ? props.series.map((s) => ({ key: s.id, s, depth: 0, count: s.count, own: false })) : flatten(props.all, props.series)))
const every = computed(() => flatten(props.all, props.all.filter((s) => !s.parentId)))
const current = computed(() => every.value.find((n) => n.key === picked.value) ?? nodes.value[0])

async function load() {
  const mine = ++run, at = current.value
  if (!at) { works.value = []; return }
  busy.value = true
  try {
    const found = await api.allBooks({ series: at.s.id, direct: at.own || undefined })
    if (mine === run) works.value = found
  } catch (e) { if (mine === run) emit('error', messageOf(e)) } finally { if (mine === run) busy.value = false }
}
watch(() => current.value?.key, () => { works.value = []; load() }, { immediate: true })
watch(() => props.revision, load)
function pick(key: string) {
  picked.value = key
  if (root.value!.getBoundingClientRect().top < 0) root.value!.scrollIntoView()   // 上一個系列捲到很下面時，回到開頭
}
</script>

<template>
  <div v-if="nodes.length" ref="root" class="browser">
    <ul class="plain tree" aria-label="系列">
      <li v-for="n in nodes" :key="n.key">
        <button :aria-current="current?.key === n.key ? 'true' : undefined" :style="{ paddingInlineStart: `${.75 + Math.min(n.depth, 6)}rem`, '--spine': spine(n.s.name) }" @click="pick(n.key)">
          <span>{{ n.s.name }}</span><span class="sub">{{ n.count }}</span>
        </button>
      </li>
    </ul>
    <section v-if="current">
      <h2>{{ current.s.name }}<span class="sub">{{ current.count }} 本</span></h2>
      <WorkShelf v-model:linking="linking" :works="works" @changed="emit('changed')" @error="emit('error', $event)" />
      <p v-if="busy && !works.length" class="hint">載入中…</p>
    </section>
  </div>
</template>
