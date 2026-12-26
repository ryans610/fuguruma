<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { api, messageOf, type Suggestion } from '../api'
import DockHint from './DockHint.vue'

const list = ref<Suggestion[] | null>(null)
const error = ref('')
const busy = ref(false)
async function load() { try { list.value = await api.suggestions() } catch (e) { error.value = messageOf(e) } }
onMounted(load)
async function link(s: Suggestion) {
  busy.value = true
  error.value = ''
  try { await api.linkWorks([s.workA, s.workB]); await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
</script>

<template>
  <p class="hint">書名和作者相近的版本會列在這裡。連在一起後共用閱讀狀態，之後也能在藏書頁拆開。</p>
  <p v-if="error" role="alert">{{ error }}</p>
  <p v-if="!list && !error" class="empty loading">載入中…</p>
  <p v-if="list && !list.length" class="empty">目前沒有找到相近的版本。藏書頁點開一本書，也可以自己連。</p>
  <ul v-if="list?.length" class="plain pairs">
    <li v-for="s in list" :key="s.workA + s.workB">
      <span><strong>{{ s.titleA }}</strong><span class="sub">{{ s.infoA }}</span></span>
      <span><strong>{{ s.titleB }}</strong><span class="sub">{{ s.infoB }}</span></span>
      <button :disabled="busy" @click="link(s)">是同一本</button>
    </li>
  </ul>
  <DockHint><p>確定是同一本書，再按「是同一本」。</p></DockHint>
</template>
