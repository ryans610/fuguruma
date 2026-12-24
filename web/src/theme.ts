import { ref } from 'vue'

export const themes = [
  { id: 'shuin', name: '朱印', kana: 'しゅいん' },
  { id: 'sakuranezu', name: '桜鼠', kana: 'さくらねず' },
  { id: 'rikyu', name: '利休', kana: 'りきゅう' },
  { id: 'kakishibu', name: '柿渋', kana: 'かきしぶ' },
  { id: 'asagi', name: '浅葱', kana: 'あさぎ' },
] as const
export type ThemeId = (typeof themes)[number]['id']

export const schemes = { light: '淺色', dark: '深色', auto: '跟隨系統' } as const
export type Scheme = keyof typeof schemes

// index.html 的行內程式也讀這兩個名稱，在畫面出現前先套用，避免閃一下
const KEY = 'theme'
const SCHEME_KEY = 'scheme'
const known = (v: unknown): v is ThemeId => themes.some((t) => t.id === v)

const applied = document.documentElement.dataset.palette
export const theme = ref<ThemeId>(known(applied) ? applied : 'shuin')

const saved = (() => { try { return localStorage.getItem(SCHEME_KEY) } catch { return null } })()
export const scheme = ref<Scheme>(saved === 'light' || saved === 'dark' ? saved : 'auto')
const systemDark = matchMedia('(prefers-color-scheme: dark)')

function applyScheme() {
  document.documentElement.dataset.scheme = scheme.value === 'dark' || (scheme.value === 'auto' && systemDark.matches) ? 'dark' : 'light'
  syncStatusBar()
}
export function setScheme(s: Scheme) {
  scheme.value = s
  try { localStorage.setItem(SCHEME_KEY, s) } catch { /* 無痕模式：這次有效 */ }
  applyScheme()
}

/** 狀態列顏色跟著頁面底色走，主題或深淺模式改變時都要更新 */
function syncStatusBar() {
  const bg = getComputedStyle(document.documentElement).getPropertyValue('--bg').trim()
  document.querySelector('meta[name=theme-color]')?.setAttribute('content', bg)
}

export function setTheme(id: ThemeId) {
  theme.value = id
  document.documentElement.dataset.palette = id
  try { localStorage.setItem(KEY, id) } catch { /* 無痕模式：這次有效，下次回到朱印 */ }
  syncStatusBar()
}

export function startTheme() {
  document.documentElement.dataset.palette = theme.value
  applyScheme()
  systemDark.addEventListener('change', applyScheme)
}

/** 同一系列用同一個書背顏色 */
export const spine = (key: string) => { let h = 0; for (const c of key) h = (h * 31 + c.codePointAt(0)!) >>> 0; return `var(--spine-${(h % 6) + 1})` }
