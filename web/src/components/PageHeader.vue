<script setup lang="ts">
import AppLogo from './AppLogo.vue'
defineProps<{ title: string }>()
</script>

<template>
  <header class="bar"><AppLogo /><h1>{{ title }}</h1><slot /></header>
</template>
