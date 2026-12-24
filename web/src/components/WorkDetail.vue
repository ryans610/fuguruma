<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { onBeforeRouteLeave, onBeforeRouteUpdate } from 'vue-router'
import { api, ApiError, groupLabel, messageOf, statusLabel, type EditionDetail, type Status, type WorkDetail } from '../api'
import BookEdit from './BookEdit.vue'
import FullPage from './FullPage.vue'
import TagEditor from './TagEditor.vue'

const props = defineProps<{ id: string }>()
const emit = defineEmits<{ close: []; changed: []; search: [text: string]; link: [work: { workId: string; title: string }] }>()
const work = ref<WorkDetail | null>(null)
const error = ref('')
const busy = ref(false)
const editing = ref('')

async function load() {
  try { work.value = await api.work(props.id) } catch (e) { error.value = e instanceof ApiError && e.status === 404 ? '找不到這本書，可能已經刪除。' : messageOf(e) }
}
onMounted(load)

// 換書、關閉、上一頁和換分頁都會改網址，所以在這裡一起攔
const edits = ref<InstanceType<typeof BookEdit>[]>([])
const mayLeave = () => !edits.value.some((e) => e.changed()) || confirm('修改還沒儲存，要放棄嗎？')
onBeforeRouteUpdate((to, from) => to.query.book === from.query.book || mayLeave())
onBeforeRouteLeave(mayLeave)

const cover = computed(() => work.value?.editions.find((e) => e.coverUrl)?.coverUrl)
const roleLabel = (role: string) => (role === '著' ? '作者' : role === '譯' ? '譯者' : role)
const credits = (e: EditionDetail) => [...new Set(e.authors.map((a) => a.role))].map((role) => ({ role, people: e.authors.filter((a) => a.role === role) }))
const kind = (k: string) => (k === 'ebook' ? '電子書' : '紙本')

async function setStatus(s: Status, finishedOn?: string) {
  const w = work.value!, before = w.status
  w.status = s
  error.value = ''
  try { await api.setStatus(w.workId, s, finishedOn); await load(); emit('changed') } catch (e) { w.status = before; error.value = messageOf(e) }
}
async function act(run: () => Promise<void>, last = false) {
  busy.value = true
  error.value = ''
  try { await run(); emit('changed'); if (last) emit('close'); else await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
function remove(e: EditionDetail) {
  if (confirm(`刪除「${e.title}」${work.value!.editions.length > 1 ? '這個版本' : ''}？這個動作無法復原。`)) act(() => api.deleteBook(e.id), work.value!.editions.length === 1)
}
</script>

<template>
  <FullPage title="詳細資料" dock dismissable @close="emit('close')">
    <p v-if="error" role="alert">{{ error }}</p>
    <p v-if="!work && !error" class="empty">載入中…</p>
    <template v-if="work">
      <img v-if="cover" class="cover" :src="cover" alt="" />
      <div class="segment three" role="radiogroup" aria-label="閱讀狀態">
        <label v-for="(label, s) in statusLabel" :key="s"><input type="radio" name="detail-status" :checked="work.status === s" @change="setStatus(s)" />{{ label }}</label>
      </div>
      <label v-if="work.status === 'finished' && work.finishedOn" class="done">讀完的日期<input type="date" :value="work.finishedOn" required @change="($event.target as HTMLInputElement).value && setStatus('finished', ($event.target as HTMLInputElement).value)" /></label>
      <TagEditor :tags="work.tags" :busy="busy" @change="(tags) => act(() => api.setTags(id, tags))" @search="emit('search', $event)" />
      <section v-for="e in work.editions" :key="e.id" class="card">
        <BookEdit v-if="editing === e.id" ref="edits" :edition="e" @cancel="editing = ''" @saved="editing = ''; act(async () => {})" />
        <template v-else>
        <h2>{{ e.title }}</h2>
        <dl>
          <template v-for="c in credits(e)" :key="c.role">
            <dt>{{ roleLabel(c.role) }}</dt>
            <dd>
              <template v-for="a in c.people" :key="a.name">
                <button class="link" @click="emit('search', a.name)">{{ a.name }}</button>
                <button v-if="a.canonical && a.canonical !== a.name" class="link" @click="emit('search', a.canonical)">{{ a.canonical }}</button>
              </template>
            </dd>
          </template>
          <template v-if="e.publisher">
            <dt>出版社</dt>
            <dd>
              <button class="link" @click="emit('search', e.publisher)">{{ e.publisher }}</button>
              <button v-if="e.publisherCanonical && e.publisherCanonical !== e.publisher" class="link" @click="emit('search', e.publisherCanonical)">{{ e.publisherCanonical }}</button>
            </dd>
          </template>
          <template v-if="e.groupName"><dt>集團</dt><dd><button class="link" @click="emit('search', e.groupName)">{{ groupLabel(e.groupName) }}</button></dd></template>
          <template v-if="e.series.length">
            <dt>系列</dt>
            <dd>
              <template v-for="(s, i) in e.series" :key="s"><span v-if="i" aria-hidden="true">›</span><button class="link" @click="emit('search', s)">{{ s }}</button></template>
              <span v-if="e.seriesNo !== null">第 {{ e.seriesNo }} 集</span>
            </dd>
          </template>
          <template v-if="e.pubDate"><dt>出版日</dt><dd>{{ e.pubDate }}</dd></template>
          <template v-if="e.isbn"><dt>ISBN</dt><dd>{{ e.isbn }}</dd></template>
          <dt>版本</dt>
          <dd><span v-for="(c, i) in e.copies" :key="i">{{ [kind(c.kind), c.platform || c.location].filter(Boolean).join('・') }}</span></dd>
          <template v-if="e.note"><dt>備註</dt><dd>{{ e.note }}</dd></template>
        </dl>
        <div class="row wrap">
          <button @click="editing = e.id">編輯</button>
          <button v-if="work.editions.length > 1" :disabled="busy" @click="act(() => api.splitBook(e.id))">拆開</button>
          <button class="danger" :disabled="busy" @click="remove(e)">{{ work.editions.length > 1 ? '刪除這個版本' : '刪除' }}</button>
        </div>
        </template>
      </section>
      <button v-if="!editing" @click="emit('link', { workId: work.workId, title: work.editions[0]!.title })">和另一個版本連在一起</button>
    </template>
  </FullPage>
</template>
