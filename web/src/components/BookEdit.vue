<script setup lang="ts">
import { ref } from 'vue'
import { api, messageOf, platforms, type EditionDetail } from '../api'
import { useUnsaved } from '../unsaved'
import BookFields from './BookFields.vue'

const props = defineProps<{ edition: EditionDetail }>()
const emit = defineEmits<{ saved: []; cancel: [] }>()
const e = props.edition
const f = ref({
  title: e.title, authors: e.authors.map(({ name, role }) => ({ name, role })), publisher: e.publisher ?? '', series: e.series.at(-1) ?? '',
  seriesNo: (e.seriesNo ?? '') as string | number, isbn: e.isbn ?? '', pubDate: e.pubDate, note: e.note, copies: e.copies.map((c) => ({ ...c })),
})
const original = JSON.stringify(f.value)
useUnsaved(() => JSON.stringify(f.value) !== original)
const busy = ref(false)
const error = ref('')

async function save() {
  const b = f.value
  busy.value = true
  error.value = ''
  try {
    await api.editBook(e.id, { ...b, authors: b.authors.filter((a) => a.name.trim()), seriesNo: b.seriesNo === '' ? null : Number(b.seriesNo),
      copies: b.copies.map((c) => ({ ...c, platform: c.kind === 'ebook' ? c.platform : '', location: c.kind === 'paper' ? c.location : '' })) })
    emit('saved')
  } catch (x) { error.value = messageOf(x) } finally { busy.value = false }
}
</script>

<template>
  <form @submit.prevent="save">
    <label>書名<input v-model="f.title" pattern=".*\S.*" required /></label>
    <BookFields v-model="f" />
    <label>備註（同一個 ISBN 共用）<textarea v-model="f.note" rows="2" /></label>
    <fieldset>
      <legend>紙本和電子書</legend>
      <div v-for="(c, i) in f.copies" :key="i" class="copy">
        <div class="row">
          <select v-model="c.kind" :aria-label="`第 ${i + 1} 個的種類`"><option value="paper">紙本</option><option value="ebook">電子書</option></select>
          <input v-if="c.kind === 'paper'" v-model="c.location" class="grow" placeholder="放在哪裡" :aria-label="`第 ${i + 1} 個放在哪裡`" />
          <input v-else v-model="c.platform" class="grow" placeholder="平台" list="edit-platforms" :aria-label="`第 ${i + 1} 個的平台`" />
          <button v-if="f.copies.length > 1" type="button" class="quiet" :aria-label="`移除第 ${i + 1} 個`" @click="f.copies.splice(i, 1)">移除</button>
        </div>
        <input v-model="c.note" placeholder="這本的說明，例如錯印版" :aria-label="`第 ${i + 1} 個的說明`" />
      </div>
      <datalist id="edit-platforms"><option v-for="p in platforms" :key="p" :value="p" /></datalist>
      <button type="button" class="quiet" @click="f.copies.push({ kind: 'paper', platform: '', location: '', note: '' })">再加一個</button>
    </fieldset>
    <p v-if="error" role="alert">{{ error }}</p>
    <div class="row actions">
      <button type="button" @click="emit('cancel')">取消</button>
      <button class="primary grow" :disabled="busy" :aria-busy="busy">{{ busy ? '儲存中…' : '儲存' }}</button>
    </div>
  </form>
</template>
