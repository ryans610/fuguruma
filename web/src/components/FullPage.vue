<script setup lang="ts">
import { onMounted, ref } from 'vue'

defineProps<{ title: string }>()
const emit = defineEmits<{ close: [] }>()
const dialog = ref<HTMLDialogElement>()
onMounted(() => dialog.value!.showModal())
</script>

<template>
  <dialog ref="dialog" class="page" :aria-label="title" @cancel.self.prevent="emit('close')">
    <div class="body">
      <header class="bar"><button @click="emit('close')">返回</button><h1>{{ title }}</h1></header>
      <slot />
    </div>
  </dialog>
</template>
