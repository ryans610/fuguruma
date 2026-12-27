<script setup lang="ts">
import { nextTick, ref } from 'vue'
import { useRoute } from 'vue-router'
import { api, messageOf, type Lookup, type Suggestion } from '../api'
import CheckBooks from '../components/CheckBooks.vue'
import PageHeader from '../components/PageHeader.vue'
import Scanner from '../components/Scanner.vue'
import BookForm from '../components/BookForm.vue'
import { desk, size } from '../layout'

const route = useRoute()
const camera = ref(!desk.value)   // 電腦多半用打的或條碼槍，按了才開相機
const vFocus = { mounted: (el: HTMLElement) => { if (desk.value) el.focus() } }
const current = ref<Lookup | null>(null)
const looking = ref('')
const error = ref('')
const typed = ref('')
const added = ref<string[]>([])
const similar = ref<Suggestion[]>([])

async function find(isbn: string) {
  if (current.value || looking.value) return   // 先處理完眼前這本
  looking.value = isbn
  error.value = ''
  similar.value = []
  try {
    current.value = await api.lookup(isbn)
    typed.value = ''
    await nextTick()
    if (size.value !== 'wide') document.querySelector('.card')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  } catch (e) { error.value = messageOf(e) } finally { looking.value = '' }
}
const blank = () => (current.value = { isbn: '', owned: null, ownedKinds: [], info: null })
async function link(s: Suggestion) {
  try { await api.linkWorks([s.workA, s.workB]); similar.value = [] } catch (e) { error.value = messageOf(e) }
}
function saved(title: string, _work: string, found: Suggestion[], warning: string) {
  error.value = warning
  added.value.unshift(title)
  similar.value = found
  current.value = null
  scrollTo({ top: 0, behavior: 'smooth' })
}
</script>

<template>
  <CheckBooks v-if="route.query.check" />
  <main v-else class="columns scan">
    <PageHeader :title="desk ? '新增' : '掃描'"><RouterLink class="button" to="/scan?check=1">只檢查重複</RouterLink></PageHeader>
    <div>
      <Scanner v-if="camera" @found="find" />
      <p class="status" aria-live="polite">
        <span v-if="looking" class="loading">查詢 {{ looking }}…</span>
        <template v-else-if="current">確認後儲存，就能{{ camera ? '掃' : '加' }}下一本。</template>
        <template v-else-if="added.length">已加入「{{ added[0] }}」，這次共 {{ added.length }} 本。</template>
        <template v-else-if="camera">把書背面的條碼放進框內。</template>
        <template v-else>輸入 ISBN，或用條碼槍掃書背面的條碼。</template>
      </p>
      <p v-if="error" role="alert">{{ error }}</p>
      <div v-for="s in similar" :key="s.workA + s.workB" class="notice suggest">
        <span>你也有「{{ s.titleA }}」<span class="sub">{{ s.infoA }}</span>，是同一本書嗎？</span>
        <button @click="link(s)">連在一起</button><button class="quiet" @click="similar = similar.filter((x) => x !== s)">不是</button>
      </div>
      <template v-if="!current">
        <form class="row" @submit.prevent="find(typed.trim())">
          <input v-model="typed" v-focus class="grow" inputmode="text" autocapitalize="characters" :placeholder="camera ? '或輸入 ISBN' : 'ISBN'" aria-label="ISBN" required />
          <button :disabled="!!looking">查詢</button>
        </form>
        <button v-if="!camera" @click="camera = true">用相機掃描</button>
        <button class="quiet" @click="blank">沒有 ISBN，直接手動新增</button>
      </template>
    </div>
    <div>
      <BookForm v-if="current" :key="current.isbn" :isbn="current.isbn" :info="current.info" :owned-kinds="current.ownedKinds"
        :owned-title="current.owned?.title" :peers="current.peers" @saved="saved" @cancel="current = null" />
      <p v-else-if="size === 'wide'" class="empty">查到的書會出現在這裡，確認後加入藏書。</p>
    </div>
  </main>
</template>
