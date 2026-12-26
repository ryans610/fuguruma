<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { size } from '../layout'
import LoadingBar from './LoadingBar.vue'

/** 手機上是全頁，較寬時從側邊滑出。dock：最寬時固定在右欄，不擋住清單。dismissable：點旁邊就關閉，只用在不會弄丟資料的地方 */
const props = defineProps<{ title: string; dock?: boolean; left?: boolean; dismissable?: boolean }>()
const emit = defineEmits<{ close: [] }>()
const dialog = ref<HTMLDialogElement>()
const docked = computed(() => !!props.dock && size.value === 'wide')

/** 轉向或改視窗大小時只換顯示方式，不重建內容，編輯到一半的資料才會留著 */
function show() {
  const d = dialog.value!
  if (d.open) d.close()
  if (docked.value) d.setAttribute('open', '')   // show() 會搶走清單的焦點
  else d.showModal()
}
onMounted(show)
watch(docked, show, { flush: 'post' })
// 後面的詳細資料換顯示方式時會重新打開，蓋在它上面的要再打開一次，才會留在最上面
watch(() => size.value === 'wide', () => { if (!props.dock) nextTick(show) }, { flush: 'post' })

// 固定在右欄時不是對話框，瀏覽器不會處理 Esc。搜尋框的 Esc 是清除文字，選字中的 Esc 是取消選字
function escape(e: KeyboardEvent) {
  if (e.key !== 'Escape' || !docked.value || e.defaultPrevented || e.isComposing || document.querySelector('dialog:modal') || (e.target as Element).matches('[type=search], select')) return
  emit('close')
}
onMounted(() => addEventListener('keydown', escape))
onBeforeUnmount(() => removeEventListener('keydown', escape))

// 按下和放開都在外面才算，從裡面拖曳選字到外面不算
const outside = (e: MouseEvent) => { const r = dialog.value!.getBoundingClientRect(); return e.target === dialog.value && (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) }
const pressed = ref(false)
const release = (e: MouseEvent) => { if (props.dismissable && !docked.value && pressed.value && outside(e)) emit('close') }
</script>

<template>
  <dialog ref="dialog" class="page" :class="{ docked, left }" :aria-label="title" @cancel.self.prevent="emit('close')" @pointerdown="pressed = outside($event)" @click="release">
    <LoadingBar v-if="!docked" /><!-- 對話框會蓋住 App 的那一條 -->
    <div class="body">
      <header class="bar"><button @click="emit('close')">{{ size === 'narrow' ? '返回' : '關閉' }}</button><h1>{{ title }}</h1></header>
      <slot />
    </div>
  </dialog>
</template>
