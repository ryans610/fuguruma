<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api, type TagRow } from '../api'

const props = defineProps<{ tags: string[]; busy: boolean }>()
const emit = defineEmits<{ change: [tags: string[]]; search: [text: string] }>()
const MAX = 12
const all = ref<TagRow[]>([])
const text = ref('')
onMounted(async () => { all.value = await api.tags().catch(() => []) })
/** 用過的標籤，用越多次的排越前面 */
const others = computed(() => { const q = text.value.trim().toLowerCase(); return all.value.map((t) => t.name).filter((t) => !props.tags.includes(t) && t.toLowerCase().includes(q)).slice(0, MAX) })
function add(tag: string) { if (tag.trim()) emit('change', [...props.tags, tag.trim()]); text.value = '' }
</script>

<template>
  <section class="tags">
    <h2>標籤</h2>
    <ul v-if="tags.length" class="taglist">
      <li v-for="t in tags" :key="t"><button class="link" @click="emit('search', t)">{{ t }}</button>
        <button class="x" :disabled="busy" :aria-label="`拿掉標籤 ${t}`" @click="emit('change', tags.filter((x) => x !== t))"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" /></svg></button></li>
    </ul>
    <form class="row" @submit.prevent="add(text)">
      <input v-model="text" class="grow" maxlength="50" placeholder="新標籤" aria-label="新標籤" enterkeyhint="done" />
      <button :disabled="busy || !text.trim()">加入</button>
    </form>
    <div v-if="others.length" class="taglist" role="group" aria-label="用過的標籤">
      <button v-for="t in others" :key="t" :disabled="busy" :aria-label="`加上標籤 ${t}`" @click="add(t)">＋ {{ t }}</button>
    </div>
  </section>
</template>
