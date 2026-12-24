<script setup lang="ts">
import { loading } from '../loading'
</script>

<template>
  <div v-if="loading" class="loadbar" role="progressbar" aria-label="載入中"></div>
</template>
