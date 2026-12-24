import { computed, ref } from 'vue'

/** 依視窗寬度分版面，不看裝置，iPad 分割畫面和電腦小視窗才會正確。數字要和 style.css 的 @media 相同 */
function matches(query: string) {
  const m = matchMedia(query), on = ref(m.matches)
  m.addEventListener('change', () => { on.value = m.matches })
  return on
}
const medium = matches('(min-width: 700px)')
const wide = matches('(min-width: 1100px)')
export const size = computed(() => (wide.value ? 'wide' : medium.value ? 'medium' : 'narrow'))
