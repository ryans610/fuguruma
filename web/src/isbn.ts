/** 只接受書籍條碼（978／979 開頭且檢查碼正確），避免掃到書背的價格條碼。 */
export function isBookBarcode(s: string): boolean {
  if (!/^97[89]\d{10}$/.test(s)) return false
  let sum = 0
  for (let i = 0; i < 13; i++) sum += Number(s[i]) * (i % 2 ? 3 : 1)
  return sum % 10 === 0
}

/** 自己輸入的 ISBN，10 碼轉成 13 碼。不正確時是空字串，不能當成沒有這本書 */
export function toIsbn13(input: string): string {
  const s = input.replace(/[\s\u2010\u2011\u2013-]/g, '').toUpperCase()
  if (!/^\d{9}[\dX]$/.test(s)) return isBookBarcode(s) ? s : ''
  if ([...s].reduce((sum, c, i) => sum + (c === 'X' ? 10 : Number(c)) * (10 - i), 0) % 11) return ''
  return [...'0123456789'].map((d) => '978' + s.slice(0, 9) + d).find(isBookBarcode)!
}
