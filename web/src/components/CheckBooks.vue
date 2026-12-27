<script setup lang="ts">
import { computed, ref } from 'vue'
import { api, messageOf, statusLabel, type WorkRow } from '../api'
import { toIsbn13 } from '../isbn'
import { desk } from '../layout'
import { inGroup } from '../sharing'
import { spine } from '../theme'
import PageHeader from './PageHeader.vue'
import Scanner from './Scanner.vue'

/** 先查藏書裡的 ISBN，自己沒有時再比對書名。不能修改，掃過的只留在畫面上。similar 是書名相同但 ISBN 不同的，volumes 是查到的書名沒有寫集數時，自己有的同名集數 */
interface Check { isbn: string; busy: boolean; error: string; title: string | null; works: WorkRow[]; similar: WorkRow[]; volumes: number[] }
const checks = ref<Check[]>([])
const camera = ref(!desk.value)
const typed = ref('')
const wrong = ref('')
const vFocus = { mounted: (el: HTMLElement) => { if (desk.value) el.focus() } }

async function check(isbn: string) {
  checks.value = [{ isbn, busy: true, error: '', title: null, works: [], similar: [], volumes: [] }, ...checks.value.filter((c) => c.isbn !== isbn)]
  const now = checks.value[0]!
  try {
    // 搜尋也會比對書名和說明，只留 ISBN 完全相同的
    now.works = (await api.books({ q: isbn, owner: 'all' })).items.filter((w) => w.editions.some((e) => e.isbn === isbn))
    if (mine(now.works)) return
    const found = await api.similar(isbn)
    now.title = found.title
    now.volumes = found.volumes ?? []
    now.similar = found.items.filter((s) => !now.works.some((w) => w.workId === s.workId))
  } catch (e) { now.error = messageOf(e) } finally { now.busy = false }
}
function submit() {
  const isbn = toIsbn13(typed.value)
  wrong.value = isbn ? '' : 'ISBN 不正確，請再檢查一次。'
  if (!isbn) return
  typed.value = ''
  check(isbn)
}
const last = computed(() => checks.value[0])
const mine = (works: WorkRow[]) => works.some((w) => !w.owner)
const who = (works: WorkRow[]) => [...new Set(works.map((w) => w.owner!.name))].join('、')
function result(c: Check) {
  if (c.error) return c.error
  if (mine(c.works)) return '你已經有了'
  if (mine(c.similar)) return '你可能已經有了'
  if (c.volumes.length) return '你有同名的書，請核對集數'
  if (c.works.length) return `${who(c.works)}有這本`
  if (c.similar.length) return `${who(c.similar)}可能有這本`
  return c.title ? '沒有找到這本' : '沒有這個 ISBN'
}
const place = (w: WorkRow) => [w.series && [w.series, w.seriesNo].filter((x) => x !== null).join(' '), w.editions[0]?.publisherCanonical ?? w.editions[0]?.publisher].filter(Boolean).join('・')
const copies = (w: WorkRow) => w.editions.flatMap((e) => e.copies).map((c) => [c.kind === 'ebook' ? '電子書' : '紙本', c.platform || c.location].filter(Boolean).join(' ')).join('、')
</script>

<template>
  <main class="columns scan">
    <PageHeader title="檢查重複"><RouterLink class="button" to="/scan">回到新增</RouterLink></PageHeader>
    <div>
      <Scanner v-if="camera" @found="check" />
      <p class="status" aria-live="polite">
        <template v-if="!last">{{ camera ? '把書背面的條碼放進框內，可以一直掃。' : '輸入 ISBN，或用條碼槍掃書背面的條碼。' }}</template>
        <span v-else-if="last.busy" class="loading">查詢 {{ last.isbn }}…</span>
        <template v-else>{{ last.isbn }}：{{ result(last) }}</template>
      </p>
      <form class="row" @submit.prevent="submit">
        <input v-model="typed" v-focus class="grow" inputmode="text" autocapitalize="characters" :placeholder="camera ? '或輸入 ISBN' : 'ISBN'" aria-label="ISBN" required />
        <button>檢查</button>
      </form>
      <p v-if="wrong" role="alert">{{ wrong }}</p>
      <button v-if="!camera" @click="camera = true">用相機掃描</button>
    </div>
    <div>
      <ul v-if="checks.length" class="plain checked" aria-label="檢查過的書">
        <li v-for="c in checks" :key="c.isbn" class="card" :class="{ have: mine(c.works), maybe: mine(c.similar) || c.volumes.length }">
          <p class="row"><strong class="grow" :class="{ loading: c.busy }">{{ c.busy ? '查詢中…' : result(c) }}</strong><span class="sub">{{ c.isbn }}</span></p>
          <button v-if="c.error" @click="check(c.isbn)">再試一次</button>
          <p v-if="c.title" class="sub">{{ c.title }}</p>
          <p v-else-if="!c.busy && !c.error && !mine(c.works)" class="sub">各個來源都查不到書名，只比對了 ISBN。</p>
          <p v-if="c.volumes.length">這本的書名沒有寫集數。你已經有第 {{ c.volumes.join('、') }} 集。</p>
          <div v-for="w in [...c.works, ...c.similar]" :key="w.workId" class="book" :style="{ '--spine': spine(w.series ?? w.authors ?? w.title) }">
            <span class="title">{{ w.title }}</span>
            <span v-if="w.authors" class="sub">{{ w.authors }}</span>
            <span v-if="place(w)" class="sub">{{ place(w) }}</span>
            <span class="sub">{{ copies(w) }}</span>
            <span v-if="c.similar.includes(w)" class="sub">書名相同，ISBN 不同</span>
            <span class="side"><span v-if="w.owner" class="owner">{{ w.owner.name }}</span><span class="state" :class="w.status">{{ statusLabel[w.status] }}</span></span>
          </div>
        </li>
      </ul>
      <p class="hint">同一本書的紙本和電子書 ISBN 通常不一樣，所以沒有時會再用書名和集數找。書名先查國圖書目，沒有才查 Google Books 和 Open Library。<template v-if="inGroup">群組成員沒開放的書也不會列出。</template></p>
    </div>
  </main>
</template>
