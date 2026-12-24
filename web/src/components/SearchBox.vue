<script setup lang="ts">
import { ref } from 'vue'

defineProps<{ label: string; placeholder?: string }>()
const text = defineModel<string>({ required: true })
const input = ref<HTMLInputElement>()
function clear() { text.value = ''; input.value?.focus() }
</script>

<template>
  <!-- iPhone 的搜尋框沒有內建清除鈕，所以自己畫，並藏掉電腦瀏覽器內建的那顆 -->
  <div class="search">
    <input ref="input" v-model="text" type="search" :placeholder="placeholder ?? label" :aria-label="label" />
    <button v-if="text" type="button" aria-label="清除" @click="clear"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" /></svg></button>
  </div>
</template>
