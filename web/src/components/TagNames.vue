<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { onBeforeRouteLeave } from 'vue-router'
import { api, messageOf, type TagRow } from '../api'
import { mayLeave, useUnsaved } from '../unsaved'
import DockHint from './DockHint.vue'
import FullPage from './FullPage.vue'

const list = ref<TagRow[] | null>(null)
const editing = ref('')
const name = ref('')
const error = ref('')
const busy = ref(false)
async function load() { try { list.value = await api.tags() } catch (e) { error.value = messageOf(e) } }
onMounted(load)
const same = computed(() => name.value.trim() !== editing.value && list.value?.some((t) => t.name === name.value.trim()))

useUnsaved(() => name.value !== editing.value)
onBeforeRouteLeave(() => mayLeave())   // 每次都要是新的函式：路由用函式本身登記，共用的話前一個元件卸載時會一起移除
function close() { if (mayLeave()) name.value = editing.value = '' }
function edit(t: TagRow) { if (!mayLeave()) return; error.value = ''; name.value = editing.value = t.name }
async function save(to: string | null) {
  busy.value = true
  error.value = ''
  try { await api.renameTag(editing.value, to); name.value = editing.value = ''; await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
function remove() { if (confirm(`刪除標籤「${editing.value}」？書不會被刪除。`)) save(null) }
</script>

<template>
  <p class="hint">在書的詳細資料裡加標籤。這裡可以改名或刪除，改成已經有的名稱就會合併。</p>
  <p v-if="error && !editing" role="alert">{{ error }}</p>
  <p v-if="!list && !error" class="empty loading">載入中…</p>
  <p v-if="list && !list.length" class="empty">還沒有任何標籤。</p>
  <ul v-if="list?.length" class="plain entries">
    <li v-for="t in list" :key="t.name"><button :aria-current="editing === t.name ? 'true' : undefined" @click="edit(t)"><strong>{{ t.name }}</strong><span class="sub">{{ t.count }} 本</span></button></li>
  </ul>
  <FullPage v-if="editing" title="編輯標籤" dock dismissable @close="close">
    <form @submit.prevent="save(name.trim())">
      <label>標籤名稱<input v-model="name" maxlength="50" pattern=".*\S.*" required /></label>
      <p v-if="same" class="notice">已經有「{{ name.trim() }}」，儲存後兩個標籤會合併。</p>
      <p v-if="error" role="alert">{{ error }}</p>
      <div class="row actions">
        <button type="button" class="danger" :disabled="busy" @click="remove">刪除標籤</button>
        <button class="primary grow" :disabled="busy" :aria-busy="busy">儲存</button>
      </div>
    </form>
  </FullPage>
  <DockHint v-else><p>點一個標籤，在這裡改名或刪除。</p></DockHint>
</template>
