<script setup lang="ts">
import { nextTick, ref } from 'vue'
import { api, messageOf, type Lookup, type Suggestion } from '../api'
import PageHeader from '../components/PageHeader.vue'
import Scanner from '../components/Scanner.vue'
import BookForm from '../components/BookForm.vue'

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
    document.querySelector('.card')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  } catch (e) { error.value = messageOf(e) } finally { looking.value = '' }
}
const blank = () => (current.value = { isbn: '', owned: null, ownedKinds: [], info: null })
async function link(s: Suggestion) {
  try { await api.linkWorks([s.workA, s.workB]); similar.value = [] } catch (e) { error.value = messageOf(e) }
}
function saved(title: string, _work: string, found: Suggestion[]) {
  added.value.unshift(title)
  similar.value = found
  current.value = null
  scrollTo({ top: 0, behavior: 'smooth' })
}
</script>

<template>
  <main>
    <PageHeader title="掃描" />
    <Scanner @found="find" />
    <p class="status" aria-live="polite">
      <template v-if="looking">查詢 {{ looking }}…</template>
      <template v-else-if="current">確認後儲存，就能掃下一本。</template>
      <template v-else-if="added.length">已加入「{{ added[0] }}」，這次共 {{ added.length }} 本。</template>
      <template v-else>把書背面的條碼放進框內。</template>
    </p>
    <p v-if="error" role="alert">{{ error }}</p>
    <div v-for="s in similar" :key="s.workA + s.workB" class="notice suggest">
      <span>你也有「{{ s.titleA }}」<span class="sub">{{ s.infoA }}</span>，是同一本書嗎？</span>
      <button @click="link(s)">連在一起</button><button class="quiet" @click="similar = similar.filter((x) => x !== s)">不是</button>
    </div>
    <BookForm v-if="current" :key="current.isbn" :isbn="current.isbn" :info="current.info" :owned-kinds="current.ownedKinds"
      :owned-title="current.owned?.title" @saved="saved" @cancel="current = null" />
    <form v-else class="row" @submit.prevent="find(typed.trim())">
      <input v-model="typed" class="grow" inputmode="text" autocapitalize="characters" placeholder="或輸入 ISBN" aria-label="ISBN" required />
      <button :disabled="!!looking">查詢</button>
    </form>
    <button v-if="!current" class="quiet" @click="blank">沒有 ISBN，直接手動新增</button>
  </main>
</template>
