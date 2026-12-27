import type { ImportItem, ImportSource } from './api'

/** check 是出問題時可以傳給別人的檢查資訊，不能有書名和帳號 */
export interface Library { source: ImportSource; items: ImportItem[]; skipped: number; check?: unknown }
export class ImportError extends Error { constructor(message: string, public check?: unknown) { super(message) } }

export const sources: { id: ImportSource; name: string }[] = [
  { id: 'readmoo', name: '讀墨' }, { id: 'kobo', name: 'Kobo' }, { id: 'kindle-us', name: 'Kindle 美國' }, { id: 'kindle-jp', name: 'Kindle 日本' },
]
/** 不是買來的書預設不匯入，讓使用者自己勾選。沒列在這裡的都當成書 */
export const extras: Record<string, string> = {
  magazine: '雜誌', audiobook: '有聲書', borrowed: '訂閱或借來的書', personal: '自己放進去的檔案', unknown: '看不出是不是買來的書',
}

/** 看檔案內容判斷是哪個平台，選錯平台也能匯入 */
export async function readLibrary(file: File): Promise<Library> {
  if (await file.slice(0, 15).text() === 'SQLite format 3') return (await import('./kobo')).readKobo(new Uint8Array(await file.arrayBuffer()))
  const data = await file.text().then(JSON.parse).catch(() => null)
  const source = data?.format === 'fuguruma-readmoo-1' ? 'readmoo' : data?.format === 'fuguruma-kindle-1' && data.source
  if (!sources.some((s) => s.id === source) || !Array.isArray(data.items)) throw new ImportError('這不是書櫃的檔案。請選步驟 1 下載的 JSON 檔，或 Kobo 的資料檔。')
  return { source, items: data.items, skipped: 0, check: data.check }
}
