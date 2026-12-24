<script setup lang="ts">
import { ref, useId, watch } from 'vue'

/** 從選項中挑一個名稱，或選「其他」自己輸入。suggestions 是輸入時的提示 */
const props = defineProps<{ label: string; options: string[]; suggestions?: string[] }>()
const name = defineModel<string>({ required: true })
const id = useId()
const other = ref(!props.options.length || (!!name.value && !props.options.includes(name.value)))
// 選到的選項不見了，就換成第一個
watch(() => props.options, (list) => { if (!other.value && name.value && !list.includes(name.value)) name.value = list[0] ?? '' })
function pick(o: string) { other.value = false; name.value = o }
function type() { other.value = true; name.value = '' }
</script>

<template>
  <fieldset class="names">
    <legend>{{ label }}</legend>
    <div role="radiogroup" :aria-label="label">
      <label v-for="o in options" :key="o" class="check"><input type="radio" :name="id" :checked="!other && name === o" required @change="pick(o)" />{{ o }}</label>
      <label class="check"><input type="radio" :name="id" :checked="other" @change="type" />其他，自行輸入</label>
    </div>
    <template v-if="other">
      <input v-model="name" :list="`${id}-list`" pattern=".*\S.*" :aria-label="`${label}（自行輸入）`" placeholder="輸入名稱" required />
      <datalist :id="`${id}-list`"><option v-for="s in suggestions" :key="s" :value="s" /></datalist>
    </template>
  </fieldset>
</template>
