import { onBeforeUnmount, onMounted, ref, watch, type Ref } from 'vue'
import { size } from './layout'

const HIDE = 16   // 往下捲這麼多就收起
const SHOW = 48   // 往回捲這麼多才出現，手指稍微晃到不算

/**
 * 工具列往下捲時跟著捲走，往回捲一小段就浮在最上面。只有視窗自己捲動的窄版會用到。
 * floating：正浮著。height：工具列高度，收起時要往上移這麼多。home：捲回工具列原本的位置
 */
export function useFloating(bar: Ref<HTMLElement | undefined>, hidden: () => void) {
  const floating = ref(false)
  const height = ref(0)
  let turn = 0   // 上次改變方向時的位置
  // 前一個元素不會浮動，用它推算工具列原本在哪裡
  const natural = () => {
    const el = bar.value!
    return el.previousElementSibling!.getBoundingClientRect().bottom + parseFloat(getComputedStyle(el.parentElement!).rowGap) + parseFloat(getComputedStyle(el).marginTop)
  }

  function scrolled() {
    if (!bar.value || size.value !== 'narrow' || document.querySelector('dialog:modal')) return
    // iPhone 捲過頭會彈回來，那不算往回捲
    const y = Math.min(Math.max(scrollY, 0), document.documentElement.scrollHeight - innerHeight)
    if (natural() >= -1) { floating.value = false; turn = y; return }
    if (floating.value) {
      turn = Math.min(turn, y)
      if (y <= turn + HIDE) return
      floating.value = false
      const at = document.activeElement
      if (at instanceof HTMLElement && at.matches('input[type=search]') && bar.value.contains(at)) at.blur()   // 收起鍵盤
      hidden()
    } else {
      turn = Math.max(turn, y)
      if (y >= turn - SHOW) return
      hidden()   // 捲走時開著的篩選，回來時先收起來
      floating.value = true
    }
    turn = y
  }
  const resize = new ResizeObserver(() => { height.value = bar.value?.offsetHeight ?? 0 })
  watch(bar, (el) => { resize.disconnect(); if (el) resize.observe(el) }, { flush: 'post' })
  watch(size, () => { floating.value = false })
  onMounted(() => addEventListener('scroll', scrolled, { passive: true }))
  onBeforeUnmount(() => { removeEventListener('scroll', scrolled); resize.disconnect() })

  /** 程式自己捲動：不當成使用者改變方向 */
  function scroll(by: number) { scrollBy(0, by); turn = scrollY }
  return { floating, height, scroll, home: () => { if (floating.value) scroll(natural()) } }
}
