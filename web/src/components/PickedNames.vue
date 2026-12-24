<script setup lang="ts">
import type { Named } from '../api'
import { size } from '../layout'

defineProps<{ names: Named[] }>()
const emit = defineEmits<{ drop: [id: string] }>()
</script>

<template>
  <!-- 右欄放得下，列出已勾選的，搜尋別的名稱時才看得到選了哪些 -->
  <section v-if="size === 'wide'">
    <h2>已勾選 {{ names.length }} 個</h2>
    <ul class="taglist picked">
      <li v-for="n in names" :key="n.id"><span>{{ n.name }}</span>
        <button type="button" class="x" :aria-label="`取消勾選 ${n.name}`" @click="emit('drop', n.id)"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" /></svg></button></li>
    </ul>
  </section>
</template>
