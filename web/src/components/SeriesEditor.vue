<script setup lang="ts">
import { computed, reactive, ref } from 'vue'
import { api, messageOf, toShare, type Edit, type SeriesRow, type Share } from '../api'
import { onEnter } from '../keys'
import { inGroup } from '../sharing'
import GroupEditor from './GroupEditor.vue'
import ShareSelect from './ShareSelect.vue'

/** 編輯一個系列。整理頁和詳細資料共用 */
const props = defineProps<{ all: SeriesRow[]; series: SeriesRow; bare?: boolean }>()
const emit = defineEmits<{ close: []; saved: [] }>()

const parent = ref(props.series.parentId ?? '')
const dropped = reactive(new Set<string>())   // 要拿掉的別名
const typed = reactive(new Set<string>())   // 新加的別名
const alias = ref('')
const share = ref<Share>(toShare(props.series.shared))
const busy = ref(false)
const error = ref('')

const byId = computed(() => new Map(props.all.map((s) => [s.id, s])))
const childrenOf = (id: string) => props.all.filter((s) => s.parentId === id)
const below = (id: string): SeriesRow[] => childrenOf(id).flatMap((s) => [s, ...below(s.id)])
const members = computed(() => childrenOf(props.series.id))
/** 不能選自己和底下的當上層，也不能把自己的上層加進來，否則會繞成一圈 */
const parents = computed(() => { const no = new Set([props.series.id, ...below(props.series.id).map((x) => x.id)]); const mains = new Set(props.all.filter((x) => x.isMain).map((x) => x.name)); return props.all.filter((x) => !no.has(x.id) && (x.isMain || !mains.has(x.name))) })
const candidates = computed(() => {
  const no = new Set([props.series.id, ...members.value.map((m) => m.id)])
  for (let at = parent.value; at && !no.has(at); at = byId.value.get(at)?.parentId ?? '') no.add(at)
  return props.all.filter((x) => !no.has(x.id)).map((x) => { const up = byId.value.get(x.parentId ?? '')?.name; return { ...x, sub: up && `目前在「${up}」底下` } })
})
const touched = computed(() => parent.value !== (props.series.parentId ?? '') || dropped.size > 0 || typed.size > 0 || !!alias.value.trim() || share.value !== toShare(props.series.shared))

function addAlias() { const a = alias.value.trim(); if (a && !props.series.aliases.includes(a)) typed.add(a); alias.value = '' }
function save({ name, add, remove }: Edit) {
  addAlias()   // 打好但忘了按加入的也算
  return api.editSeries(props.series.id, { name, add, remove, parentId: parent.value || null, addAliases: [...typed], removeAliases: [...dropped], share: share.value })
}
async function remove() {
  if (!confirm(`刪除「${props.series.name}」？這個系列沒有書。`)) return
  busy.value = true
  error.value = ''
  try { await api.deleteSeries(props.series.id); emit('saved') } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
</script>

<template>
  <GroupEditor :bare="bare" :touched="touched" title="編輯系列" :name="series.name" name-label="系列名稱" :members="members" member-label="底下的系列" :candidates="candidates" :save="save" @close="emit('close')" @saved="emit('saved')">
    <label>上層系列<select v-model="parent"><option value="">沒有</option><option v-for="p in parents" :key="p.id" :value="p.id">{{ p.name }}</option></select></label>
    <ShareSelect v-if="inGroup" v-model="share" hint="以後加進這個系列的書也算，底下沒有另外設定的系列也一樣。單獨設定過的書照書的設定，作者或出版社設成不開放的書不會開放。" />
    <section>
      <h2>別名</h2>
      <p class="hint">合併進來的名稱也在這裡。用別名搜尋得到，匯入或新增書時遇到這些名稱，會歸到這個系列。</p>
      <ul v-if="series.aliases.length || typed.size" class="plain pick">
        <li v-for="a in series.aliases" :key="a"><span :class="{ gone: dropped.has(a) }">{{ a }}</span>
          <button v-if="dropped.has(a)" type="button" class="quiet" :aria-label="`復原 ${a}`" @click="dropped.delete(a)">復原</button>
          <button v-else type="button" class="quiet danger" :aria-label="`移除 ${a}`" @click="dropped.add(a)">移除</button></li>
        <li v-for="a in typed" :key="a"><span>{{ a }}<span class="sub">（新加入）</span></span><button type="button" class="quiet danger" :aria-label="`移除 ${a}`" @click="typed.delete(a)">移除</button></li>
      </ul>
      <div class="row">
        <input v-model="alias" class="grow" maxlength="100" placeholder="新別名" aria-label="新別名" enterkeyhint="done" @keydown.enter="onEnter($event, addAlias)" />
        <button type="button" :disabled="!alias.trim()" @click="addAlias">加入</button>
      </div>
    </section>
    <p v-if="error" role="alert">{{ error }}</p>
    <button v-if="!series.count && !members.length" type="button" class="quiet danger" :disabled="busy" @click="remove">刪除這個系列</button>
  </GroupEditor>
</template>
