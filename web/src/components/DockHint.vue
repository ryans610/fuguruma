<script setup lang="ts">
import { size } from '../layout'
import LibrarySeal from './LibrarySeal.vue'
</script>

<template>
  <!-- 最寬時右欄一直都在，沒有內容時放提示，清單才不會忽寬忽窄 -->
  <aside v-if="size === 'wide'" class="dock"><LibrarySeal /><slot /></aside>
</template>
