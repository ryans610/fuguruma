const LONGEST = 900   // 封面牆在三倍解析度的手機上約 600px 寬

/** 縮小並重新編碼成 JPEG。照片裡的拍攝地點等資訊會一起去掉 */
export async function shrink(file: Blob): Promise<Blob> {
  const url = URL.createObjectURL(file)
  try {
    const img = new Image()
    img.src = url
    await img.decode()
    const scale = Math.min(1, LONGEST / Math.max(img.naturalWidth, img.naturalHeight))
    const canvas = document.createElement('canvas')
    canvas.width = Math.max(1, Math.round(img.naturalWidth * scale))
    canvas.height = Math.max(1, Math.round(img.naturalHeight * scale))
    const pen = canvas.getContext('2d')!
    pen.fillStyle = '#fff'   // JPEG 沒有透明
    pen.fillRect(0, 0, canvas.width, canvas.height)
    pen.drawImage(img, 0, 0, canvas.width, canvas.height)
    return await new Promise((ok, fail) => canvas.toBlob((b) => (b ? ok(b) : fail(new Error())), 'image/jpeg', .82))
  } catch { throw new Error('這個檔案不是可以用的圖片') } finally { URL.revokeObjectURL(url) }
}
