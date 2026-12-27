<script setup lang="ts">
import { onEnter } from '../keys'

/** 書名的別名，所有版本共用 */
const props = defineProps<{ aliases: string[]; busy?: boolean }>()
const emit = defineEmits<{ change: [aliases: string[]]; swap: [alias: string] }>()
/** 打好但還沒按加入的字，新增書時由外層一起存 */
const text = defineModel<string>('text', { default: '' })
function add() {
  const t = text.value.trim()
  if (t && !props.aliases.includes(t)) emit('change', [...props.aliases, t])
  text.value = ''
}
</script>

<template>
  <section class="tags">
    <h2>書名的別名</h2>
    <ul v-if="aliases.length" class="taglist">
      <li v-for="a in aliases" :key="a"><span>{{ a }}</span>
        <button type="button" class="quiet swap" :disabled="busy" :aria-label="`把 ${a} 設為書名`" @click="emit('swap', a)">設為書名</button>
        <button type="button" class="x" :disabled="busy" :aria-label="`拿掉別名 ${a}`" @click="emit('change', aliases.filter((x) => x !== a))"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" /></svg></button></li>
    </ul>
    <p v-if="aliases.length" class="hint">設為書名時，原本的書名會變成別名。</p>
    <div class="row">
      <input v-model="text" class="grow" maxlength="200" placeholder="原文書名、舊譯名" aria-label="新的書名別名" enterkeyhint="done" @keydown.enter="onEnter($event, () => { if (!busy) add() })" />
      <button type="button" :disabled="busy || !text.trim()" @click="add">加入</button>
    </div>
  </section>
</template>
