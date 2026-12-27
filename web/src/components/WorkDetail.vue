<script setup lang="ts">
import { computed, inject, onMounted, ref, type Ref } from 'vue'
import { onBeforeRouteLeave, onBeforeRouteUpdate, useRoute, useRouter } from 'vue-router'
import { api, ApiError, groupLabel, isUploaded, messageOf, statusLabel, toShare, type CopyDetail, type EditionDetail, type Share, type Status, type WorkDetail } from '../api'
import { fromQuery, noQuery, toQuery, type Organize } from '../organize'
import { inGroup } from '../sharing'
import { mayLeave } from '../unsaved'
import AliasEditor from './AliasEditor.vue'
import BookEdit from './BookEdit.vue'
import CoverInput from './CoverInput.vue'
import FullPage from './FullPage.vue'
import OrganizeButton from './OrganizeButton.vue'
import OrganizePanel from './OrganizePanel.vue'
import ShareSelect from './ShareSelect.vue'
import TagEditor from './TagEditor.vue'

const props = defineProps<{ id: string }>()
const emit = defineEmits<{ close: []; changed: []; search: [text: string]; link: [work: { workId: string; title: string }] }>()
const work = ref<WorkDetail | null>(null)
const error = ref('')
const busy = ref(false)
const editing = ref('')
/** 編輯書的時候不開，兩邊都有沒存的修改會分不清楚 */
const canOrganize = computed(() => !work.value?.owner && !editing.value)

async function load() {
  try { work.value = await api.work(props.id) } catch (e) { error.value = e instanceof ApiError && e.status === 404 ? '找不到這本書，可能已經刪除。' : messageOf(e) }
}
onMounted(load)

// 換書、關閉、上一頁和換分頁都會改網址，所以在這裡一起攔
onBeforeRouteUpdate((to, from) => {
  const asked = closing
  closing = false
  return asked || (to.query.book === from.query.book && (!from.query.edit || to.query.edit === from.query.edit)) || mayLeave()
})
onBeforeRouteLeave(() => mayLeave())   // 每次都要是新的函式：路由用函式本身登記，共用的話前一個元件卸載時會一起移除

// 整理畫面蓋在詳細資料上面
const route = useRoute()
const router = useRouter()
const isAdmin = inject<Ref<boolean>>('isAdmin')!
const organizing = computed(() => (work.value && !work.value.owner ? fromQuery(route.query) : null))
let closing = false   // 已經問過或存好了，換網址時不用再問
const organize = (kind: Organize['kind'], name: string, up = 0) => router.push({ query: { ...route.query, ...toQuery({ kind, name, up }) } })
function closeOrganize() {
  closing = true
  if (router.options.history.state.back) router.back()
  else router.replace({ query: { ...route.query, ...noQuery } })
}
/** 同名的主系列和系列只列一次，整理時開書所在的那個 */
const seriesPath = (e: EditionDetail) => e.series.map((name, i) => ({ name, up: e.series.length - 1 - i })).filter((x, i) => x.name !== e.series[i + 1])

const several = computed(() => (work.value?.editions.length ?? 0) > 1)
/** 看得到的每一張封面。同一個 ISBN 只有一本時封面跟著版本，有好幾本時每一本都可以有自己的，沒有就共用版本的 */
const shown = (e: EditionDetail, c: CopyDetail) => c.coverUrl ?? e.coverUrl
/** 封面存在哪裡：版本或某一本 */
const holder = (e: EditionDetail, c: CopyDetail) => (c.coverUrl ? `copies/${c.id}` : `books/${e.id}`)
const canChoose = computed(() => !work.value?.owner && new Set(work.value?.editions.flatMap((e) => e.copies.map((c) => shown(e, c))).filter(Boolean)).size > 1)
const inUse = (e: EditionDetail, c: CopyDetail) => canChoose.value && shown(e, c) === work.value!.coverUrl
const one = computed(() => { const e = work.value?.editions; return e?.length === 1 && e[0]!.copies.length === 1 ? shown(e[0]!, e[0]!.copies[0]!) : null })
const roleLabel = (role: string) => (role === '著' ? '作者' : role === '譯' ? '譯者' : role)
const credits = (e: EditionDetail) => [...new Set(e.authors.map((a) => a.role))].map((role) => ({ role, people: e.authors.filter((a) => a.role === role) }))
const describe = (c: CopyDetail) => [c.kind === 'ebook' ? '電子書' : '紙本', c.platform || c.location, c.note].filter(Boolean).join('・')

const shareHint = computed(() => {
  const s = work.value?.share
  if (!s) return ''
  const now = `目前${s.shared ? '開放' : '不開放'}`
  return s.source === 'book' ? '這本書自己的設定，優先於系列、作者、出版社和你的預設。' : s.source === 'rule' ? `${now}，照系列、作者或出版社的設定。` : `${now}，照你的預設。`
})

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
  if (confirm(`刪除「${e.title}」${several.value ? '這個版本' : ''}？這個動作無法復原。`)) act(() => api.deleteBook(e.id), work.value!.editions.length === 1)
}
</script>

<template>
  <FullPage title="詳細資料" dock dismissable @close="emit('close')">
    <p v-if="error" role="alert">{{ error }}</p>
    <p v-if="!work && !error" class="empty loading">載入中…</p>
    <template v-if="work">
      <img v-if="one" class="cover" :src="one" alt="" />
      <p v-if="work.owner" class="notice">{{ work.owner.name }}的書，只能看。</p>
      <template v-if="work.owner">
        <dl>
          <dt>閱讀狀態</dt><dd>{{ statusLabel[work.status] }}<template v-if="work.finishedOn">（{{ work.finishedOn }}）</template></dd>
          <template v-if="work.aliases.length"><dt>書名的別名</dt><dd><span v-for="a in work.aliases" :key="a">{{ a }}</span></dd></template>
          <template v-if="work.tags.length"><dt>標籤</dt><dd><button v-for="t in work.tags" :key="t" class="link" @click="emit('search', t)">{{ t }}</button></dd></template>
        </dl>
      </template>
      <template v-else>
      <div class="segment three" role="radiogroup" aria-label="閱讀狀態">
        <label v-for="(label, s) in statusLabel" :key="s"><input type="radio" name="detail-status" :checked="work.status === s" @change="setStatus(s)" />{{ label }}</label>
      </div>
      <label v-if="work.status === 'finished' && work.finishedOn" class="done">讀完的日期<input type="date" :value="work.finishedOn" required @change="($event.target as HTMLInputElement).value && setStatus('finished', ($event.target as HTMLInputElement).value)" /></label>
      <TagEditor :tags="work.tags" :busy="busy" searchable @change="(tags) => act(() => api.setTags(id, tags))" @search="emit('search', $event)" />
      <AliasEditor :aliases="work.aliases" :busy="busy" @change="(aliases) => act(() => api.setAliases(id, aliases))" @swap="(alias) => act(() => api.swapTitle(id, alias))" />
      <ShareSelect v-if="inGroup && work.share" :model-value="toShare(work.share.setting)" :hint="shareHint" :disabled="busy" @update:model-value="(s: Share) => act(() => api.setShare(id, s))" />
      </template>
      <section v-for="e in work.editions" :key="e.id" class="card">
        <BookEdit v-if="editing === e.id" :edition="e" @cancel="editing = ''" @saved="editing = ''; act(async () => {})" />
        <template v-else>
        <div class="edition"><img v-if="several && e.copies.length === 1 && shown(e, e.copies[0]!)" class="cover" :src="shown(e, e.copies[0]!)!" alt="" /><h2>{{ e.title }}</h2></div>
        <p v-if="e.copies.length === 1 && inUse(e, e.copies[0]!)" class="hint">清單和封面牆用這張封面。</p>
        <dl>
          <template v-for="c in credits(e)" :key="c.role">
            <dt>{{ roleLabel(c.role) }}</dt>
            <dd>
              <template v-for="a in c.people" :key="a.name">
                <button class="link" @click="emit('search', a.name)">{{ a.name }}</button>
                <button v-if="a.canonical && a.canonical !== a.name" class="link" @click="emit('search', a.canonical)">{{ a.canonical }}</button>
                <OrganizeButton v-if="canOrganize" :name="a.name" @click="organize('author', a.name)" />
              </template>
            </dd>
          </template>
          <template v-if="e.publisher">
            <dt>出版社</dt>
            <dd>
              <button class="link" @click="emit('search', e.publisher)">{{ e.publisher }}</button>
              <button v-if="e.publisherCanonical && e.publisherCanonical !== e.publisher" class="link" @click="emit('search', e.publisherCanonical)">{{ e.publisherCanonical }}</button>
              <OrganizeButton v-if="canOrganize" :name="e.publisher" @click="organize('publisher', e.publisher)" />
            </dd>
          </template>
          <template v-if="e.groupName"><dt>集團</dt><dd><button class="link" @click="emit('search', e.groupName)">{{ groupLabel(e.groupName) }}</button><OrganizeButton v-if="canOrganize && isAdmin && e.publisher" :name="groupLabel(e.groupName)" @click="organize('group', e.publisher)" /></dd></template>
          <template v-if="e.series.length">
            <dt>系列</dt>
            <dd>
              <template v-for="(s, i) in seriesPath(e)" :key="i"><span v-if="i" aria-hidden="true">›</span><button class="link" @click="emit('search', s.name)">{{ s.name }}</button><OrganizeButton v-if="canOrganize" :name="s.name" @click="organize('series', e.series.at(-1)!, s.up)" /></template>
              <span v-if="e.seriesNo !== null">第 {{ e.seriesNo }} 集</span>
            </dd>
          </template>
          <template v-if="e.pubDate"><dt>出版日</dt><dd>{{ e.pubDate }}</dd></template>
          <template v-if="e.isbn"><dt>ISBN</dt><dd>{{ e.isbn }}</dd></template>
          <template v-if="e.copies.length === 1"><dt>版本</dt><dd>{{ describe(e.copies[0]!) }}</dd></template>
          <template v-if="e.note"><dt>備註</dt><dd>{{ e.note }}</dd></template>
        </dl>
        <ul v-if="e.copies.length > 1" class="plain copies" aria-label="同一個 ISBN 的每一本">
          <li v-for="c in e.copies" :key="c.id">
            <img v-if="shown(e, c)" class="cover" :src="shown(e, c)!" alt="" />
            <div>
              <p>{{ describe(c) }}</p>
              <p v-if="inUse(e, c)" class="hint">清單和封面牆用這張封面。</p>
              <div v-if="!work.owner" class="row wrap">
                <CoverInput :label="shown(e, c) ? '換這本的封面' : '上傳這本的封面'" :disabled="busy" @pick="(image) => act(async () => { await api.uploadCover(`copies/${c.id}`, image) })" @error="error = $event" />
                <button v-if="canChoose && shown(e, c) && !inUse(e, c)" :disabled="busy" @click="act(() => api.useCover(holder(e, c)))">清單改用這張封面</button>
                <button v-if="c.coverUrl" :disabled="busy" @click="act(() => api.removeCover(`copies/${c.id}`))">{{ e.coverUrl ? '改回共用的封面' : '移除這本的封面' }}</button>
              </div>
            </div>
          </li>
        </ul>
        <div v-if="!work.owner" class="row wrap">
          <button @click="editing = e.id">編輯</button>
          <template v-if="e.copies.length === 1">
            <CoverInput :label="shown(e, e.copies[0]!) ? '換封面' : '上傳封面'" :disabled="busy" @pick="(image) => act(async () => { await api.uploadCover(holder(e, e.copies[0]!), image) })" @error="error = $event" />
            <button v-if="canChoose && shown(e, e.copies[0]!) && !inUse(e, e.copies[0]!)" :disabled="busy" @click="act(() => api.useCover(holder(e, e.copies[0]!)))">清單改用這張封面</button>
            <button v-if="isUploaded(shown(e, e.copies[0]!))" :disabled="busy" @click="act(() => api.removeCover(holder(e, e.copies[0]!)))">移除上傳的封面</button>
          </template>
          <button v-else-if="isUploaded(e.coverUrl)" :disabled="busy" @click="act(() => api.removeCover(`books/${e.id}`))">移除共用的封面</button>
          <button v-if="several" :disabled="busy" @click="act(() => api.splitBook(e.id))">拆開</button>
          <button class="danger" :disabled="busy" @click="remove(e)">{{ several ? '刪除這個版本' : '刪除' }}</button>
        </div>
        </template>
      </section>
      <button v-if="!editing && !work.owner" @click="emit('link', { workId: work.workId, title: work.editions[0]!.title })">和另一個版本連在一起</button>
    </template>
  </FullPage>
  <OrganizePanel v-if="organizing" :key="`${organizing.kind}/${organizing.name}/${organizing.up}`" :target="organizing" @close="closeOrganize" @saved="closeOrganize(); act(async () => {})" />
</template>
