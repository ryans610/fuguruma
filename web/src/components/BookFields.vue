<script setup lang="ts">
import { onMounted, ref, useId } from 'vue'
import { api, type Credit, type SeriesHint } from '../api'
import { loadNames, type NameKind } from '../names'

/** 新增和編輯共用的書目欄位 */
export interface BookFieldValues { title: string; authors: Credit[]; publisher: string; series: string; seriesNo: string | number; isbn: string; pubDate: string }
defineProps<{ isbnLocked?: boolean; hints?: SeriesHint[] }>()
const f = defineModel<BookFieldValues>({ required: true })
const id = useId()
const roles = ['著', '譯', '編', '編著', '主編', '繪', '文', '圖', '攝影', '審訂', '推薦人']
const seriesNames = ref<string[]>([])
/** 用過的作者和出版社。填的是選到的那個名稱，不會換成代表名稱；label 只是說明它是誰的別名 */
const known = ref<Record<NameKind, { name: string; label?: string }[]>>({ authors: [], publishers: [] })
async function suggest(kind: NameKind) {
  const d = await loadNames(kind).catch(() => null)
  const main = new Map(d?.targets.map((t) => [t.id, t.name]))
  known.value[kind] = d?.names.map((n) => { const m = n.targetId && main.get(n.targetId); return { name: n.name, label: m && m !== n.name ? `同「${m}」` : undefined } }) ?? []
}
onMounted(async () => {
  void suggest('authors'); void suggest('publishers')
  seriesNames.value = [...new Set((await api.series().catch(() => [])).map((s) => s.name))]
})
</script>

<template>
  <fieldset>
    <legend>作者</legend>
    <div v-for="(a, i) in f.authors" :key="i" class="row">
      <input v-model="a.name" class="grow" :list="`${id}-authors`" :aria-label="`第 ${i + 1} 位作者`" />
      <select v-model="a.role" :aria-label="`第 ${i + 1} 位的職責`"><option v-for="r in roles.includes(a.role) ? roles : [a.role, ...roles]" :key="r">{{ r }}</option></select>
      <button type="button" class="quiet" :aria-label="`移除第 ${i + 1} 位`" @click="f.authors.splice(i, 1)">移除</button>
    </div>
    <button type="button" class="quiet" @click="f.authors.push({ name: '', role: f.authors.length ? '譯' : '著' })">新增作者、譯者或推薦人</button>
  </fieldset>
  <label>出版社<input v-model="f.publisher" :list="`${id}-publishers`" /></label>
  <div class="row">
    <label class="grow">系列<input v-model="f.series" :list="id" /></label>
    <label class="short">集數<input v-model="f.seriesNo" type="number" inputmode="decimal" step="any" min="0" /></label>
  </div>
  <div v-if="hints?.length" class="hints" role="group" aria-label="可能的系列">
    <span class="hint">可能的系列或出版社書系，點一下填入</span>
    <button v-for="h in hints" :key="h.name" type="button" @click="f.series = h.name; f.seriesNo = h.no ?? ''">{{ h.name }}{{ h.no === null ? '' : `（${h.no}）` }}</button>
  </div>
  <datalist v-for="(names, kind) in known" :id="`${id}-${kind}`" :key="kind"><option v-for="n in names" :key="n.name" :value="n.name" :label="n.label" /></datalist>
  <datalist :id="id"><option v-for="s in seriesNames" :key="s" :value="s" /></datalist>
  <div class="row">
    <label class="grow">ISBN<input v-model="f.isbn" inputmode="numeric" :readonly="isbnLocked" /></label>
    <label class="short wide">出版日<input v-model="f.pubDate" /></label>
  </div>
</template>
