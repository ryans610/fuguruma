/** 只接受書籍條碼（978／979 開頭且檢查碼正確），避免掃到書背的價格條碼。 */
export function isBookBarcode(s: string): boolean {
  if (!/^97[89]\d{10}$/.test(s)) return false
  let sum = 0
  for (let i = 0; i < 13; i++) sum += Number(s[i]) * (i % 2 ? 3 : 1)
  return sum % 10 === 0
}
