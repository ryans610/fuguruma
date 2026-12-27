import initSqlJs from 'sql.js'
import wasmUrl from 'sql.js/dist/sql-wasm-browser.wasm?url'
import type { ImportItem, Status } from './api'
import { ImportError, type Library } from './importers'

/** 讀 Kobo 的資料檔。檔案裡還有畫線和帳號資料，只在瀏覽器裡讀，不能上傳整個檔案 */
const wanted = ['ContentID', 'Title', 'Attribution', 'Publisher', 'ISBN', 'Series', 'SeriesNumber', 'ReadStatus', 'LastTimeFinishedReading', 'DateLastRead',
  'Accessibility', 'IsDownloaded', '___UserID', 'MimeType', 'ImageId'] as const
type Row = Partial<Record<(typeof wanted)[number], unknown>>
const text = (v: unknown) => (v === null || v === undefined ? '' : String(v).trim())
const no = (v: unknown) => ['false', '0'].includes(text(v).toLowerCase())

/** 規則來自 calibre 的 Kobo 驅動程式。null 是不匯入的試閱、推薦書和已刪除的檔案 */
function typeOf(r: Row): string | null {
  const access = text(r.Accessibility)
  if (access === '4' || access === '6') return null
  if (access === '-1') return no(r.IsDownloaded) ? null : 'personal'
  if (access === '8' || access === '9') return 'borrowed'   // Kobo Plus、圖書館
  if (access !== '1' && access !== '2') return 'unknown'
  return /mp3|octet-stream|audio/.test(text(r.MimeType)) ? 'audiobook' : 'book'
}
const authorsOf = (s: string) => [...new Set(s.split(/\s*[&;；、，]\s*|,(?!\s*(?:Jr|Sr|II|III|IV|MD|PhD)\b)\s*/).map((a) => a.trim()).filter(Boolean))].map((name) => ({ name, role: '著' }))
/** 沒有日期時，資料檔可能是空的或 0001 年 */
function dateOf(v: unknown) {
  const d = new Date(text(v).replace(' ', 'T'))
  return d.getFullYear() > 2000 ? d.toLocaleDateString('sv-SE') : null
}
function numberOf(v: unknown) {
  const n = Number.parseFloat(text(v))
  return n >= 0 && n < 1_000_000 ? n : null
}

export async function readKobo(bytes: Uint8Array): Promise<Library> {
  // 檔案若是 WAL 模式，在記憶體裡打不開。這兩個位元組改成一般模式，只改記憶體裡的副本
  if (bytes[18] === 2) bytes[18] = 1
  if (bytes[19] === 2) bytes[19] = 1
  const SQL = await initSqlJs({ locateFile: () => wasmUrl })
  const db = new SQL.Database(bytes)
  const check: Record<string, unknown> = { source: 'kobo' }
  try {
    const columns = (db.exec('pragma table_info(content)')[0]?.values ?? []).map((v) => String(v[1]))
    check.columns = columns
    const has = (name: string) => columns.find((c) => c.toLowerCase() === name.toLowerCase())
    if (!has('ContentID') || !has('ContentType') || !has('Title')) throw new ImportError('這個檔案裡沒有 Kobo 的書櫃。請選 Kobo.sqlite 或 KoboReader.sqlite。', check)
    const used = wanted.filter(has)
    const found = db.exec(`select ${used.map((c) => `[${has(c)}]`).join(', ')} from content where cast(ContentType as text) = '6'${has('BookID') ? " and coalesce(BookID, '') = ''" : ''}`)[0]?.values ?? []
    const rows = found.map((v) => Object.fromEntries(used.map((c, i) => [c, v[i]])) as Row)

    // 檢查資訊只記分類的數量，不記書名、帳號和檔名
    const groups: Record<string, number> = {}
    for (const r of rows) {
      const key = `Accessibility=${text(r.Accessibility)} IsDownloaded=${text(r.IsDownloaded)} User=${text(r.___UserID) ? 'yes' : 'no'} ReadStatus=${text(r.ReadStatus)} ${text(r.MimeType)}`
      groups[key] = (groups[key] ?? 0) + 1
    }
    Object.assign(check, { count: rows.length, groups, isbn: rows.filter((r) => text(r.ISBN)).length, series: rows.filter((r) => text(r.Series)).length })

    const items: ImportItem[] = []
    let skipped = 0
    for (const r of rows) {
      const type = typeOf(r)
      if (!type || !text(r.Title)) { skipped++; continue }
      const status = ({ 1: 'reading', 2: 'finished', 3: 'reading' } as Record<string, Status>)[text(r.ReadStatus)] ?? 'unread'
      const image = text(r.ImageId)
      items.push({
        externalId: text(r.ContentID), title: text(r.Title), type, status, authors: authorsOf(text(r.Attribution)), publisher: text(r.Publisher), isbn: text(r.ISBN),
        series: text(r.Series), seriesNo: text(r.Series) ? numberOf(r.SeriesNumber) : null,
        finishedOn: status === 'finished' ? dateOf(r.LastTimeFinishedReading) ?? dateOf(r.DateLastRead) : null,
        coverUrl: /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(image) ? `https://cdn.kobo.com/book-images/${image}/353/569/90/False/cover.jpg` : null,
      })
    }
    return { source: 'kobo', items, skipped, check }
  } catch (e) {
    throw e instanceof ImportError ? e : new ImportError('讀不懂這個檔案。請先關閉 Kobo 程式，再選一次。', { ...check, error: e instanceof Error ? e.message : String(e) })
  } finally { db.close() }
}
