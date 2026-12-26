<script setup lang="ts">
import { useId } from 'vue'
import type { Share } from '../api'

/** 要不要開放給群組。hint 說明沒有設定時照什麼 */
defineProps<{ hint: string; disabled?: boolean }>()
const share = defineModel<Share>({ required: true })
const name = useId()
const labels: Record<Share, string> = { default: '沒有設定', open: '開放', closed: '不開放' }
</script>

<template>
  <section class="share">
    <h2>開放給群組</h2>
    <div class="segment three" role="radiogroup" aria-label="開放給群組">
      <label v-for="(label, s) in labels" :key="s"><input type="radio" :name="name" :checked="share === s" :disabled="disabled" @change="share = s" />{{ label }}</label>
    </div>
    <p class="hint">{{ hint }}</p>
  </section>
</template>
