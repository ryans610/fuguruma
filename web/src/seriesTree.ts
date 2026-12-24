import type { SeriesRow } from './api'

export interface SeriesNode { s: SeriesRow; depth: number }

/** 把系列照層次攤平。roots 是最上層要列出的 */
export function flatten(all: SeriesRow[], roots: SeriesRow[], depth = 0): SeriesNode[] {
  return roots.flatMap((s) => [{ s, depth }, ...flatten(all, all.filter((x) => x.parentId === s.id), depth + 1)])
}

/** 在同一份清單裡分得出同名的主系列和系列 */
export function labels(all: SeriesRow[]): (s: SeriesRow) => string {
  const byId = new Map(all.map((s) => [s.id, s])), mains = new Set(all.filter((s) => s.isMain).map((s) => s.name))
  return (s) => {
    if (s.isMain || !mains.has(s.name)) return s.name
    const up = byId.get(s.parentId ?? '')
    return up ? `${up.name} › ${s.name}` : `${s.name}（不在主系列）`
  }
}
