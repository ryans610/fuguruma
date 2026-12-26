import type { LocationQuery } from 'vue-router'

export const organizeTitle = { author: '整理作者', publisher: '整理出版社', group: '整理集團', series: '整理系列' } as const
/** 在詳細資料上面整理的對象。name 是書上的名稱，集團用出版社找，系列用書所在的那個再往上 up 層 */
export interface Organize { kind: keyof typeof organizeTitle; name: string; up: number }

/** 記在網址，手機的上一頁才會只關掉這一層 */
export const toQuery = (o: Organize) => ({ edit: o.kind, name: o.name, up: o.up ? String(o.up) : undefined })
export const noQuery = { edit: undefined, name: undefined, up: undefined }
export function fromQuery(q: LocationQuery): Organize | null {
  const { edit, name, up } = q
  return typeof edit === 'string' && Object.hasOwn(organizeTitle, edit) && typeof name === 'string' ? { kind: edit as Organize['kind'], name, up: Math.max(0, Math.min(20, Number(up) || 0)) } : null
}
