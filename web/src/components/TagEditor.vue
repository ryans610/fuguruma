<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api, cleanTag, type TagRow } from '../api'
import { onEnter } from '../keys'

/** hint：依書目猜的分類，只是建議。searchable：點標籤會搜尋。新增書時標籤還沒存，不能搜尋 */
const props = defineProps<{ tags: string[]; busy?: boolean; searchable?: boolean; hint?: string }>()
const emit = defineEmits<{ change: [tags: string[]]; search: [text: string] }>()
const MAX = 12
const all = ref<TagRow[]>([])
/** 打好但還沒按加入的字，新增書時由外層一起存 */
const text = defineModel<string>('text', { default: '' })
onMounted(async () => { all.value = await api.tags().catch(() => []) })
/** 用過的標籤，用越多次的排越前面 */
const others = computed(() => { const q = text.value.trim().toLowerCase(); return all.value.map((t) => t.name).filter((t) => !props.tags.includes(t) && t !== props.hint && t.toLowerCase().includes(q)).slice(0, MAX) })
function add(tag: string) {
  const t = cleanTag(tag)
  if (t && !props.tags.includes(t)) emit('change', [...props.tags, t])
  text.value = ''
}
// 不用 <form>，因為會放在新增書的表單裡面
const enter = (e: KeyboardEvent) => onEnter(e, () => { if (!props.busy) add(text.value) })
</script>

<template>
  <section class="tags">
    <h2>標籤</h2>
    <ul v-if="tags.length" class="taglist">
      <li v-for="t in tags" :key="t"><button v-if="searchable" type="button" class="link" @click="emit('search', t)">{{ t }}</button><span v-else>{{ t }}</span>
        <button type="button" class="x" :disabled="busy" :aria-label="`拿掉標籤 ${t}`" @click="emit('change', tags.filter((x) => x !== t))"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" /></svg></button></li>
    </ul>
    <div class="row">
      <input v-model="text" class="grow" maxlength="50" placeholder="新標籤" aria-label="新標籤" enterkeyhint="done" @keydown.enter="enter" />
      <button type="button" :disabled="busy || !text.trim()" @click="add(text)">加入</button>
    </div>
    <div v-if="hint && !tags.includes(hint)" class="taglist" role="group" aria-label="建議的標籤">
      <span class="hint">建議</span><button type="button" :disabled="busy" :aria-label="`加上標籤 ${hint}`" @click="add(hint)">＋ {{ hint }}</button>
    </div>
    <div v-if="others.length" class="taglist" role="group" aria-label="用過的標籤">
      <button v-for="t in others" type="button" :key="t" :disabled="busy" :aria-label="`加上標籤 ${t}`" @click="add(t)">＋ {{ t }}</button>
    </div>
  </section>
</template>
