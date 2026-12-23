// 在讀墨書櫃頁執行。只讀這個瀏覽器裡的書櫃快取（IndexedDB「read-db」），
// 不讀密碼或登入憑證、不發任何請求、不碰書籍檔案，最後下載一個 JSON 檔。
(async () => {
  const fail = (m) => { throw new Error(m) }
  try {
    if (!location.hostname.endsWith('readmoo.com')) fail('請先登入讀墨，打開「書櫃」頁面，再執行一次。')
    const db = await new Promise((ok, no) => {
      const r = indexedDB.open('read-db')
      r.onupgradeneeded = () => r.transaction.abort()   // 沒有這個資料庫就不要建立空的
      r.onsuccess = () => ok(r.result)
      r.onerror = () => no(new Error('找不到書櫃資料。請打開讀墨的「書櫃」頁面，等書都出現後再執行一次。'))
    })
    const all = (name) => !db.objectStoreNames.contains(name) ? [] : new Promise((ok, no) => {
      const r = db.transaction(name).objectStore(name).getAll()
      r.onsuccess = () => ok(r.result)
      r.onerror = () => no(r.error)
    })
    const names = ['library_items', 'readings', 'books', 'contributors', 'publishers', 'installments']
    const [items, readings, books, contributors, publishers, installments] = await Promise.all(names.map(all))
    db.close()
    if (!items.length || !books.length) fail('書櫃是空的，或讀墨改了資料格式。')

    const index = (list) => new Map(list.map((x) => [String(x.id), x]))
    const [R, B, C, P] = [readings, books, contributors, publishers].map(index)
    const rel = (x, key) => x?.relationships?.[key]?.data
    const series = new Map()
    for (const s of installments) for (const i of rel(s, 'library_items') ?? []) series.set(String(i.id), s.attributes?.title ?? '')
    const roles = { A01: '著', A12: '繪', A13: '攝影', A35: '繪', A36: '繪', B01: '編', B06: '譯', B11: '主編' }
    const states = { finished: 'finished', reading: 'reading' }   // 其他（new、interesting、abandoned）都算尚未閱讀

    let borrowed = 0, broken = 0
    const out = []
    for (const item of items) {
      if (item.attributes?.borrowed) { borrowed++; continue }   // 向別人借的不算自己的
      const reading = R.get(String(rel(item, 'reading')?.id))
      const book = B.get(String(rel(reading, 'book')?.id))
      const a = book?.attributes
      if (!a?.title) { broken++; continue }
      const people = (rel(book, 'contributors') ?? []).map((c) => ({ name: C.get(String(c.id))?.attributes?.name, role: roles[c.meta?.role] ?? '著' })).filter((c) => c.name)
      const r = reading.attributes ?? {}
      out.push({
        externalId: String(item.id),
        title: a.subtitle ? `${a.title}：${a.subtitle}` : a.title,
        authors: people.length ? people : a.author ? [{ name: a.author, role: '著' }] : [],
        publisher: P.get(String(rel(book, 'publisher')?.id))?.attributes?.name ?? '',
        isbn: a.isbn ? String(a.isbn) : '',
        pubDate: String(a.publication_date ?? '').slice(0, 10),
        coverUrl: (a.cover?.medium ?? a.cover?.large ?? a.cover?.small)?.href ?? null,
        series: series.get(String(item.id)) ?? '',
        type: a.product_type ?? 'book',
        status: states[r.state] ?? 'unread',
        finishedOn: r.state === 'finished' && r.ended_at ? new Date(r.ended_at).toLocaleDateString('sv-SE') : null,
      })
    }
    const link = document.createElement('a')
    link.href = URL.createObjectURL(new Blob([JSON.stringify({ format: 'fuguruma-readmoo-1', exportedAt: new Date().toISOString(), items: out })], { type: 'application/json' }))
    link.download = 'readmoo-library.json'
    link.click()
    alert(`匯出 ${out.length} 本，檔名是 readmoo-library.json。` + (borrowed ? `略過借來的 ${borrowed} 本。` : '') + (broken ? `有 ${broken} 本資料不完整，沒有匯出。` : ''))
  } catch (e) { alert('匯出失敗：' + e.message) }
})()
