import { api, type Named } from './api'

/** 書上的作者或出版社名稱。targetId 是對應到的人或出版社 */
export interface NameRow extends Named { targetId: string | null; isOverride: boolean; inBooks: boolean; shared?: number | null }
export type Target = Named & { groupId?: string | null }
export type NameKind = 'authors' | 'publishers'
export interface Names { names: NameRow[]; targets: Target[]; groups: Named[] }
/** 要編輯的一組。集團的成員是出版社，但 API 用書上的名稱指定。only：還沒對應的名稱，儲存時才建立 */
export interface Entity { id: string; name: string; group: boolean; only?: boolean }

export const oneOf = { authors: '同一人', publishers: '同一家' } as const

export async function loadNames(kind: NameKind): Promise<Names> {
  if (kind === 'authors') {
    const r = await api.authors()
    return { names: r.names.map((n) => ({ ...n, targetId: n.personId })), targets: r.targets, groups: [] }
  }
  const r = await api.publishers()
  return { names: r.names.map((n) => ({ ...n, targetId: n.publisherId })), targets: r.targets, groups: r.groups }
}
/** 至少有一個名稱的人或出版社 */
export const linkedOf = (d: Names) => d.targets.map((t) => ({ ...t, names: d.names.filter((n) => n.targetId === t.id) })).filter((t) => t.names.length)

export const entityOf = (d: Names, n: NameRow): Entity =>
  n.targetId ? { id: n.targetId, name: d.targets.find((t) => t.id === n.targetId)?.name ?? n.name, group: false } : { id: n.id, name: n.name, group: false, only: true }

/** name 和現有的完全相同就併過去，否則建立新的。null 是取消對應 */
export function linkTo(kind: NameKind, d: Names, ids: string[], name: string | null, aliases?: string[]) {
  const existing = name === null ? undefined : d.targets.find((t) => t.name === name)
  return (kind === 'authors' ? api.linkAuthors : api.linkPublishers)(ids, existing?.id ?? null, existing ? null : name, aliases)
}
