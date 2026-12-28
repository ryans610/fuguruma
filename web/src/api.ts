import { track } from './loading'
import { behind, updating } from './version'

export type Kind = 'paper' | 'ebook'
export interface Credit { name: string; role: string }
export interface BookInfo { title: string; authors: Credit[]; publisher: string; pubDate: string; coverUrl: string | null; source: string; series: SeriesHint[]
  originalTitle: string
  /** 漫畫、輕小說、小說，其他是空字串 */
  category: string
  restricted: boolean
  /** 特別的裝訂，例如「平裝首刷限定版」 */
  binding: string; ebook: boolean }
/** 可能的系列，集數不一定有 */
export interface SeriesHint { name: string; no: number | null }
/** default 是沒有另外設定 */
export type Share = 'open' | 'closed' | 'default'
export const toShare = (v: boolean | number | null | undefined): Share => (v === null || v === undefined ? 'default' : v ? 'open' : 'closed')
/** Groups 是和我共同的群組 */
export interface Peer extends Named { groups: string[] }
/** name 是自己的顯示名稱 */
export interface Sharing { name: string; shared: boolean; peers: Peer[] }
/** peers 是也有這本而且開放的群組成員 */
export interface Lookup { isbn: string; owned: { id: string; title: string } | null; ownedKinds: Kind[]; peers?: string[]; info: BookInfo | null }
export type Status = 'unread' | 'reading' | 'finished'
export const statusLabel: Record<Status, string> = { unread: '尚未閱讀', reading: '閱讀中', finished: '已閱讀' }
export interface Edition {
  id: string; title: string; isbn: string | null; pubDate: string; publisher: string | null; publisherCanonical: string | null; groupName: string | null
  copies: { kind: Kind; platform: string; location: string; note?: string }[]
}
export interface WorkRow {
  workId: string; status: Status; finishedOn: string | null; title: string; authors: string | null; series: string | null; seriesNo: number | null
  coverUrl: string | null; kinds: string | null; tags: string[]; editions: Edition[]
  /** 群組成員的書才有 */
  owner?: Named | null
}
/** note 是這一本自己的說明；EditionDetail.note 是同一個 ISBN 共用的 */
export interface CopyDetail { id?: string; kind: Kind; platform: string; location: string; note: string
  /** 這一本自己的封面，null 是和同一個 ISBN 的共用 */
  coverUrl?: string | null }
export interface EditionDetail extends Omit<Edition, 'copies'> {
  copies: CopyDetail[]
  coverUrl: string | null; note: string; seriesNo: number | null
  /** 從最上層排到最下層 */
  series: string[]
  authors: (Credit & { canonical: string | null })[]
}
export interface WorkDetail { workId: string; status: Status; finishedOn: string | null;
  /** 清單和封面牆用的那張 */
  coverUrl: string | null; tags: string[]; aliases: string[]; editions: EditionDetail[]
  /** 自己的書才有。source 是哪一層決定的：這本書；系列、作者或出版社；使用者預設 */
  share?: { setting: boolean | null; shared: boolean; source: 'book' | 'rule' | 'default' }
  /** 群組成員的書才有，只能看 */
  owner?: Named
}
export interface BookEdit {
  title: string; isbn: string; authors: Credit[]; publisher: string; series: string; seriesNo: number | null; pubDate: string; note: string; copies: CopyDetail[]
}
/** 和後端一致：前後空白和開頭的 # 不算 */
export const cleanTag = (s: string) => s.trim().replace(/^[#＃]+/, '').trim()
export interface TagRow { name: string; count: number }
/** 修改現有的一組：只送有變動的成員。aliases 是自己輸入的別名 */
export interface Edit { name: string; add: string[]; remove: string[]; aliases: string[] }
export interface Suggestion { workA: string; titleA: string; infoA: string; workB: string; titleB: string; infoB: string }
/** 和後端的代號相同。美國和日本的 Kindle 是不同的書櫃，當成兩個平台 */
export type ImportSource = 'readmoo' | 'kobo' | 'kindle-us' | 'kindle-jp'
export interface ImportItem {
  externalId: string; title: string; type: string; status: Status; authors: Credit[]
  publisher?: string; isbn?: string; series?: string; seriesNo?: number | null; coverUrl?: string | null; finishedOn?: string | null
}
export interface ImportResult { added: number; attached: number; updated: number; unchanged: number }
export interface BookInput {
  isbn: string; title: string; authors: Credit[]; publisher: string; series: string; seriesNo: number | null
  pubDate: string; coverUrl: string | null; kind: Kind; platform: string; location: string; status: Status; tags: string[]; aliases: string[]; copyNote: string; share: Share
}
/** kind：isbn 是同一個 ISBN，title 是書名和集數相同，guess 是照其他集推測。from 是依據的那本書 */
export interface TranslatorHint { bookId: string; title: string; series: string | null; seriesNo: number | null; kind: 'isbn' | 'title' | 'guess'; names: string[]; from: string; source: string }
export interface Named { id: string; name: string }
/** count 包含底下各層。aliases 是合併進來的舊名稱和自己輸入的別名 */
export interface SeriesRow extends Named { parentId: string | null; isMain: boolean; count: number; aliases: string[]; shared?: boolean | null }
/** inBooks 是 false：自己輸入的別名，書上沒有 */
export interface AuthorNameRow extends Named { personId: string | null; isOverride: boolean; inBooks: boolean; shared?: number | null }
export interface PublisherNameRow extends Named { publisherId: string | null; isOverride: boolean; inBooks: boolean; shared?: number | null }
export interface PublisherRow extends Named { groupId: string | null }

export class ApiError extends Error { constructor(public status: number, message: string) { super(message) } }

const call = <T>(method: string, path: string, body?: unknown) => track(send<T>(method, path, body))

async function send<T>(method: string, path: string, body?: unknown): Promise<T> {
  let res: Response
  try {
    res = await fetch('/api' + path, {
      method, headers: body === undefined ? undefined : { 'content-type': body instanceof Blob ? body.type : 'application/json' },
      body: body === undefined ? undefined : body instanceof Blob ? body : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(0, '連不上伺服器，請檢查網路後再試一次')
  }
  // 只在打開時檢查，用到一半不要把畫面換掉
  if (path === '/me' && (res.ok || res.status === 401) && behind(res)) { updating.value = true; throw new ApiError(0, '系統更新中') }
  if (!res.ok) {
    const problem = await res.json().catch(() => null) as { detail?: string } | null
    throw new ApiError(res.status, problem?.detail ?? (res.status === 401 ? '登入已過期，請重新登入' : `伺服器錯誤（${res.status}）`))
  }
  return (res.status === 204 ? undefined : await res.json()) as T
}

export const api = {
  me: () => call<{ isAdmin: boolean }>('GET', '/me'),
  logout: () => call<void>('POST', '/auth/logout'),
  lookup: (isbn: string) => call<Lookup>('GET', `/lookup/${isbn}`),
  books: (p: Record<string, string | number | boolean | undefined>) => {
    const q = new URLSearchParams()
    for (const [k, v] of Object.entries(p)) if (v !== undefined && v !== '') q.set(k, String(v))
    return call<{ total: number; items: WorkRow[] }>('GET', `/books?${q}`)
  },
  /** 書名相同但 ISBN 不同的書。title 是國圖書目的書名，沒有收錄時是 null，也就沒有比對 */
  similar: (isbn: string) => call<{ title: string | null; items: WorkRow[]; volumes?: number[] }>('GET', `/similar/${isbn}`),
  /** 符合條件的全部。API 一次最多給 200 本 */
  allBooks: async (p: Record<string, string | number | boolean | undefined>) => {
    const all: WorkRow[] = []
    for (;;) {
      const r = await api.books({ ...p, limit: 200, offset: all.length })
      all.push(...r.items)
      if (!r.items.length || all.length >= r.total) return all
    }
  },
  work: (id: string) => call<WorkDetail>('GET', `/works/${id}`),
  addBook: (b: BookInput) => call<{ id: string; workId: string; copyId: string; isNew: boolean; similar: Suggestion[] }>('POST', '/books', b),
  editBook: (id: string, b: BookEdit) => call<void>('PUT', `/books/${id}`, b),
  deleteBook: (id: string) => call<void>('DELETE', `/books/${id}`),
  setStatus: (workId: string, status: Status, finishedOn?: string) => call<void>('PUT', `/works/${workId}/status`, { status, finishedOn }),
  setTags: (workId: string, tags: string[]) => call<void>('PUT', `/works/${workId}/tags`, { tags }),
  setAliases: (workId: string, aliases: string[]) => call<void>('PUT', `/works/${workId}/aliases`, { aliases }),
  /** 別名和書名交換 */
  swapTitle: (workId: string, alias: string) => call<void>('POST', `/works/${workId}/title`, { alias }),
  // of 是 books/… 或 copies/…：同一個 ISBN 共用的，或某一本自己的
  uploadCover: (of: string, image: Blob) => call<{ coverUrl: string }>('PUT', `/${of}/cover`, image),
  removeCover: (of: string) => call<void>('DELETE', `/${of}/cover`),
  useCover: (of: string) => call<void>('PUT', `/${of}/main-cover`),
  sharing: () => call<Sharing>('GET', '/sharing'),
  setName: (name: string) => call<void>('PUT', '/sharing/name', { name }),
  setShareDefault: (share: Share) => call<void>('PUT', '/sharing', { share }),
  setShare: (workId: string, share: Share) => call<void>('PUT', `/works/${workId}/share`, { share }),
  shareAuthors: (nameIds: string[], share: Share) => call<void>('PUT', '/authors/share', { nameIds, share }),
  sharePublishers: (nameIds: string[], share: Share) => call<void>('PUT', '/publishers/share', { nameIds, share }),
  tags: () => call<TagRow[]>('GET', '/tags'),
  renameTag: (name: string, newName: string | null) => call<void>('POST', '/tags/rename', { name, newName }),
  linkWorks: (workIds: string[]) => call<void>('POST', '/works/link', { workIds }),
  splitBook: (bookId: string) => call<void>('POST', `/books/${bookId}/split`),
  suggestions: () => call<Suggestion[]>('GET', '/works/suggestions'),
  importBooks: (source: ImportSource, items: ImportItem[]) => call<ImportResult>('POST', `/import/${source}`, { items }),
  series: () => call<SeriesRow[]>('GET', '/series'),
  /** 自己同系列最接近的前一集的譯者，沒有就是空的 names */
  seriesTranslators: (name: string, no: string | number) => call<{ title: string | null; no: number | null; names: string[] }>('GET', `/series/translators?${new URLSearchParams({ name, ...(no === '' ? {} : { no: String(no) }) })}`),
  /** 缺譯者的書和建議的譯者，整份書目比對一次，會比較久 */
  translators: () => call<{ missing: number; items: TranslatorHint[] }>('GET', '/translators'),
  fillTranslators: (items: { bookId: string; names: string[] }[]) => call<{ updated: number }>('POST', '/translators', { items }),
  groupSeries: (ids: string[], mainName: string | null) => call<void>('POST', '/series/group', { ids, mainName }),
  mergeSeries: (ids: string[], name: string) => call<void>('POST', '/series/merge', { ids, name }),
  editSeries: (id: string, e: Omit<Edit, 'aliases'> & { parentId: string | null; addAliases: string[]; removeAliases: string[]; share: Share }) => call<void>('PUT', `/series/${id}`, e),
  deleteSeries: (id: string) => call<void>('DELETE', `/series/${id}`),
  authors: () => call<{ names: AuthorNameRow[]; targets: Named[] }>('GET', '/authors'),
  linkAuthors: (nameIds: string[], targetId: string | null, newName: string | null, aliases: string[] = []) => call<void>('POST', '/authors/link', { nameIds, targetId, newName, aliases }),
  editAuthor: (id: string, e: Edit) => call<void>('PUT', `/authors/${id}`, e),
  publishers: () => call<{ names: PublisherNameRow[]; targets: PublisherRow[]; groups: Named[] }>('GET', '/publishers'),
  linkPublishers: (nameIds: string[], targetId: string | null, newName: string | null, aliases: string[] = []) => call<void>('POST', '/publishers/link', { nameIds, targetId, newName, aliases }),
  groupPublishers: (nameIds: string[], groupName: string | null) => call<void>('POST', '/publishers/group', { nameIds, groupName }),
  editPublisher: (id: string, e: Edit) => call<void>('PUT', `/publishers/${id}`, e),
  editGroup: (id: string, e: Edit) => call<void>('PUT', `/publishers/groups/${id}`, e),
}

export const platforms = ['Readmoo 讀墨', 'Kobo', 'Kindle 美國', 'Kindle 日本', 'Google Play 圖書', '博客來', '檔案']
export const groupLabel = (name: string) => (name.endsWith('集團') ? name : `${name}集團`)
/** 自己上傳的封面，不是來源網站的 */
export const isUploaded = (url: string | null | undefined) => !!url?.startsWith('/api/covers/')
export const messageOf = (e: unknown) => (e instanceof Error ? e.message : String(e))
