import type { SeriesRow } from './api'

/** own：主系列自己也列成底下的一項，只代表直接屬於它的書 */
export interface SeriesNode { key: string; s: SeriesRow; depth: number; count: number; own: boolean }

/** 把系列照層次攤平。roots 是最上層要列出的 */
export function flatten(all: SeriesRow[], roots: SeriesRow[]): SeriesNode[] {
  const walk = (s: SeriesRow, depth: number): SeriesNode[] => {
    const inside = all.filter((x) => x.parentId === s.id)
    const own = inside.length && s.own ? [{ key: `${s.id} own`, s, depth: depth + 1, count: s.own, own: true }] : []
    return [{ key: s.id, s, depth, count: s.count, own: false }, ...own, ...inside.flatMap((c) => walk(c, depth + 1))]
  }
  return roots.flatMap((s) => walk(s, 0))
}
