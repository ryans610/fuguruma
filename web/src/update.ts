import { ref } from 'vue'

/** 新版已經下載好，但畫面還是舊版 */
export const outdated = ref(false)

/** service worker 換成新版時，開著的畫面不會自己換。只提醒，不自動重新載入，填到一半的資料才不會不見 */
export function watchForUpdate() {
  const sw = navigator.serviceWorker
  if (!sw) return
  let had = !!sw.controller   // 第一次安裝也會觸發，那不是更新
  sw.addEventListener('controllerchange', () => { outdated.value = had; had = true })
  // 從背景切回主畫面 App 不會重新載入，要自己檢查
  document.addEventListener('visibilitychange', async () => {
    if (document.visibilityState === 'visible') await (await sw.getRegistration())?.update().catch(() => {})
  })
}
