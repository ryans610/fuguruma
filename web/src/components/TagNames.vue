<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api, messageOf, type TagRow } from '../api'
import FullPage from './FullPage.vue'

const list = ref<TagRow[] | null>(null)
const editing = ref('')
const name = ref('')
const error = ref('')
const busy = ref(false)
async function load() { try { list.value = await api.tags() } catch (e) { error.value = messageOf(e) } }
onMounted(load)
const same = computed(() => name.value.trim() !== editing.value && list.value?.some((t) => t.name === name.value.trim()))

function edit(t: TagRow) { error.value = ''; name.value = editing.value = t.name }
async function save(to: string | null) {
  busy.value = true
  error.value = ''
  try { await api.renameTag(editing.value, to); editing.value = ''; await load() } catch (e) { error.value = messageOf(e) } finally { busy.value = false }
}
function remove() { if (confirm(`刪除標籤「${editing.value}」？書不會被刪除。`)) save(null) }
</script>

<template>
  <p class="hint">在書的詳細資料裡加標籤。這裡可以改名或刪除，改成已經有的名稱就會合併。</p>
  <p v-if="error && !editing" role="alert">{{ error }}</p>
  <p v-if="list && !list.length" class="empty">還沒有任何標籤。</p>
  <ul v-if="list?.length" class="plain entries">
    <li v-for="t in list" :key="t.name"><button @click="edit(t)"><strong>{{ t.name }}</strong><span class="sub">{{ t.count }} 本</span></button></li>
  </ul>
  <FullPage v-if="editing" title="編輯標籤" @close="editing = ''">
    <form @submit.prevent="save(name.trim())">
      <label>標籤名稱<input v-model="name" maxlength="50" pattern=".*\S.*" required /></label>
      <p v-if="same" class="notice">已經有「{{ name.trim() }}」，儲存後兩個標籤會合併。</p>
      <p v-if="error" role="alert">{{ error }}</p>
      <div class="row actions">
        <button type="button" class="danger" :disabled="busy" @click="remove">刪除標籤</button>
        <button class="primary grow" :disabled="busy">儲存</button>
      </div>
    </form>
  </FullPage>
</template>
