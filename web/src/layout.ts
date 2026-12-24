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

/** 用滑鼠的大螢幕：以打字為主，不自動開相機 */
const mouse = matches('(hover: hover) and (pointer: fine)')
export const desk = computed(() => mouse.value && size.value !== 'narrow')

/** 藏書用清單或封面牆，只記在這台裝置 */
const LOOK = 'look'
export const covers = ref((() => { try { return localStorage.getItem(LOOK) === 'covers' } catch { return false } })())
export function setCovers(on: boolean) {
  covers.value = on
  try { localStorage.setItem(LOOK, on ? 'covers' : 'list') } catch { /* 無痕模式：這次有效 */ }
}
