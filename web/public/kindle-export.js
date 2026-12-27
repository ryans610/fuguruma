// 在 Kindle 網頁版（read.amazon.com 或 read.amazon.co.jp）執行。用網頁自己的書櫃查詢讀書目，
// 只向同一個網站發請求，不讀密碼或登入憑證、不碰書籍檔案，最後下載一個 JSON 檔。
(async () => {
  const fail = (m) => { throw new Error(m) }
  const title = document.title
  try {
    const source = { 'read.amazon.com': 'kindle-us', 'read.amazon.co.jp': 'kindle-jp' }[location.hostname]
    if (!source) fail('請先登入 Kindle 網頁版（read.amazon.com 或 read.amazon.co.jp），再執行一次。')

    const items = new Map(), tokens = new Set()
    let token = '', pages = 0
    do {
      const query = new URLSearchParams({ query: '', libraryType: 'BOOKS', ...(token && { paginationToken: token }), sortType: 'recency', querySize: '50' })
      const res = await fetch('/kindle-library/search?' + query).catch(() => fail('Kindle 沒有回應。請確認已經登入，重新整理後再執行一次。'))
      const data = await res.json().catch(() => null)
      if (!res.ok || !data) fail(`讀不到書櫃（${res.status}）。請確認已經登入，重新整理後再執行一次。`)
      if (!Array.isArray(data.itemsList)) fail(`Amazon 改了資料格式。欄位：${Object.keys(data).join('、')}`)
      for (const i of data.itemsList) if (i?.asin) items.set(String(i.asin), i)
      pages++
      document.title = `已讀取 ${items.size} 本…`
      tokens.add(token)
      token = String(data.paginationToken ?? '')
    } while (token && !tokens.has(token) && pages < 1000)   // 頁碼重複就停，不會一直查
    if (!items.size) fail('書櫃是空的。')

    // 介面是英文時，書名後面會多這一段
    const language = /\s*[(（](?:(?:Traditional |Simplified )?Chinese|Japanese|English|Korean|French|German|Spanish|Italian|Portuguese|Dutch|Russian) Edition[)）]$/
    const typeOf = (origin) => (origin === 'PURCHASE' ? 'book' : /PRIME|UNLIMITED|LIBRARY|LEND|LOAN|RENT|SHAR/.test(origin) ? 'borrowed' : 'unknown')
    let samples = 0, broken = 0
    const out = [], check = { source, pages, count: items.size, fields: {}, resourceType: {}, originType: {}, percentageRead: {} }
    const tally = (into, key) => { into[key] = (into[key] ?? 0) + 1 }
    for (const i of items.values()) {
      // 檢查資訊只記欄位名稱和分類的數量，不記書名
      for (const [k, v] of Object.entries(i)) tally(check.fields, `${k}:${Array.isArray(v) ? 'array' : typeof v}`)
      tally(check.resourceType, i.resourceType); tally(check.originType, i.originType)
      const percent = Number(i.percentageRead) || 0
      tally(check.percentageRead, percent >= 95 ? '95-100' : percent > 0 ? '1-94' : '0')
      if (/SAMPLE/.test(i.resourceType)) { samples++; continue }
      if (!i.title) { broken++; continue }
      const names = [i.authors ?? []].flat().flatMap((a) => String(a).split(':')).map((a) => a.trim()).filter(Boolean)   // 多位作者是「甲:乙:」
      out.push({
        externalId: String(i.asin),
        title: String(i.title).replace(language, '').trim(),
        authors: [...new Set(names)].map((name) => ({ name, role: '著' })),
        coverUrl: /^https:/.test(i.productUrl) ? i.productUrl : null,
        type: typeOf(String(i.originType)),
        status: percent >= 95 ? 'finished' : percent > 0 ? 'reading' : 'unread',
        finishedOn: null,
      })
    }
    const link = document.createElement('a')
    link.href = URL.createObjectURL(new Blob([JSON.stringify({ format: 'fuguruma-kindle-1', source, exportedAt: new Date().toISOString(), items: out, check })], { type: 'application/json' }))
    link.download = `${source}-library.json`
    link.click()
    alert(`匯出 ${out.length} 本，檔名是 ${link.download}。` + (samples ? `略過試閱 ${samples} 本。` : '') + (broken ? `有 ${broken} 本資料不完整，沒有匯出。` : ''))
  } catch (e) { alert('匯出失敗：' + e.message) } finally { document.title = title }
})()
