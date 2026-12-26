import { ref } from 'vue'

/** 前端比 API 早幾分鐘上線。API 還是舊版時先不要用，否則新欄位填了不會存 */
export const updating = ref(false)

// 內容是「src 的 git 雜湊.commit 時間」，由 vite.config.ts 在 Cloudflare 上打包時寫入，本機是空的就不檢查
const need = document.querySelector<HTMLMetaElement>('meta[name=api-version]')?.content ?? ''

/** API 比這個前端需要的舊。雜湊不同但時間比較新，是前端自己舊了，照常使用 */
export function behind(res: Response): boolean {
  if (!need) return false
  const [hash, time] = need.split('.'), [apiHash, apiTime] = (res.headers.get('x-version') ?? '').split('.')
  return apiHash !== hash && !(Number(apiTime) > Number(time))
}

/** 健康檢查不碰資料庫，可以一直問 */
export async function ready(): Promise<boolean> {
  try { const res = await fetch('/api/health', { cache: 'no-store' }); return res.ok && !behind(res) } catch { return false }
}
