import { onBeforeUnmount } from 'vue'

const checks = new Set<() => boolean>()
/** 登記一個編輯中的表單，changed 回答有沒有還沒儲存的修改 */
export function useUnsaved(changed: () => boolean) {
  checks.add(changed)
  onBeforeUnmount(() => checks.delete(changed))
}
/** 換到別的地方之前先問。沒有修改就直接放行 */
export const mayLeave = () => ![...checks].some((changed) => changed()) || confirm('修改還沒儲存，要放棄嗎？')
