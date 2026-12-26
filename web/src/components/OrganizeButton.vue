<script setup lang="ts">
defineProps<{ name: string }>()
</script>

<template>
  <button type="button" class="organize" :aria-label="`整理 ${name}`" :title="`整理 ${name}`">
    <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 6h9M4 12h9M4 18h5M14 17l2.5 2.5L21 14" /></svg>
  </button>
</template>
