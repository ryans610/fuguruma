import { ref } from 'vue'

/** 有任何 API 請求還沒完成 */
export const loading = ref(false)
let pending = 0
let timer = 0

export async function track<T>(request: Promise<T>): Promise<T> {
  pending++
  clearTimeout(timer)
  loading.value = true
  try { return await request } finally {
    // 稍等再收起來，接連好幾個請求時進度條才不會一直重來
    if (!--pending) timer = window.setTimeout(() => { loading.value = false }, 100)
  }
}
