/** 表單裡按 Enter 加入一項，不送出整張表單。選字時的 Enter 不算，Safari 選完字的那一下只能用 229 認出來 */
export function onEnter(e: KeyboardEvent, run: () => void) {
  if (e.isComposing || e.keyCode === 229) return
  e.preventDefault()
  run()
}
