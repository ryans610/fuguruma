<script setup lang="ts">
import { computed } from 'vue'
import { covers } from '../layout'

const label = computed(() => (covers.value ? '改成清單' : '改成封面牆'))
</script>

<template>
  <button type="button" class="look" :aria-label="label" :title="label">
    <svg viewBox="0 0 24 24" aria-hidden="true"><path :d="covers ? 'M4 6h16M4 12h16M4 18h16' : 'M4 4h6v7H4zM14 4h6v7h-6zM4 14h6v6H4zM14 14h6v6h-6z'" /></svg>
  </button>
</template>
