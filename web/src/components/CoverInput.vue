<script setup lang="ts">
import { ref } from 'vue'
import { messageOf } from '../api'
import { shrink } from '../cover'

/** 選一張圖片，縮小後交給外層。手機上可以直接拍照 */
defineProps<{ label: string; disabled?: boolean }>()
const emit = defineEmits<{ pick: [image: Blob]; error: [message: string] }>()
const busy = ref(false)
async function pick(e: Event) {
  const input = e.target as HTMLInputElement, file = input.files?.[0]
  input.value = ''   // 再選同一張也要有反應
  if (!file) return
  busy.value = true
  try { emit('pick', await shrink(file)) } catch (x) { emit('error', messageOf(x)) } finally { busy.value = false }
}
</script>

<template>
  <label class="button file" :class="{ off: disabled || busy }" :aria-busy="busy">{{ label }}<input type="file" class="sr" accept="image/*" :disabled="disabled || busy" @change="pick" /></label>
</template>
