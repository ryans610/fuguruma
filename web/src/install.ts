import { ref } from 'vue'

interface InstallEvent extends Event { prompt(): Promise<void>; userChoice: Promise<{ outcome: string }> }
const offer = ref<InstallEvent | null>(null)
/** 已經是從主畫面打開的。iOS 用 navigator.standalone */
export const standalone = matchMedia('(display-mode: standalone)').matches || !!(navigator as { standalone?: boolean }).standalone
export const canInstall = offer

/** 只有 Chrome 和 Edge 會給，而且只在開啟網頁後給一次，所以一開始就要接住 */
export function watchForInstall() {
  addEventListener('beforeinstallprompt', (e) => { e.preventDefault(); offer.value = e as InstallEvent })
  addEventListener('appinstalled', () => { offer.value = null })
}
export async function install() {
  const e = offer.value
  if (!e) return
  offer.value = null   // 每個事件只能用一次
  await e.prompt()
}
