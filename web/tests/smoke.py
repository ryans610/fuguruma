"""前端整體測試：假 API + 假相機，不需要後端。

  cd web && npm ci && npm run build
  pip install playwright pillow && playwright install chromium     另外需要 ffmpeg
  python tests/smoke.py [截圖資料夾]

API 的回應是寫死的假資料，所以這支測試抓不到後端的問題。
"""
import io, json, pathlib, sqlite3, subprocess, sys, tempfile, time, urllib.request
from urllib.parse import quote
from PIL import Image, ImageDraw
from playwright.sync_api import sync_playwright

WEB = pathlib.Path(__file__).resolve().parents[1]
TMP = pathlib.Path(tempfile.mkdtemp())
SHOTS = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else TMP
PORT = 4199
URL = f'http://localhost:{PORT}'
ISBN = '9780306406157'


def ok(name, cond, detail=''):
    print(('通過  ' if cond else '失敗  ') + name + (f'  {detail}' if detail != '' else ''))
    if not cond:
        sys.exit(1)


# ── 假相機：畫面上有一個價格條碼和一個 ISBN，只有 ISBN 應該被接受 ──
L = '0001101 0011001 0010011 0111101 0100011 0110001 0101111 0111011 0110111 0001011'.split()
R = [''.join('10'[int(c)] for c in x) for x in L]
G = [x[::-1] for x in R]
PARITY = 'LLLLLL LLGLGG LLGGLG LLGGGL LGLLGG LGGLLG LGGGLL LGLGLG LGLGGL LGGLGL'.split()


def ean13(s):
    left = ''.join((L if PARITY[int(s[0])][i] == 'L' else G)[int(s[i + 1])] for i in range(6))
    return '101' + left + '01010' + ''.join(R[int(c)] for c in s[7:]) + '101'


def fake_camera():
    img = Image.new('RGB', (1280, 720), (200, 196, 188))
    d = ImageDraw.Draw(img)
    for code, x, y, w, h in (('4710088412348', 80, 60, 3, 120), (ISBN, 420, 300, 4, 160)):
        d.rectangle((x - 30, y - 20, x + 95 * w + 30, y + h + 20), fill='white')
        for i, bit in enumerate(ean13(code)):
            if bit == '1':
                d.rectangle((x + i * w, y, x + i * w + w - 1, y + h), fill='black')
    img.rotate(4, fillcolor=(200, 196, 188)).save(TMP / 'cam.png')
    subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-loop', '1', '-i', str(TMP / 'cam.png'), '-t', '2', '-r', '10', '-pix_fmt', 'yuv420p', str(TMP / 'cam.y4m')], check=True)
    return TMP / 'cam.y4m'


# ── 假 API ──
def edition(i, title, kind, where, publisher):
    return dict(id=i, title=title, isbn=ISBN, pubDate='2025/12', publisher=publisher, publisherCanonical=None, groupName='大集團',
                copies=[dict(id='c' + i, kind=kind, platform=where if kind == 'ebook' else '', location=where if kind == 'paper' else '', note='簽名書' if i == 'b1' else '')])


def work(i, title, authors, series, no, status, kinds, editions):
    return dict(workId=i, title=title, authors=authors, series=series, seriesNo=no, status=status, finishedOn='2026-05-01' if status == 'finished' else None,
                coverUrl=None, kinds=kinds, tags=['科幻'] if i == 'w1' else [], editions=editions)


WORKS = [
    work('w1', '星海的盡頭', '筆名甲、林靜（譯）', '星海系列', 1, 'finished', 'ebook,paper',
         [edition('b1', '星海的盡頭', 'paper', '書房 A3', '青空文化'), edition('b2', '星海的盡頭【暢銷增訂版】', 'ebook', 'Readmoo 讀墨', '青空出版')]),
    work('w2', '星海的盡頭 2：一個相當長的副標題用來測試換行', '筆名乙', '星海系列', 2, 'reading', 'ebook', [edition('b3', '星海的盡頭 2', 'ebook', 'Readmoo 讀墨', '青空文化')]),
    work('w3', '山徑筆記', '陳志文', None, None, 'unread', 'ebook', [edition('b4', '山徑筆記', 'ebook', 'Readmoo 讀墨', '綠野書房')]),
]
SIMILAR = [dict(workA='w3', titleA='山徑筆記', infoA='電子書・綠野書房', workB='w9', titleB='山徑筆記（二版）：在雲裡走路', infoB='紙本・2025/12')]
AUTHORS = dict(names=[dict(id='a1', name='筆名甲', personId='p1', isOverride=False, inBooks=True), dict(id='a2', name='林靜', personId=None, isOverride=False, inBooks=True),
                      dict(id='a3', name='Lin Ching', personId=None, isOverride=False, inBooks=True), dict(id='a4', name='甲仔', personId='p1', isOverride=False, inBooks=False)], targets=[dict(id='p1', name='測試作家')])
PUBLISHERS = dict(names=[dict(id='n1', name='青空文化', publisherId='u1', isOverride=False, inBooks=True), dict(id='n2', name='青空出版', publisherId='u1', isOverride=False, inBooks=True),
                         dict(id='n3', name='綠野書房', publisherId='u2', isOverride=False, inBooks=True), dict(id='n4', name='山海社', publisherId=None, isOverride=False, inBooks=True)],
                  targets=[dict(id='u1', name='青空文化', groupId='g1'), dict(id='u2', name='綠野書房', groupId='g1')], groups=[dict(id='g1', name='大集團'), dict(id='g2', name='沒人用')])
SERIES = [dict(id='s5', name='大宇宙', parentId='s4', isMain=False, count=1, aliases=[]), dict(id='s1', name='星海系列', parentId='s4', isMain=False, count=2, aliases=['星海舊名']), dict(id='s2', name='空的系列', parentId=None, isMain=False, count=0, aliases=[]),
          dict(id='s3', name='山徑系列', parentId=None, isMain=False, count=1, aliases=[]), dict(id='s4', name='大宇宙', parentId=None, isMain=True, count=3, aliases=[])]
PREQUEL = work('w4', '大宇宙前傳', '筆名甲', '大宇宙', None, 'unread', 'ebook', [edition('b5', '大宇宙前傳', 'ebook', 'Readmoo 讀墨', '青空文化')])
sent = []
queries = []
signed_in = True
state = dict(cover_fails=False)
sharing = dict(name='小美', shared=False, peers=[])   # 平常沒有群組，test_group 才有
PEERS = [dict(id='u9', name='小明', groups=['家人', '讀書會']), dict(id='u8', name='小華', groups=['讀書會'])]
THEIRS = dict(work('w8', '小明的星海', '筆名甲', '小明的系列', 1, 'finished', 'paper', [edition('b8', '小明的星海', 'paper', '客廳', '青空文化')]), owner=dict(id='u9', name='小明'), tags=['借過'])


def detail(i):
    w = next(w for w in WORKS + [THEIRS] if w['workId'] == i)
    more = dict(owner=w['owner']) if 'owner' in w else dict(share=dict(setting=None, shared=False, source='default'))
    return dict(more, aliases=['星海的盡頭 原名'] if i in ('w1', 'w8') else [], workId=i, status=w['status'], finishedOn=w['finishedOn'], tags=w['tags'], coverUrl=w.get('listed', w['coverUrl']), editions=[
        dict(e, coverUrl=e.get('cover', w['coverUrl']), note='', seriesNo=w['seriesNo'], series=['大宇宙', '星海系列'] if w['series'] else [],
             authors=[dict(name='筆名甲', role='著', canonical='測試作家'), dict(name='林靜', role='譯', canonical=None)]) for e in w['editions']])


def hint(i, series, no, kind, name, source='國家圖書館'):
    return {'bookId': f't{i}', 'title': f'{series} ({no})' if no else series, 'series': series if no else None, 'seriesNo': no, 'kind': kind, 'names': [name], 'from': f'{series}. 9', 'source': source}


TRANSLATORS = [hint(1, '星海系列', 8, 'isbn', '林譯者'), hint(2, '山徑筆記', None, 'isbn', '王譯者', '城邦'), hint(3, '遠方的來信', None, 'title', '陳譯者'),
               *[hint(10 + n, '書名非常長而且一直沒有結束的異世界冒險故事系列', n, 'guess', '李譯者') for n in range(1, 6)], *[hint(20 + n, '星海系列', n, 'guess', '林譯者', '你的藏書') for n in range(1, 4)]]


def api(route):
    path, method = route.request.url.split('/api')[1], route.request.method
    if path.startswith('/covers/'):
        return route.fulfill(path=TMP / 'cover.png')
    if path.endswith('/cover') and method == 'PUT':
        sent.append((method, path, route.request.headers['content-type']))
        return route.fulfill(status=500, body='') if state['cover_fails'] else route.fulfill(json=dict(coverUrl=f'/api/covers/{path.split("/")[2]}?v=1'))
    if method != 'GET':
        sent.append((method, path, route.request.post_data_json if route.request.post_data else None))
    if path == '/me':
        return route.fulfill(json=dict(isAdmin=True)) if signed_in else route.fulfill(status=401, body='')
    if path.startswith('/lookup'):
        return route.fulfill(json=dict(isbn=path.split('/')[-1], owned=state.get('owned'), ownedKinds=['paper'] if state.get('owned') else [], peers=['小明'] if sharing['peers'] else [], info=dict(title='山徑筆記', authors=[dict(name='陳志文', role='著')],
                                       publisher='綠野書房', pubDate='2025/12', coverUrl=None, source='國家圖書館', **state.get('extra', dict(originalTitle='', category='', restricted=False, binding='', ebook=False)), series=[dict(name='山徑', no=3), dict(name='綠野文庫', no=None)])))
    if path.startswith('/similar/'):
        return route.fulfill(json=dict(title=None, items=[]))
    if path.startswith('/series/translators'):
        known = quote('山徑') in path
        return route.fulfill(json=dict(title='山徑 2' if known else None, no=2 if known else None, names=['林譯者', '王譯者'] if known else []))
    if path == '/translators':
        if method == 'POST':
            state['filled'] = {i['bookId'] for i in route.request.post_data_json['items']}
            return route.fulfill(json=dict(updated=len(state['filled'])))
        left = [h for h in TRANSLATORS if h['bookId'] not in state.get('filled', ())]
        return route.fulfill(json=dict(missing=len(left) + 5, items=left))
    if path.startswith('/books?'):
        found = [w for w in WORKS if ('status=' not in path or f"status={w['status']}" in path) and ('series=' not in path or ('series=s1' in path and w['series']))]
        if 'series=none' in path: found = [w for w in WORKS if not w['series']]
        if 'series=s5' in path:
            found = [PREQUEL]
        if 'share=closed' in path: found = WORKS[1:]
        if 'share=open' in path: found = WORKS[:1]
        if 'owner=u9' in path: found = [THEIRS]
        elif 'owner=all' in path: found = found + [THEIRS]
        queries.append(path)
        return route.fulfill(json=dict(total=len(found), items=found))
    if path == '/sharing' and method == 'GET':
        return route.fulfill(json=sharing)
    if path.startswith('/works/w') and method == 'GET':
        return route.fulfill(json=detail(path.split('/')[-1]))
    fixed = {'/books': dict(id='x', workId='w9', copyId='cx', isNew=True, similar=SIMILAR), '/works/suggestions': SIMILAR, '/series': SERIES, '/tags': [dict(name='散文', count=3), dict(name='科幻', count=1)],
             **{f'/import/{s}': dict(added=2, attached=0, updated=0, unchanged=0) for s in ('readmoo', 'kobo', 'kindle-us', 'kindle-jp')}, '/authors': AUTHORS, '/publishers': PUBLISHERS}
    return route.fulfill(json=fixed[path]) if path in fixed else route.fulfill(status=204, body='')


# ── 假的讀墨書櫃（IndexedDB「read-db」）──
def readmoo_store():
    def item(i, state, borrowed=False):
        return dict(id=str(i), attributes=dict(borrowed=borrowed), relationships=dict(reading=dict(data=dict(id=f'r{i}')))), \
               dict(id=f'r{i}', attributes=dict(state=state, ended_at='2026-03-04T17:30:00Z' if state == 'finished' else None), relationships=dict(book=dict(data=dict(id=f'b{i}')))), \
               dict(id=f'b{i}', attributes=dict(title=f'書名{i}', subtitle='副標', isbn=ISBN, publication_date='2025-01-02', product_type='book', cover=dict(medium=dict(href='https://cdn.example/x.jpg'))),
                    relationships=dict(publisher=dict(data=dict(id='1')), contributors=dict(data=[dict(id='1', meta=dict(role='A01')), dict(id='2', meta=dict(role='B06'))])))
    rows = [item(1, 'finished'), item(2, 'abandoned'), item(3, 'reading', borrowed=True)]
    return dict(library_items=[r[0] for r in rows], readings=[r[1] for r in rows], books=[r[2] for r in rows], publishers=[dict(id='1', attributes=dict(name='出版社'))],
                contributors=[dict(id='1', attributes=dict(name='作者')), dict(id='2', attributes=dict(name='譯者'))],
                installments=[dict(id='s', attributes=dict(title='套書'), relationships=dict(library_items=dict(data=[dict(id='1')])))])


def test_exporter(browser):
    code = (WEB / 'public/readmoo-export.js').read_text(encoding='utf-8')
    ctx = browser.new_context(timezone_id='Asia/Taipei', accept_downloads=True)
    ctx.route('**/*', lambda r: r.fulfill(content_type='text/html', body='<h1>x</h1>'))
    page, messages, requests = ctx.new_page(), [], []
    page.on('dialog', lambda d: (messages.append(d.message), d.accept()))
    page.goto('https://example.com/'); page.evaluate(code)
    ok('匯出：不在讀墨網站時會提醒', '請先登入讀墨' in messages[-1])
    page.goto('https://next.readmoo.com/read#/library'); page.evaluate(code)
    ok('匯出：沒有書櫃時會提醒，也不留下空資料庫', '找不到書櫃資料' in messages[-1] and page.evaluate('indexedDB.databases()') == [])
    page.evaluate('''async (s) => {
      const db = await new Promise((ok) => { const r = indexedDB.open('read-db', 140); r.onupgradeneeded = () => { for (const k in s) r.result.createObjectStore(k, { keyPath: 'id' }) }; r.onsuccess = () => ok(r.result) })
      for (const k in s) { const t = db.transaction(k, 'readwrite'); s[k].forEach((x) => t.objectStore(k).put(x)); await new Promise((ok) => (t.oncomplete = ok)) }
      db.close()
    }''', readmoo_store())
    page.on('request', lambda r: requests.append(r.url) if not r.url.startswith('blob') else None)
    with page.expect_download() as d:   # 用書籤的方式執行
        page.evaluate("(u) => { const a = document.createElement('a'); a.href = u; document.body.append(a); a.click() }", 'javascript:' + quote(code, safe=''))
    out = TMP / 'readmoo-library.json'; d.value.save_as(out)
    items = json.loads(out.read_text(encoding='utf-8'))['items']
    ok('匯出：略過借來的書', len(items) == 2)
    ok('匯出：欄位正確', items[0] == dict(externalId='1', title='書名1：副標', authors=[dict(name='作者', role='著'), dict(name='譯者', role='譯')], publisher='出版社', isbn=ISBN,
       pubDate='2025-01-02', coverUrl='https://cdn.example/x.jpg', series='套書', type='book', status='finished', finishedOn='2026-03-05'), '')
    ok('匯出：放棄算尚未閱讀', items[1]['status'] == 'unread')
    ok('匯出：沒有發出任何請求', requests == [])
    ctx.close()
    return out


# ── 假的 Kobo 資料檔。欄位和分類的規則來自 calibre，沒有用真的檔案試過 ──
def kobo_file(name, rows=True):
    f = TMP / name; db = sqlite3.connect(f); db.execute('pragma journal_mode=wal')   # 真的檔案可能是 WAL 模式
    if not rows: db.execute('create table notes (x)'); db.commit(); db.close(); return f
    db.execute('create table content (ContentID text primary key, ContentType text, MimeType text, BookID text, ImageId text, Title text, Attribution text, Publisher text, ISBN text, Series text, SeriesNumber text,'
               ' ReadStatus integer, DateLastRead text, LastTimeFinishedReading text, Accessibility integer, IsDownloaded text, ___UserID text)')
    epub, cover = 'application/x-kobo-epub+zip', '2293d740-178e-4da1-a849-b11d6308fbaa'
    def add(i, title, access, status=0, author='測試作家', kind='6', book=None, mime=epub, down='true', user='secret-user', **more):
        r = dict(dict(ContentID=i, ContentType=kind, MimeType=mime, BookID=book, ImageId=cover, Title=title, Attribution=author, Publisher='青空文化', ReadStatus=status, Accessibility=access, IsDownloaded=down, ___UserID=user), **more)
        db.execute(f'insert into content ({",".join(r)}) values ({",".join("?" * len(r))})', list(r.values()))
    add('k1', '星海的盡頭', 1, 2, '測試作家, 林靜', ISBN=ISBN, Series='星海系列', SeriesNumber='1.5', DateLastRead='2026-03-05T01:00:00Z', LastTimeFinishedReading='2026-03-04 17:30:00.000+00:00')
    add('k2', '還沒下載的書', 1, 1, 'Martin Luther King, Jr. & 乙', down='false', DateLastRead='0001-01-01T00:00:00')
    add('k3', '只有日期不對的書', 2, 2, DateLastRead='0001-01-01T00:00:00')
    add('k4', '試閱', 6); add('k5', '推薦書', 6, user=''); add('k6', '刪掉的檔案', -1, down='false')
    add('k7', '訂閱的書', 8); add('file:///mnt/onboard/a.epub', '自己放的檔案', -1, ImageId='file____mnt_onboard_a'); add('k9', '有聲書', 1, mime='application/x-kobo-mp3z'); add('k10', '不明的書', 5)
    add('k1!!c1', '第一章', 1, kind='9', book='k1')
    db.commit(); db.close(); return f


def kindle_items():
    item = lambda n, title, authors, percent=0, origin='PURCHASE', kind='EBOOK': dict(asin=f'B{n:09}', title=title, authors=authors, percentageRead=percent, originType=origin, resourceType=kind,
        productUrl='https://m.media-amazon.com/images/I/x.jpg', webReaderUrl='https://read.amazon.co.jp/', mangaOrComicAsin=False)
    return [item(1, '騎龍王（１０） (星海コミックス) (Japanese Edition)', ['馬場:清水:馬場:'], 100), item(2, 'The Hobbit (Illustrated Edition)', ['Tolkien, J.R.R.:'], 40), item(3, '沒翻過的書 (Traditional Chinese Edition)', '單一作者:'),
            item(4, '試閱', ['甲:'], kind='EBOOK_SAMPLE'), item(5, '吃到飽的書', ['乙:'], origin='KINDLE_UNLIMITED'), item(6, '來源不明', None, origin='SOMETHING')]


def test_kindle_exporter(browser):
    code = (WEB / 'public/kindle-export.js').read_text(encoding='utf-8')
    ctx = browser.new_context(accept_downloads=True); asked, reply = [], {}
    def serve(route):
        url = route.request.url
        if '/kindle-library/search' not in url: return route.fulfill(content_type='text/html; charset=utf-8', body='<title>書櫃</title>')
        asked.append(url)
        if reply: return route.fulfill(**reply)
        second = 'paginationToken=4' in url
        route.fulfill(json=dict(itemsList=kindle_items()[4:], paginationToken='4') if second else dict(itemsList=kindle_items()[:4], paginationToken='4'))   # 最後一頁給重複的頁碼，也要停
    ctx.route('**/*', serve)
    page, messages = ctx.new_page(), []; page.on('dialog', lambda d: (messages.append(d.message), d.accept()))
    page.goto('https://www.amazon.com/'); page.evaluate(code); ok('Kindle 匯出：不在 Kindle 網頁版時會提醒，不發請求', '請先登入 Kindle 網頁版' in messages[-1] and asked == [])
    files = {}
    for source, host in (('kindle-us', 'read.amazon.com'), ('kindle-jp', 'read.amazon.co.jp')):
        page.goto(f'https://{host}/kindle-library'); asked.clear()
        with page.expect_download() as d: page.evaluate("(u) => { const a = document.createElement('a'); a.href = u; document.body.append(a); a.click() }", 'javascript:' + quote(code, safe=''))
        files[source] = TMP / d.value.suggested_filename; d.value.save_as(files[source]); page.wait_for_timeout(200)
        data = json.loads(files[source].read_text(encoding='utf-8'))
        ok(f'Kindle 匯出：{host} 認得出平台，讀完所有頁就停', data['source'] == source and files[source].name == f'{source}-library.json' and len(asked) == 2 and all(u.startswith(f'https://{host}/kindle-library/search?') for u in asked), asked)
    items = {i['externalId'][-1]: i for i in data['items']}
    ok('Kindle 匯出：略過試閱', sorted(items) == ['1', '2', '3', '5', '6'] and '略過試閱 1 本' in messages[-1])
    ok('Kindle 匯出：只拿掉語言，其他版本名稱留著', [items[k]['title'] for k in '123'] == ['騎龍王（１０） (星海コミックス)', 'The Hobbit (Illustrated Edition)', '沒翻過的書'], [items[k]['title'] for k in '123'])
    ok('Kindle 匯出：拆開多位作者', [[a['name'] for a in items[k]['authors']] for k in '1236'] == [['馬場', '清水'], ['Tolkien, J.R.R.'], ['單一作者'], []])
    ok('Kindle 匯出：閱讀狀態和種類', [(items[k]['status'], items[k]['type']) for k in '12356'] == [('finished', 'book'), ('reading', 'book'), ('unread', 'book'), ('unread', 'borrowed'), ('unread', 'unknown')])
    ok('Kindle 匯出：檢查資訊沒有書名和作者', data['check']['originType'] == dict(PURCHASE=4, KINDLE_UNLIMITED=1, SOMETHING=1) and not any(w in json.dumps(data['check'], ensure_ascii=False) for w in ('騎龍王', '馬場', 'B00000')), data['check'])
    for reply, words in ((dict(json=dict(books=[])), 'Amazon 改了資料格式。欄位：books'), (dict(status=403, body='x'), '讀不到書櫃（403）'), (dict(content_type='text/html', body='<p>登入</p>'), '請確認已經登入'), (dict(json=dict(itemsList=[])), '書櫃是空的')):
        page.evaluate(code); ok(f'Kindle 匯出：{words}', words in messages[-1] and page.title() == '書櫃', messages[-1])
    ctx.close()
    return files


def test_import(browser):
    kindle = test_kindle_exporter(browser)
    ctx = browser.new_context(viewport=dict(width=1280, height=900), service_workers='block', timezone_id='Asia/Taipei')
    ctx.route('**/api/**', api); ctx.route('https://**', lambda r: r.abort()); ctx.set_default_timeout(8000)
    g, errors = ctx.new_page(), []; g.on('pageerror', lambda e: errors.append(str(e)))
    # 記下複製的內容，不用真的剪貼簿
    g.add_init_script("Object.defineProperty(navigator, 'clipboard', { value: { writeText: async (t) => { window.copied = t } } })")
    shot = lambda n: g.screenshot(path=str(SHOTS / f'{n}.png'), full_page=True)
    choose = lambda f: (g.set_input_files('input[type=file]', str(f)), g.wait_for_selector('.card, [role=alert]'))
    heading = lambda: g.locator('.card strong').first.inner_text()
    g.goto(URL + '/import?from=kobo'); g.wait_for_selector('text=Kobo.sqlite'); shot('41-匯入Kobo')
    ok('匯入：網址可以直接指定平台', g.locator('.segment :checked').get_attribute('value') == 'kobo')
    choose(kobo_file('Kobo.sqlite')); shot('42-匯入Kobo清單')
    ok('Kobo：WAL 模式的檔案讀得到，試閱、推薦、刪掉的和章節不算', heading() == 'Kobo：3 本' and '略過 3 本' in g.locator('.card').inner_text(), g.locator('.card').inner_text())
    ok('Kobo：不是買來的書分開問，預設不勾', g.locator('.card .check').all_inner_texts() == ['也匯入 1 本有聲書', '也匯入 1 本訂閱或借來的書', '也匯入 1 本自己放進去的檔案', '也匯入 1 本看不出是不是買來的書'] and g.locator('.card .check :checked').count() == 0, g.locator('.card .check').all_inner_texts())
    g.click('.card .check:has-text("訂閱")'); g.click('.booklist summary'); g.click('.booklist li:has-text("只有日期不對")'); shot('43-匯入取消幾本')
    ok('匯入：勾選種類、從清單取消都會改變數量', heading() == 'Kobo：3 本' and g.locator('.booklist li').count() == 4)
    g.click('.booklist >> text=全部取消'); ok('匯入：全部取消後不能匯入', g.locator('.card .primary').is_disabled()); g.click('.booklist >> text=全部選取'); g.click('.booklist li:has-text("只有日期不對")')
    g.click('text=複製檢查資訊'); info = g.evaluate('window.copied')
    ok('Kobo：檢查資訊有分類數量，沒有書名、作者和帳號', 'Accessibility=6' in info and not any(w in info for w in ('星海', '測試作家', 'secret-user', 'onboard')), info)
    g.click('.card .primary'); g.wait_for_selector('text=匯入完成'); method, path, body = sent[-1]; got = {i['externalId']: i for i in body['items']}
    ok('匯入：完成後可以補譯者', g.get_attribute('.card >> text=替書補上譯者', 'href') == '/names?fill=translators'); shot('46-匯入完成')
    ok('Kobo：送到自己的平台，只有選的書', (method, path, list(got)) == ('POST', '/import/kobo', ['k1', 'k2', 'k7']), (path, list(got)))
    ok('Kobo：欄位正確', {k: got['k1'][k] for k in ('title', 'authors', 'publisher', 'isbn', 'series', 'seriesNo', 'status', 'finishedOn', 'coverUrl')} == dict(title='星海的盡頭', authors=[dict(name='測試作家', role='著'), dict(name='林靜', role='著')],
       publisher='青空文化', isbn=ISBN, series='星海系列', seriesNo=1.5, status='finished', finishedOn='2026-03-05', coverUrl='https://cdn.kobo.com/book-images/2293d740-178e-4da1-a849-b11d6308fbaa/353/569/90/False/cover.jpg'), got['k1'])
    ok('Kobo：沒下載的書也算，Jr. 不拆開', got['k2']['status'] == 'reading' and [a['name'] for a in got['k2']['authors']] == ['Martin Luther King, Jr.', '乙'], got['k2'])
    choose(kobo_file('Other.sqlite', rows=False)); ok('Kobo：不是書櫃的資料檔會說明，也能複製檢查資訊', '沒有 Kobo 的書櫃' in g.locator('[role=alert]').inner_text() and g.locator('text=複製檢查資訊').count() == 1)
    broken = TMP / 'broken.sqlite'; broken.write_bytes(b'SQLite format 3\0' + b'x' * 3000); choose(broken); ok('Kobo：壞掉的檔案不會當掉', '讀不懂這個檔案' in g.locator('[role=alert]').inner_text())

    for source, name, host in (('kindle-us', 'Kindle 美國', 'read.amazon.com'), ('kindle-jp', 'Kindle 日本', 'read.amazon.co.jp')):
        g.goto(URL + '/import'); g.click(f'.segment >> text={name}'); g.wait_for_selector('text=匯出 Kindle 書櫃'); g.wait_for_function("document.querySelector('ol .button').href.length > 1000")
        ok(f'{name}：連到自己的網址', g.locator(f'ol a[href="https://{host}/kindle-library"]').count() == 1)
        g.click('.segment >> text=讀墨'); choose(kindle[source])
        ok(f'{name}：選錯平台也認得出檔案', g.locator('.segment :checked').get_attribute('value') == source and heading() == f'{name}：3 本', heading())
        g.click('.card .primary'); g.wait_for_selector('text=匯入完成'); ok(f'{name}：送到自己的平台', sent[-1][1] == f'/import/{source}' and len(sent[-1][2]['items']) == 3)
    unread = json.loads(kindle['kindle-jp'].read_text(encoding='utf-8')); unread['items'] = [dict(i, status='unread') for i in unread['items']]; (TMP / 'unread.json').write_text(json.dumps(unread), encoding='utf-8')
    choose(TMP / 'unread.json'); ok('Kindle：沒有閱讀進度時會說明', '沒有提供閱讀進度' in g.locator('.card').inner_text()); shot('44-匯入Kindle')
    g.set_viewport_size(dict(width=320, height=640))
    for s in ('kobo', 'kindle-jp'):
        g.goto(URL + f'/import?from={s}'); g.wait_for_selector('ol'); choose(TMP / ('Kobo.sqlite' if s == 'kobo' else 'unread.json')); g.click('.booklist summary'); g.wait_for_timeout(300)
        width = g.evaluate('document.documentElement.scrollWidth'); ok(f'匯入：320px 不會橫向捲動 {s}', width == 320, width)
    shot('45-匯入窄畫面'); ok('匯入：沒有主控台錯誤', errors == [], errors or '')
    ctx.close()


def test_update(browser):
    ctx = browser.new_context(viewport=dict(width=320, height=640))   # 其他測試停用 service worker，這裡要用真的
    ctx.route('**/api/**', api); ctx.set_default_timeout(8000)
    g = ctx.new_page(); g.goto(URL); g.wait_for_function('navigator.serviceWorker.controller'); g.reload(); g.wait_for_selector('.tabs')
    ok('更新：第一次安裝和平常開啟都沒有更新列', g.locator('.update').count() == 0)
    g.evaluate("navigator.serviceWorker.register('/sw.js?new')"); g.wait_for_selector('.update'); g.screenshot(path=str(SHOTS / '19-有新版本.png'))
    ok('更新：新版下載好會提醒，320px 不會橫向捲動', g.evaluate('document.documentElement.scrollWidth') == 320)
    g.click('.update'); g.wait_for_selector('.update', state='detached'); g.wait_for_selector('.tabs'); ok('更新：點了就重新載入', True)
    g.goto(URL + '/privacy'); ok('更新：隱私權政策不會被 service worker 換成首頁', g.evaluate('!!navigator.serviceWorker.controller') and g.locator('h1:has-text("隱私權政策")').count() == 1)
    ok('隱私權政策：320px 不會橫向捲動', g.evaluate('document.documentElement.scrollWidth') == 320)
    ctx.close()


def test_version(browser):
    """API 還沒換成新版時的等待畫面"""
    ctx = browser.new_context(viewport=dict(width=390, height=844), service_workers='block'); ctx.set_default_timeout(12000)
    version = dict(api=None); asked = []
    def page(route):
        r = route.fetch(); route.fulfill(response=r, body=r.text().replace('name="api-version" content=""', 'name="api-version" content="new.200"'))
    def answer(route):
        path = route.request.url.split('/api')[1]; asked.append(path)
        head = {'x-version': version['api']} if version['api'] else {}
        if path == '/health': return route.fulfill(json=dict(ok=True), headers=head)
        if path == '/me': return route.fulfill(json=dict(isAdmin=True), headers=head)
        api(route)
    ctx.route(URL + '/', page); ctx.route('**/api/**', answer)
    g = ctx.new_page()
    for old in (None, 'old.100'):
        version['api'] = old; asked.clear(); g.goto(URL + '/'); g.wait_for_selector('text=系統更新中'); g.wait_for_timeout(300)
        ok(f'更新中：API 比較舊（{old}）時只顯示等待畫面，不讀資料', asked == ['/me'] and g.locator('nav').count() == 0, asked)
    g.screenshot(path=str(SHOTS / '39-更新中.png'))
    version['api'] = 'new.200'; g.wait_for_selector('.tabs'); ok('更新中：API 換好後自動繼續', '/health' in asked and g.locator('text=系統更新中').count() == 0)
    for fine in ('new.100', 'newer.300'):
        version['api'] = fine; g.goto(URL + '/'); g.wait_for_selector('.tabs'); ok(f'更新中：API 相同或更新（{fine}）時照常使用', True)
    ctx.close()


def test_group(browser):
    """群組：看別人開放的書、設定自己的書要不要開放"""
    ctx = browser.new_context(viewport=dict(width=390, height=844), service_workers='block')
    ctx.route('**/api/**', api); ctx.set_default_timeout(8000)
    g = ctx.new_page(); titles = lambda: g.locator('.shelf .title').all_inner_texts(); wait = lambda: g.wait_for_timeout(500)
    fits = lambda: g.evaluate('document.documentElement.scrollWidth <= innerWidth')
    g.goto(URL); g.wait_for_selector('.shelf > li'); g.click('text=篩選')
    ok('群組：沒有加入時看不到相關選項', g.locator('text=誰的書').count() == 0 and 'owner=' not in queries[-1])
    g.goto(URL + '/settings'); g.wait_for_selector('text=你還沒有加入群組'); ok('群組：設定裡說明還沒加入', g.locator('text=你還沒有加入群組').count() == 1)

    sharing['peers'] = PEERS
    g.goto(URL + '/?q=' + quote('星海')); g.wait_for_selector('.owner')
    ok('群組：搜尋時找得到別人的書，標示是誰的', g.locator('.owner').all_inner_texts() == ['小明'] and 'owner=all' in queries[-1], queries[-1])
    g.screenshot(path=str(SHOTS / '40-群組搜尋.png')); ok('群組：手機不會橫向捲動', fits())
    g.click('.book:has(.owner)'); ok('群組：清單展開後只能看', g.locator('.detail input, .detail >> text=和另一個版本連在一起').count() == 0)
    g.click('.detail >> text=詳細資料'); g.wait_for_selector('.page .notice:has-text("小明的書，只能看")')
    ok('群組：詳細資料沒有任何修改的按鈕', g.locator('.page input, .page .x, .page >> text=/^(編輯|刪除|拆開|加入)$/').count() == 0 and g.locator('.page >> text=和另一個版本連在一起').count() == 0)
    ok('群組：看得到狀態、別名、標籤和放在哪裡', all(g.locator(f'.page >> text={t}').count() for t in ('已閱讀', '星海的盡頭 原名', '借過', '客廳')))
    g.screenshot(path=str(SHOTS / '41-群組的書.png')); g.go_back(); g.wait_for_selector('.page', state='detached')
    g.click('.book:not(:has(.owner)) >> nth=1'); g.click('text=和另一個版本連在一起'); ok('群組：別人的書不能連成同一本', g.locator('.book:has(.owner)').is_disabled()); g.click('.sheet >> text=取消')
    g.click('[aria-label=清除]'); wait(); ok('群組：沒搜尋時只列自己的', 'owner=' not in queries[-1] and g.locator('.owner').count() == 0)
    g.click('text=篩選'); g.select_option('.filters label:has-text("誰的書") select', 'u9'); wait(); ok('群組：看某個人的藏書', titles() == ['小明的星海'] and 'owner=u9' in queries[-1], titles())
    g.screenshot(path=str(SHOTS / '42-某人的藏書.png'))
    g.select_option('.filters label:has-text("誰的書") select', 'mine'); g.fill('input[type=search]', '星海'); wait(); ok('群組：可以只找自己的', 'owner=' not in queries[-1])

    # 開放篩選
    g.click('text=清除篩選'); wait(); pick = g.locator('.filters label:has-text("開放") select'); pick.select_option('closed'); wait()
    ok('開放篩選：搜尋時也只找自己的，不加群組', 'share=closed' in queries[-1] and 'owner=' not in queries[-1] and g.locator('.owner').count() == 0, queries[-1])
    g.screenshot(path=str(SHOTS / '53-開放篩選.png')); ok('開放篩選：算在篩選數量裡', g.locator('.tools >> text=篩選（1）').count() == 1 and fits())
    g.click('text=清除篩選'); wait(); ok('開放篩選：可以清除', 'share=' not in queries[-1] and pick.input_value() == '', queries[-1])

    # 顯示名稱
    g.goto(URL + '/settings'); name, save = g.locator('.share form input'), g.locator('.share form button'); g.wait_for_function("document.querySelector('.share form input').value === '小美'")
    ok('顯示名稱：沒改時不能儲存', save.is_disabled()); before = len(sent)
    name.fill('   '); ok('顯示名稱：不能空白', save.is_disabled())
    name.fill(' 阿美 '); save.click(); g.wait_for_selector('.share >> text=已儲存'); ok('顯示名稱：儲存', sent[before:] == [('PUT', '/sharing/name', dict(name='阿美'))] and name.input_value() == '阿美' and save.is_disabled(), sent[before:])
    ok('顯示名稱：手機不會橫向捲動', fits())

    # 自己的書
    g.goto(URL + '/?book=w1'); g.wait_for_selector('.page .share'); share = g.locator('.page .share')
    ok('開放：詳細資料說明目前的結果', '目前不開放，照你的預設' in share.inner_text() and share.locator('label:has(:checked)').inner_text() == '沒有設定', share.inner_text())
    share.locator('label', has_text='不開放').scroll_into_view_if_needed(); g.screenshot(path=str(SHOTS / '43-開放設定.png'))
    share.locator('label').nth(1).click(); g.wait_for_timeout(200); ok('開放：設定單獨一本', sent[-1] == ('PUT', '/works/w1/share', dict(share='open')), sent[-1])
    g.fill('[aria-label=新的書名別名]', 'Star Sea'); g.press('[aria-label=新的書名別名]', 'Enter'); g.wait_for_timeout(200); ok('書名別名：加入', sent[-1] == ('PUT', '/works/w1/aliases', dict(aliases=['星海的盡頭 原名', 'Star Sea'])), sent[-1])
    g.click('[aria-label="拿掉別名 星海的盡頭 原名"]'); g.wait_for_timeout(200); ok('書名別名：拿掉', sent[-1] == ('PUT', '/works/w1/aliases', dict(aliases=[])), sent[-1])
    g.goto(URL + '/settings'); g.wait_for_selector('.share .segment'); ok('開放：列出每個群組有誰', g.locator('.share .plain li').all_inner_texts() == ['家人\n小明', '讀書會\n小明、小華'], g.locator('.share .plain li').all_inner_texts())
    g.locator('.share').scroll_into_view_if_needed(); g.screenshot(path=str(SHOTS / '44-群組設定.png'))
    g.click('.share .segment label >> nth=1'); g.wait_for_timeout(200); ok('開放：改預設', sent[-1] == ('PUT', '/sharing', dict(share='open')), sent[-1])

    # 整個系列、作者、出版社
    g.goto(URL + '/names'); g.click('[aria-label="編輯 林靜"]'); g.click('.page .share label >> nth=2'); g.wait_for_timeout(100); g.screenshot(path=str(SHOTS / '45-作者開放.png')); before = len(sent)
    g.click('.page .primary'); g.wait_for_selector('.page', state='detached'); ok('開放：設定作者，沒整理過的名稱不會多建對應', sent[before:] == [('PUT', '/authors/share', dict(nameIds=['a2'], share='closed'))], sent[before:])
    g.click('.entries button:has-text("測試作家")'); before = len(sent); g.click('.page .share label >> nth=1'); g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('開放：設定同一人時送出每個名稱', sent[-1] == ('PUT', '/authors/share', dict(nameIds=['a1', 'a4'], share='open')) and len(sent) == before + 2, sent[before:])
    g.click('text=出版社'); g.click('[aria-label="編輯 山海社"]'); before = len(sent); g.click('.page .share label >> nth=2'); g.wait_for_timeout(100); g.screenshot(path=str(SHOTS / '49-出版社開放.png')); g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('開放：設定出版社', sent[before:] == [('PUT', '/publishers/share', dict(nameIds=['n4'], share='closed'))], sent[before:])
    g.click('text=系列'); g.click('[aria-label="編輯 山徑系列"]'); g.click('.page .share label >> nth=1'); g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('開放：設定整個系列', sent[-1][1] == '/series/s3' and sent[-1][2]['share'] == 'open', sent[-1])

    # 新增時設定
    g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card'); ok('新增：提醒群組裡誰也有', g.locator('.notice:has-text("小明也有這本")').count() == 1)
    g.locator('.card .share').scroll_into_view_if_needed(); g.screenshot(path=str(SHOTS / '46-新增時開放.png'))
    g.click('.card .share label >> nth=1'); g.click('.card .primary'); g.wait_for_selector('.card', state='detached'); ok('新增：一起送出開放設定', next(b for m, p, b in reversed(sent) if p == '/books')['share'] == 'open')

    # 系列的前一集帶入譯者
    people = lambda: g.eval_on_selector_all('.card fieldset .row', 'r => r.map((x) => x.querySelector("input").value + ":" + x.querySelector("select").value)')
    g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card'); ok('新增：還沒填系列時不帶譯者', people() == ['陳志文:著'], people())
    g.click('.card .hints button:has-text("山徑")'); g.wait_for_selector('.card >> text=照你的第 2 集帶入'); ok('新增：照前一集帶入譯者', people() == ['陳志文:著', '林譯者:譯', '王譯者:譯'], people())
    g.locator('.card >> text=照你的第 2 集帶入').scroll_into_view_if_needed(); g.screenshot(path=str(SHOTS / '64-帶入譯者.png'))
    g.click('.card .hints button:has-text("綠野文庫")'); g.wait_for_selector('.card >> text=照你的第 2 集帶入', state='detached'); ok('新增：換成別的系列，帶入的譯者會拿掉', people() == ['陳志文:著'], people())
    g.click('.card .hints button:has-text("山徑")'); g.wait_for_selector('.card >> text=照你的第 2 集帶入'); g.fill('.card [aria-label="第 2 位作者"]', '改過的人'); g.fill('.card input[type=number]', '4'); g.wait_for_timeout(700)
    ok('新增：改過帶入的譯者就不再動它', people() == ['陳志文:著', '改過的人:譯', '王譯者:譯'] and g.locator('.card >> text=照你的第 2 集帶入').count() == 0, people())
    g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card'); g.click('text=新增作者、譯者或推薦人'); g.fill('.card [aria-label="第 2 位作者"]', '自己填的'); g.click('.card .hints button:has-text("山徑")'); g.wait_for_timeout(700)
    ok('新增：已經有譯者就不帶入', people() == ['陳志文:著', '自己填的:譯'], people())

    g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card'); g.click('text=新增作者、譯者或推薦人'); g.click('.card .hints button:has-text("山徑")'); g.wait_for_timeout(700)
    ok('新增：正要打字的空白列不會被搶走', people() == ['陳志文:著', ':譯'], people())

    # 書目查得到的原文書名、分類、分級和裝訂。別名會先填好，其他只是建議
    state['extra'] = dict(originalTitle='Notes from the Trail', category='漫畫', restricted=True, binding='平裝首刷限定版', ebook=False)
    g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card')
    ok('新增：原文書名先填成別名', g.locator('.card .taglist li:has-text("Notes from the Trail")').count() == 1)
    ok('新增：標籤、分級和裝訂不會自動套用', g.locator('.card [aria-label="拿掉標籤 漫畫"]').count() == 0 and g.locator('.card .share input >> nth=0').is_checked() and g.input_value('.card input[placeholder^="錯印版"]') == '')
    g.locator('.card [aria-label="這個 ISBN 的裝訂"]').scroll_into_view_if_needed(); g.screenshot(path=str(SHOTS / '62-書目的建議.png'))
    g.click('.card [aria-label="加上標籤 漫畫"]'); g.click('.card >> text="平裝首刷限定版"'); g.click('.card >> text=不開放給群組'); g.wait_for_timeout(100)
    ok('新增：用過的建議會消失', g.locator('.card [aria-label="建議的標籤"], .card [aria-label="這個 ISBN 的裝訂"], .card >> text=不開放給群組').count() == 0)
    g.set_viewport_size(dict(width=320, height=640)); width = g.evaluate('document.documentElement.scrollWidth'); g.screenshot(path=str(SHOTS / '63-書目的建議320.png'), full_page=True); ok('新增：書目的建議 320px 不會橫向捲動', width == 320, width); g.set_viewport_size(dict(width=390, height=844))
    g.click('.card .primary'); g.wait_for_selector('.card', state='detached'); b = next(b for m, p, b in reversed(sent) if p == '/books')
    ok('新增：送出採用的建議', (b['aliases'][0], b['tags'], b['copyNote'], b['share']) == ('Notes from the Trail', ['漫畫'], '平裝首刷限定版', 'closed'), b)
    state['extra'] = dict(originalTitle='', category='', restricted=False, binding='', ebook=True); g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card')
    ok('新增：電子書的 ISBN 先選電子書', g.locator('.card input[value=ebook]').is_checked() and g.locator('.card >> text=這本是限制級').count() == 0); state.pop('extra')

    g.set_viewport_size(dict(width=1440, height=900)); g.goto(URL + '/?q=' + quote('星海') + '&book=w8'); g.wait_for_selector('.owner'); g.wait_for_selector('text=小明的書，只能看'); g.wait_for_timeout(200)
    ok('群組：電腦版篩選排成兩列，選項沒有被切掉', fits() and len({round(b['y']) for b in (x.bounding_box() for x in g.locator('.filters label').all())}) == 2 and g.locator('.filters select').last.bounding_box()['width'] > 110); g.screenshot(path=str(SHOTS / '47-群組電腦版.png'))
    g.set_viewport_size(dict(width=320, height=640)); g.goto(URL + '/?q=' + quote('星海')); g.wait_for_selector('.owner'); ok('群組：320px 不會橫向捲動', fits())
    g.click('.tools .row > button >> nth=-1'); g.wait_for_selector('.covers .owner'); g.wait_for_timeout(200); g.locator('.owner').scroll_into_view_if_needed(); ok('群組：封面牆也標示是誰的，名字沒有被切掉', fits() and g.locator('.owner').evaluate('e => e.scrollWidth <= e.clientWidth')); g.screenshot(path=str(SHOTS / '48-群組封面牆.png'))
    sharing['peers'] = []
    ctx.close()


def test_check(browser):
    """檢查重複：比對 ISBN，沒有時比對書名，不能修改"""
    ctx = browser.new_context(viewport=dict(width=390, height=844), service_workers='block'); ctx.set_default_timeout(8000)
    HAVE, THEIR, NONE, NEAR, SLOW = ISBN, '9789571234564', '9789571234571', '9789571234588', '9789571234595'
    row = lambda w, isbn: dict(w, editions=[dict(e, isbn=isbn) for e in w['editions']])
    # NEAR：說明裡提到這個號碼，但不是這本書
    books = {HAVE: [WORKS[0], THEIRS], THEIR: [row(THEIRS, THEIR)], NONE: [], NEAR: [WORKS[2]]}
    # NONE：查得到書名但沒有這本。NEAR：自己有別的版本。VAGUE：書名沒寫集數。其他的查不到書名
    VAGUE = '9789571234601'
    alike = {NONE: dict(title='沒有的書', items=[]), NEAR: dict(title='山徑筆記: 在雲裡走路', items=[WORKS[2]]), VAGUE: dict(title='星海的盡頭', items=[], volumes=[1, 2, 5]), THEIR: dict(title='小明的星海', items=[row(THEIRS, THEIR)])}
    asked, state_ = [], dict(fail=False)
    def answer(route):
        path = route.request.url.split('/api')[1]; asked.append((route.request.method, path))
        if path.startswith('/similar/'): return route.fulfill(json=alike.get(path.split('/')[-1], dict(title=None, items=[])))
        if not path.startswith('/books?'): return api(route)
        if state_['fail']: return route.fulfill(status=500, body='')
        found = next((v for k, v in books.items() if f'q={k}' in path), []); return route.fulfill(json=dict(total=len(found), items=found))
    ctx.route('**/api/**', answer); sharing['peers'] = PEERS
    g = ctx.new_page(); fits = lambda: g.evaluate('document.documentElement.scrollWidth <= innerWidth')
    cards = lambda: g.locator('.checked .card strong').all_inner_texts()
    g.goto(URL + '/settings'); g.wait_for_selector('.share'); g.evaluate("void (navigator.mediaDevices && (navigator.mediaDevices.getUserMedia = () => new Promise(() => {})))")
    g.click('nav >> text=掃描'); g.click('text=只檢查重複'); g.wait_for_selector('h1:has-text("檢查重複")'); ok('檢查：從掃描頁點進去，底部仍然在掃描', 'check=1' in g.url and g.locator('nav .router-link-active').inner_text().strip() == '掃描')
    def enter(s): g.fill('[aria-label=ISBN]', s); g.click('form >> text=檢查'); g.wait_for_timeout(250)
    enter(HAVE); ok('檢查：自己有的，也列出群組誰有', cards() == ['你已經有了'] and g.locator('.checked .title').all_inner_texts() == ['星海的盡頭', '小明的星海'] and g.locator('.checked .owner').all_inner_texts() == ['小明'], cards())
    ok('檢查：ISBN 已經找到就不再比對書名', not any(p.startswith('/similar') for _, p in asked))
    ok('檢查：看得到紙本或電子書和放在哪裡', '紙本 書房 A3、電子書 Readmoo 讀墨' in g.locator('.checked .card').inner_text(), g.locator('.checked .card').inner_text())
    enter(THEIR); enter(NONE); ok('檢查：最新的在上面，分得出是誰有', cards() == ['沒有找到這本', '小明有這本', '你已經有了'], cards())
    ok('檢查：同一本不會因為書名也相同而列兩次', g.locator('.checked .card >> nth=1').locator('.title').count() == 1)
    g.screenshot(path=str(SHOTS / '54-檢查重複.png'), full_page=True); ok('檢查：手機不會橫向捲動', fits())
    enter(NEAR); ok('檢查：ISBN 不同但書名相同時，說可能有', cards()[0] == '你可能已經有了' and '書名相同，ISBN 不同' in g.locator('.checked .card').first.inner_text(), cards()); g.screenshot(path=str(SHOTS / '56-可能已經有.png'))
    enter(HAVE); ok('檢查：同一本再查一次移到最上面，不重複列出', cards() == ['你已經有了', '你可能已經有了', '沒有找到這本', '小明有這本'], cards())
    enter('0-306-40615-2'); ok('檢查：10 碼和連字號轉成 13 碼', len(cards()) == 4 and f'q={ISBN}' in asked[-1][1], asked[-1])
    count = len(asked); enter('9780306406158'); enter('0306406153'); ok('檢查：打錯時說不正確，不會說沒有', len(asked) == count and g.locator('main > div > [role=alert]').inner_text() == 'ISBN 不正確，請再檢查一次。' and len(cards()) == 4)
    state_['fail'] = True; enter(SLOW); ok('檢查：查詢失敗不會說沒有', '伺服器錯誤' in cards()[0], cards()); state_['fail'] = False; g.click('text=再試一次'); g.wait_for_timeout(250); ok('檢查：可以再試一次，查不到書名時說明只比對了 ISBN', cards()[0] == '沒有這個 ISBN' and '只比對了 ISBN' in g.locator('.checked .card').first.inner_text())
    enter(VAGUE); ok('檢查：書名沒寫集數時列出已經有的集數', cards()[0] == '你有同名的書，請核對集數' and '第 1、2、5 集' in g.locator('.checked .card').first.inner_text(), cards()); g.screenshot(path=str(SHOTS / '57-集數不明.png'))
    ok('檢查：沒有送出任何修改', all(m == 'GET' and not p.startswith('/lookup') for m, p in asked), asked)
    ok('檢查：清單上沒有可以修改的東西', g.locator('.checked button, .checked input, .checked a').count() == 0)
    g.set_viewport_size(dict(width=320, height=640)); ok('檢查：320px 不會橫向捲動', fits())
    g.set_viewport_size(dict(width=1440, height=900)); g.wait_for_timeout(200); g.screenshot(path=str(SHOTS / '55-檢查電腦版.png')); ok('檢查：電腦版結果在右邊', fits() and g.locator('.checked').bounding_box()['x'] > g.locator('form').bounding_box()['x'] + 300)
    g.click('text=回到新增'); g.wait_for_selector('.checked', state='detached'); ok('檢查：回到新增', 'check' not in g.url and g.locator('text=沒有 ISBN，直接手動新增').count() == 1)
    sharing['peers'] = []; ctx.close()


def test_organize(browser):
    """從詳細資料直接整理作者、出版社、集團和系列，關閉後回到同一本書"""
    ctx = browser.new_context(viewport=dict(width=390, height=844), service_workers='block')
    ctx.route('**/api/**', api); ctx.set_default_timeout(8000)
    g = ctx.new_page(); asked, answer = [], [True]
    g.on('dialog', lambda d: (asked.append(d.message), d.accept() if answer[0] else d.dismiss()))
    top = lambda: g.locator('.page h1').all_inner_texts()
    opened = lambda title: g.wait_for_selector(f'.page:has(h1:text-is("{title}")) form')
    closed = lambda: (g.wait_for_function("document.querySelectorAll('.page').length === 1"), g.wait_for_timeout(200))
    fits = lambda: g.evaluate("document.documentElement.scrollWidth <= innerWidth && [...document.querySelectorAll('.page')].every(p => p.scrollWidth <= p.clientWidth)")
    g.goto(URL); g.click('.book >> nth=0'); g.click('.detail >> text=詳細資料'); g.wait_for_selector('.page dl'); card = g.locator('.page .card >> nth=0')
    labels = [b.get_attribute('aria-label') for b in card.locator('.organize').all()]
    ok('整理按鈕：作者、出版社、集團和每一層系列', [x.split()[1][:3] for x in labels] == ['筆名甲', '林靜', '青空文', '大集團', '大宇宙', '星海系'], labels)
    ok('整理按鈕：手機不會橫向捲動', fits()); card.scroll_into_view_if_needed(); g.screenshot(path=str(SHOTS / '52-整理按鈕.png'))

    g.click('[aria-label="整理 筆名甲"] >> nth=0'); opened('整理作者'); g.wait_for_timeout(300); g.screenshot(path=str(SHOTS / '53-整理作者.png'))
    member = g.locator('.page').last.locator('.pick >> nth=0').inner_text(); ok('整理作者：開的是同一人的編輯畫面', '筆名甲' in member and '甲仔' in member and fits(), member)
    g.go_back(); closed(); ok('整理作者：上一頁只關掉這一層', top() == ['詳細資料'] and 'book=w1' in g.url and 'edit=' not in g.url and not asked, g.url)
    g.click('[aria-label="整理 筆名甲"] >> nth=0'); opened('整理作者'); g.click('.page [aria-label="移出 甲仔"]'); answer[0] = False
    g.locator('.page').last.locator('text=返回').click(); g.wait_for_timeout(200); ok('整理作者：有修改時先問，取消就留著', len(asked) == 1 and len(top()) == 2, asked)
    g.go_back(); g.wait_for_timeout(300); ok('整理作者：上一頁也會先問', len(asked) == 2 and len(top()) == 2 and 'edit=author' in g.url, asked)
    answer[0] = True; before = len(sent); g.locator('.page').last.locator('text=返回').click(); closed(); ok('整理作者：放棄只問一次，回到同一本書', len(asked) == 3 and top() == ['詳細資料'] and 'book=w1' in g.url and len(sent) == before, asked)
    g.click('[aria-label="整理 林靜"] >> nth=0'); opened('整理作者'); g.fill('.page input[type=search]', 'Lin Ching'); g.click('.page [aria-label="加入 Lin Ching"]'); g.locator('.page').last.locator('.primary').click(); closed()
    ok('整理作者：儲存後不再問，回到同一本書', sent[-1][:2] == ('POST', '/authors/link') and sent[-1][2]['nameIds'] == ['a2', 'a3'] and len(asked) == 3 and 'edit=' not in g.url, sent[-1])

    for label, title, url in (('整理 青空文化', '整理出版社', '/publishers/u1'), ('整理 大集團', '整理集團', '/publishers/groups/g1'), ('整理 大宇宙', '整理系列', '/series/s4'), ('整理 星海系列', '整理系列', '/series/s1')):
        g.click(f'[aria-label^="{label}"] >> nth=0'); opened(title); g.locator('.page').last.locator('.primary').click(); closed(); ok(f'{label}：開對一組並且存得進去', sent[-1][:2] == ('PUT', url), sent[-1][:2])
    card.locator('text=編輯').click(); g.wait_for_selector('.page .card form'); ok('整理按鈕：編輯書的時候不顯示', g.locator('.organize').count() == 0)
    g.goto(URL + '/?book=w1&edit=author&name=' + quote('沒有這個人')); g.wait_for_selector('.page [role=alert]:has-text("找不到這個名稱")'); g.locator('.page').last.locator('text=返回').click(); closed(); ok('整理：名稱不存在時說明，關閉後還是那本書', top() == ['詳細資料'] and 'book=w1' in g.url)

    g.set_viewport_size(dict(width=1280, height=800)); g.goto(URL + '/?book=w1'); g.click('.page [aria-label="整理 林靜"] >> nth=0'); opened('整理作者'); g.wait_for_timeout(300); g.screenshot(path=str(SHOTS / '54-寬整理作者.png'))
    front = lambda: g.evaluate("(() => { const p = [...document.querySelectorAll('.page')].at(-1), r = p.getBoundingClientRect(); return p.matches(':modal') && p.contains(document.elementFromPoint(r.x + r.width / 2, r.y + 100)) })()")
    ok('寬：整理畫面浮在右欄上面', front())
    g.set_viewport_size(dict(width=820, height=1180)); g.wait_for_timeout(400); a = front(); g.set_viewport_size(dict(width=1280, height=800)); g.wait_for_timeout(400); ok('轉向之後還是在最上面', a and front())
    g.keyboard.press('Escape'); closed(); ok('寬：Esc 只關掉整理畫面', top() == ['詳細資料'] and 'book=w1' in g.url)
    g.set_viewport_size(dict(width=320, height=640)); g.goto(URL + '/?book=w1'); g.wait_for_selector('.page dl'); ok('整理按鈕：320px 不會橫向捲動', fits())

    g.goto(URL); g.click('text=篩選'); g.select_option('.filters label:has-text("系列") select', 'none'); g.wait_for_timeout(500)
    ok('篩選：沒有系列的書', g.locator('.shelf .title').all_inner_texts() == ['山徑筆記'] and 'series=none' in queries[-1] and g.locator('.filters label:has-text("系列") option').all_inner_texts()[:2] == ['全部', '沒有系列'], queries[-1])
    ctx.close()


def test_translators(browser):
    """替缺譯者的書補譯者：只有勾選的才寫入"""
    ctx = browser.new_context(viewport=dict(width=390, height=844), service_workers='block')
    ctx.route('**/api/**', api); ctx.set_default_timeout(8000); state.pop('filled', None)
    g = ctx.new_page(); errors = []; g.on('pageerror', lambda e: errors.append(str(e)))
    fits = lambda: g.evaluate('document.documentElement.scrollWidth <= innerWidth')
    button = lambda: g.inner_text('.sheet .primary')
    row = lambda text: g.locator('.fill .checks > li', has_text=text)
    g.goto(URL + '/names'); g.click('text=替書補上譯者'); g.wait_for_selector('.fill .checks')
    ok('補譯者：從整理作者打開', 'fill=' in g.url and g.locator('h1').inner_text() == '補譯者' and g.locator('.fill h2').count() == 3)
    ok('補譯者：只有 ISBN 相同的先勾好', button() == '補上 2 本的譯者' and g.locator('.fill .checks input:checked').count() == 2, button())
    ok('補譯者：寫出譯者和依據', all(x in row('星海系列').last.inner_text() for x in ('林譯者', '你的藏書', '3 本')) and fits(), row('星海系列').last.inner_text()); g.screenshot(path=str(SHOTS / '55-補譯者.png'), full_page=True)
    row('書名非常長').locator('input >> nth=0').check(); ok('補譯者：一次勾整個系列', button() == '補上 7 本的譯者', button())
    row('書名非常長').locator('summary').click(); row('書名非常長').locator('ul input >> nth=1').uncheck()
    ok('補譯者：可以取消其中一本', button() == '補上 6 本的譯者' and '勾了 4 本' in row('書名非常長').inner_text() and row('書名非常長').locator('input >> nth=0').evaluate('e => e.indeterminate'), button())
    g.click('[aria-label="照同系列的其他集推測：全部勾選"]'); more = button(); g.click('[aria-label="照同系列的其他集推測：全部取消"]'); ok('補譯者：整段勾選和取消', more == '補上 10 本的譯者' and button() == '補上 2 本的譯者', (more, button()))
    row('遠方的來信').locator('input').check(); g.click('.sheet .primary'); g.wait_for_selector('text=已補上 3 本的譯者')
    ok('補譯者：只送出勾選的', sent[-1] == ('POST', '/translators', dict(items=[dict(bookId='t1', names=['林譯者']), dict(bookId='t2', names=['王譯者']), dict(bookId='t3', names=['陳譯者'])])), sent[-1])
    ok('補譯者：寫入後重新整理清單', g.locator('.fill h2').count() == 1 and g.locator('.sheet').count() == 0)
    g.go_back(); g.wait_for_selector('.segment.five'); ok('補譯者：上一頁回到整理', 'fill=' not in g.url)
    g.set_viewport_size(dict(width=320, height=640)); g.goto(URL + '/names?fill=translators'); g.wait_for_selector('.fill .checks'); ok('補譯者：320px 不會橫向捲動', fits())
    g.set_viewport_size(dict(width=1440, height=900)); g.click('.fill .checks input >> nth=0'); g.wait_for_timeout(300); g.screenshot(path=str(SHOTS / '56-寬補譯者.png'), full_page=True); ok('寬：補譯者', fits() and errors == [], errors)
    state['filled'] = {h['bookId'] for h in TRANSLATORS}; g.reload(); g.wait_for_selector('text=沒有找到可以補的書'); ok('補譯者：沒有可以補的書', g.locator('.sheet').count() == 0)
    state.pop('filled'); ctx.close()


def test_cover(browser):
    """自己上傳封面、書名和別名交換"""
    Image.new('RGBA', (2000, 3000), (40, 90, 120, 255)).save(TMP / 'cover.png'); (TMP / 'bad.png').write_text('x')
    exif = Image.Exif(); exif[0x010F] = 'CameraMaker'; exif[0x0112] = 6; Image.new('RGB', (3000, 2000), (200, 60, 40)).save(TMP / 'photo.jpg', exif=exif)   # 6：手機直拍，要轉正
    ctx = browser.new_context(viewport=dict(width=390, height=844), service_workers='block')
    ctx.route('**/api/**', api); ctx.set_default_timeout(8000)
    # Playwright 在 WebKit 讀不到二進位的請求內容，所以從頁面裡拿
    ctx.add_init_script('const real = fetch; window.fetch = (u, o) => { if (o?.body instanceof Blob) window.uploaded = o.body; return real(u, o) }')
    g = ctx.new_page(); g.goto(URL + '/?book=w3'); g.wait_for_selector('.page .card'); pick = g.locator('.page .card input[type=file]')
    pick.set_input_files(TMP / 'photo.jpg'); g.wait_for_function('window.uploaded'); g.wait_for_timeout(300)
    raw = bytes(g.evaluate('uploaded.arrayBuffer().then((b) => [...new Uint8Array(b)])')); got = Image.open(io.BytesIO(raw))
    ok('封面：縮小成 JPEG 再上傳，照片轉正', sent[-1] == ('PUT', '/books/b4/cover', 'image/jpeg') and got.format == 'JPEG' and got.size == (600, 900), (sent[-1], got.size))
    ok('封面：去掉照片裡的資訊', len(got.getexif()) == 0 and b'CameraMaker' not in raw)
    before = len(sent); pick.set_input_files(TMP / 'bad.png'); g.wait_for_selector('.page [role=alert]'); ok('封面：不是圖片時說明原因，也不會送出', len(sent) == before and '不是可以用的圖片' in g.locator('.page [role=alert]').inner_text())
    WORKS[2]['coverUrl'] = '/api/covers/b4?v=1'; g.goto(URL + '/?book=w3'); g.wait_for_selector('.page img.cover'); g.wait_for_timeout(300); g.screenshot(path=str(SHOTS / '50-自己的封面.png'))
    g.click('text=移除上傳的封面'); g.wait_for_timeout(200); ok('封面：可以移除', sent[-1][:2] == ('DELETE', '/books/b4/cover'), sent[-1]); WORKS[2]['coverUrl'] = None
    w1 = WORKS[0]; a, b = w1['editions']; wide = lambda: g.evaluate("document.querySelector('.page').scrollWidth"); card = lambda n: g.locator(f'.page .card >> nth={n}'); use = 'text=清單改用這張封面'
    b['cover'] = w1['listed'] = '/api/covers/b2?v=1'; g.goto(URL + '/?book=w1'); g.wait_for_selector('.page .edition .cover')
    ok('封面：有好幾個版本時各自顯示，只有一張時不用選', g.locator('.page .cover').count() == 1 and card(1).locator('.cover').count() == 1 and g.locator(use).count() == 0)
    a['cover'] = w1['listed'] = '/api/covers/b1?v=1'; g.reload(); g.wait_for_selector(use)
    ok('封面：說明清單用的是哪個版本', '清單和封面牆用這張' in card(0).inner_text() and g.locator(use).count() == 1); g.locator('.edition').first.scroll_into_view_if_needed(); g.wait_for_timeout(200); g.screenshot(path=str(SHOTS / '58-各版本的封面.png'))
    w1['listed'] = b['cover']; card(1).locator(use).click(); g.wait_for_function("document.querySelectorAll('.page .card')[1].innerText.includes('清單和封面牆用')"); ok('封面：可以指定清單用哪個版本的', ('PUT', '/books/b2/main-cover') in [x[:2] for x in sent[-3:]], sent[-3:])
    # 同一個 ISBN 的兩本
    b.pop('cover'); w1['listed'] = a['cover']; a['copies'].append(dict(a['copies'][0], id='cb9', note='紀念精裝版')); g.reload(); g.wait_for_selector('.copies li'); li = lambda n: g.locator(f'.copies li >> nth={n}')
    ok('封面：同一個 ISBN 有兩本時各自列出，還沒換之前共用', g.locator('.copies .cover').count() == 2 and '紀念精裝版' in li(1).inner_text() and g.locator(use).count() == 0 and g.locator('.edition .cover').count() == 0)
    g.evaluate('delete window.uploaded'); li(1).locator('input[type=file]').set_input_files(TMP / 'photo.jpg'); g.wait_for_function('window.uploaded'); g.wait_for_timeout(300); ok('封面：只換那一本的', sent[-1][:2] == ('PUT', '/copies/cb9/cover'), sent[-1])
    a['copies'][1]['coverUrl'] = '/api/covers/cb9?v=1'; g.reload(); g.wait_for_selector(use); ok('封面：換過的那本可以給清單用，也可以改回共用的', li(1).locator(use).count() == 1 and li(1).locator('text=改回共用的封面').count() == 1 and '清單和封面牆用這張' in li(0).inner_text())
    li(1).scroll_into_view_if_needed(); g.wait_for_timeout(200); g.screenshot(path=str(SHOTS / '59-同一個ISBN的兩本.png'))
    li(1).locator(use).click(); g.wait_for_timeout(200); ok('封面：清單改用某一本的', ('PUT', '/copies/cb9/main-cover') in [x[:2] for x in sent[-3:]], sent[-3:]); li(1).locator('text=改回共用的封面').click(); g.wait_for_timeout(200); ok('封面：改回共用的', ('DELETE', '/copies/cb9/cover') in [x[:2] for x in sent[-3:]], sent[-3:])
    g.set_viewport_size(dict(width=320, height=640)); g.wait_for_timeout(300); g.screenshot(path=str(SHOTS / '61-每一本的封面320.png')); ok('封面：每一本的封面 320px 不會橫向捲動', wide() == 320, wide()); g.set_viewport_size(dict(width=390, height=844))
    a['copies'].pop(); a.pop('cover'); w1.pop('listed')
    g.goto(URL + '/?book=w1'); g.click('[aria-label="把 星海的盡頭 原名 設為書名"]'); g.wait_for_timeout(200); ok('書名別名：和書名交換', sent[-1] == ('POST', '/works/w1/title', dict(alias='星海的盡頭 原名')), sent[-1])
    g.locator('.page .tags >> nth=1').scroll_into_view_if_needed(); g.screenshot(path=str(SHOTS / '51-別名交換.png'))
    for fails in (False, True):
        state['cover_fails'] = fails; g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card'); g.set_input_files('.card input[type=file]', TMP / 'photo.jpg'); g.wait_for_selector('.card .head img[src^="blob:"]')
        if not fails: g.screenshot(path=str(SHOTS / '52-新增時上傳封面.png'))
        before = len(sent); g.click('.card .primary'); g.wait_for_selector('.card', state='detached'); names = [x[1] for x in sent[before:]]
        ok(f'新增：書存好後才上傳封面{"，失敗時說明書已經加入" if fails else ""}', names == ['/books', '/books/x/cover'] and (g.locator('[role=alert]:has-text("書已加入，但封面沒有上傳")').count() == 1) == fails, names)
    state['cover_fails'] = False
    state['owned'] = dict(id='b4', title='山徑筆記'); g.goto(URL + '/scan'); g.fill('[aria-label=ISBN]', ISBN); g.click('text=查詢'); g.wait_for_selector('.card >> text=上傳這本的封面'); g.set_input_files('.card input[type=file]', TMP / 'photo.jpg'); g.wait_for_selector('.card .head img[src^="blob:"]'); g.screenshot(path=str(SHOTS / '60-再加一本.png'))
    before = len(sent); g.click('.card .primary'); g.wait_for_selector('.card', state='detached'); names = [x[1] for x in sent[before:]]; ok('新增：已經有的書再加一本時，封面只給新的那本', names == ['/books', '/copies/cx/cover'], names); state['owned'] = None
    g.set_viewport_size(dict(width=320, height=640)); g.goto(URL + '/?book=w1'); g.wait_for_selector('.page .swap'); width = g.evaluate("document.querySelector('.page').scrollWidth"); ok('封面和別名：320px 不會橫向捲動', width == 320, width)
    ctx.close()


def test_loading(browser):
    """進度條、轉圈圈、捲到底自動載入"""
    many = [work(f'm{i}', f'第 {i} 本', '筆名甲', None, None, 'unread', 'ebook', [edition(f'mb{i}', f'第 {i} 本', 'ebook', 'Readmoo 讀墨', '青空文化')]) for i in range(130)]
    held, asked, state = [], [], dict(hold=True, fail=False)

    def slow(route):
        if '/api/books?' not in route.request.url: return api(route)
        if state['hold']: return held.append(route)
        give(route)

    def give(route):
        q = dict(x.split('=') for x in route.request.url.split('?')[1].split('&')); start = int(q['offset']); asked.append(start)
        if state['fail']: return route.fulfill(status=503, body='')
        route.fulfill(json=dict(total=len(many), items=many[start:start + int(q['limit'])]))

    def release():
        state['hold'] = False
        while held: give(held.pop())

    ctx = browser.new_context(viewport=dict(width=390, height=844), service_workers='block')
    ctx.route('**/api/**', slow); ctx.set_default_timeout(8000)
    g = ctx.new_page(); rows = g.locator('.shelf > li'); bar = g.locator('.loadbar')
    count = lambda n: g.wait_for_function('n => document.querySelectorAll(".shelf > li").length === n', arg=n)
    end = lambda: g.evaluate('scrollTo(0, document.documentElement.scrollHeight)')
    g.goto(URL); g.wait_for_selector('main .loading'); g.wait_for_timeout(400); g.screenshot(path=str(SHOTS / '31-載入中.png'))
    ok('載入：請求還沒完成時有進度條和轉圈圈', bar.is_visible() and g.evaluate("getComputedStyle(document.querySelector('.loading'), '::before').animationName") == 'spin')
    release(); count(50); g.wait_for_timeout(500); ok('載入：完成後都收起來，沒捲動就不會多載入', bar.count() == 0 and g.locator('.loading').count() == 0 and asked == [0], asked)
    state['hold'] = True; end(); g.wait_for_selector('.more[aria-busy=true]'); g.wait_for_timeout(300); g.screenshot(path=str(SHOTS / '32-自動載入更多.png'))
    ok('手機：捲到底自動載入，載入中只送一次', len(held) == 1 and bar.is_visible(), len(held))
    release(); count(100); g.wait_for_timeout(500); ok('手機：一次只多載入一頁', asked == [0, 50], asked)
    state['fail'] = True; end(); g.wait_for_selector('[role=alert]'); g.wait_for_timeout(500); ok('手機：載入失敗就停下來，留著按鈕', asked == [0, 50, 100] and g.locator('.more').inner_text() == '再載入一些', asked)
    state['fail'] = False; g.click('.more'); count(130); ok('手機：按了再試一次，全部載入後沒有按鈕', g.locator('.more').count() == 0)

    # 往回捲就浮出搜尋和篩選
    def to(y): g.evaluate('y => scrollTo(0, y)', y); g.wait_for_timeout(300)
    tools = lambda: g.locator('.tools').bounding_box()
    hidden = lambda: tools()['y'] + tools()['height'] <= 0
    first = lambda: g.evaluate("[...document.querySelectorAll('.work')].find((b) => b.getBoundingClientRect().bottom > document.querySelector('.tools').getBoundingClientRect().bottom + 1).querySelector('.title').textContent")
    to(0); start = tools(); to(3000); ok('浮動：往下捲會收起', hidden(), tools())
    to(2970); ok('浮動：只往回一點點不會出現', hidden(), tools())
    to(2940); ok('浮動：往回捲一小段就出現在最上面', tools()['y'] == 0 and g.locator('.tools input[type=search]').is_visible(), tools()); g.screenshot(path=str(SHOTS / '33-浮動工具列.png'))
    at = rows.nth(40).bounding_box()['y']; g.click('text=篩選'); g.wait_for_selector('.filters'); g.wait_for_timeout(200)
    ok('浮動：打開篩選時清單不會跳動', rows.nth(40).bounding_box()['y'] == at and tools()['y'] == 0); g.screenshot(path=str(SHOTS / '34-浮動篩選.png'))
    to(2990); ok('浮動：再往下捲就收起，篩選也關掉', hidden() and g.locator('.filters').count() == 0, tools())
    to(2900); name = first(); g.click('[aria-label=改成封面牆]'); g.wait_for_timeout(400); ok('浮動：換成封面牆還停在同一本附近，工具列還在', tools()['y'] == 0 and abs(int(first().split()[1]) - int(name.split()[1])) <= 3, (name, first()))
    name = first(); g.click('[aria-label=改成清單]'); g.wait_for_timeout(400); ok('浮動：換回清單也一樣', tools()['y'] == 0 and first() == name, (name, first()))
    g.click('.tabs >> text=閱讀中'); g.wait_for_timeout(700); ok('浮動：換條件就回到清單開頭', count(50) and first() == '第 0 本' and tools()['y'] >= -1, (first(), tools()))
    g.click('.tabs >> text=全部'); g.wait_for_timeout(600); to(3000); to(0); ok('浮動：捲回最上面時和原本一樣', tools() == start, (start, tools()))
    g.set_viewport_size(dict(width=320, height=568)); to(3000); to(2900); g.click('text=篩選'); g.wait_for_selector('.filters'); box = g.locator('.filters').bounding_box()
    ok('浮動：320px 不會橫向捲動，篩選不會超出畫面', g.evaluate('document.documentElement.scrollWidth') == 320 and box['y'] + box['height'] <= 568, box); g.set_viewport_size(dict(width=390, height=844)); g.reload(); count(50)

    g.click('.book >> nth=0'); state['hold'] = True; ctx.route('**/api/works/**', lambda r: held.append(r)); g.click('.detail >> text=詳細資料'); g.wait_for_selector('.page .loadbar'); g.wait_for_timeout(400)
    ok('載入：全頁畫面上也看得到進度條', g.evaluate("(() => { const b = document.querySelector('.page .loadbar').getBoundingClientRect(); return b.top === 0 && b.width === innerWidth })()")); ctx.unroute('**/api/works/**')
    held.clear(); state['hold'] = False

    for width, height, name in ((820, 1180, '平板'), (1280, 800, '電腦'), (2560, 1440, '2K')):
        g.set_viewport_size(dict(width=width, height=height)); asked.clear(); g.goto(URL); g.wait_for_selector('.more'); g.wait_for_timeout(700); start = list(asked)
        ok(f'{name}：沒捲動時不會多載入', start == [0] or name == '2K', start)
        roll = lambda: g.evaluate("(() => { const m = document.querySelector('.library'); m.scrollTo(0, m.scrollHeight); scrollTo(0, document.documentElement.scrollHeight) })()")
        g.screenshot(path=str(SHOTS / f'53-{name}-清單.png'))
        roll(); count(100) if len(start) == 1 else None; g.wait_for_timeout(500); ok(f'{name}：捲到底自動載入，一次一頁', len(asked) == len(start) + 1, (start, asked)); roll(); count(130); ok(f'{name}：全部載入', g.locator('.more').count() == 0)
    ctx.close()


def test_wide(browser):
    """iPad 和電腦的版面"""
    ctx = browser.new_context(viewport=dict(width=1280, height=800), service_workers='block')
    ctx.route('**/api/**', api); ctx.set_default_timeout(8000)
    g, errors, asked, answer = ctx.new_page(), [], [], [True]
    g.on('pageerror', lambda e: errors.append(str(e)))
    g.on('dialog', lambda d: (asked.append(d.message), d.accept() if answer[0] else d.dismiss()))
    shot = lambda n: (g.wait_for_timeout(300), g.screenshot(path=str(SHOTS / f'{n}.png')))
    box = lambda s: g.locator(s).first.bounding_box()
    modal = lambda: g.evaluate("document.querySelector('.page').matches(':modal')")
    name = '.page .card label:has-text("書名") input'

    g.goto(URL + '/names'); g.click('nav >> text=藏書'); g.wait_for_selector('.shelf > li')
    ok('寬：導覽列在左側', box('nav')['x'] == 0 and box('nav')['height'] == 800 and box('main')['x'] >= box('nav')['width'])
    ok('寬：篩選直接列出', g.locator('.filters select').count() == 6 and g.locator('button:has-text("篩選")').count() == 0); shot('20-寬藏書')
    before = box('.shelf'); g.click('.book >> nth=0'); g.wait_for_selector('.page dl')
    ok('寬：詳細資料在右欄，清單不動也不展開', box('.page')['x'] >= before['x'] + before['width'] and box('.shelf') == before and g.locator('.detail').count() == 0); shot('21-寬詳細資料')
    g.click('.book >> nth=2'); g.wait_for_selector('.page h2:has-text("山徑筆記")'); ok('寬：點另一本就換內容', g.locator('.book[aria-current]').count() == 1 and 'book=w3' in g.url)
    g.go_back(); g.wait_for_selector('.dock'); ok('寬：換過書，按一次上一頁就回到清單', 'book=' not in g.url and g.locator('.shelf > li').count() == 3)

    g.click('.book >> nth=0'); g.click('.page .card >> nth=0 >> text=編輯'); g.wait_for_selector(name)
    g.click('.book >> nth=2'); g.wait_for_selector('.page h2:has-text("山徑筆記")'); ok('寬：沒改過就直接換書', asked == [], asked or '')
    g.click('.book >> nth=0'); g.click('.page .card:has-text("書房 A3") >> text=編輯'); g.fill(name, '改到一半'); answer[0] = False
    g.click('.book >> nth=2'); g.wait_for_timeout(200); ok('寬：改到一半換書會先問，取消就留著', len(asked) == 1 and g.input_value(name) == '改到一半' and 'book=w1' in g.url)
    g.click('nav >> text=整理'); g.wait_for_timeout(200); ok('寬：換分頁也會先問', len(asked) == 2 and g.input_value(name) == '改到一半', (asked, g.url))
    g.set_viewport_size(dict(width=820, height=1180)); g.wait_for_timeout(300); ok('轉成直的：變成側邊面板，改到一半的還在', g.input_value(name) == '改到一半' and modal())
    g.set_viewport_size(dict(width=1280, height=800)); g.wait_for_timeout(300); ok('轉回橫的：回到右欄，還在', g.input_value(name) == '改到一半' and not modal())
    answer[0] = True; g.click('.page >> text=關閉'); g.wait_for_selector('.dock'); ok('寬：同意放棄就關閉', len(asked) == 3)

    g.click('.book >> nth=0'); g.click('.page .link >> text=大宇宙'); g.wait_for_timeout(500)
    ok('寬：點系列帶入搜尋，右欄留著', g.input_value('main .tools input[type=search]') == '大宇宙' and g.locator('.page h2:has-text("星海的盡頭")').count() > 0); g.click('main [aria-label=清除]'); g.wait_for_timeout(400)
    g.click('main > .segment >> text=系列'); g.click('.page >> text=關閉'); g.wait_for_selector('.dock'); ok('寬：關掉右欄後還在系列', 'view=series' in g.url); g.click('main > .segment label >> nth=0')
    g.click('.book >> nth=0'); g.click('.page >> text=和另一個版本連在一起'); g.wait_for_selector('.sheet'); shot('24-寬連結版本'); ok('寬：連結版本的提示只占一列，上面的內容沒被壓扁', box('.sheet')['height'] < 90 and box('main > .segment')['height'] > 40, box('.sheet')); g.click('.book >> nth=2'); g.wait_for_selector('.page dl')
    ok('寬：從右欄連結版本，完成後打開那本', ('POST', '/works/link', dict(workIds=['w1', 'w3'])) in sent and 'book=w1' in g.url); g.click('.page >> text=關閉'); g.wait_for_selector('.dock')

    g.click('nav >> text=設定'); g.wait_for_selector('.page .themes'); g.wait_for_timeout(300); g.click('.page .themes >> text=利休')
    ok('寬：設定在側邊，換主題時藏書還在後面', g.locator('.shelf > li').count() == 3 and g.evaluate('document.documentElement.dataset.palette') == 'rikyu' and box('.page')['width'] < 500); shot('22-寬設定')
    g.mouse.click(700, 500); g.wait_for_selector('.page', state='detached'); ok('寬：點旁邊就關閉設定，不會點到後面', 'book=' not in g.url)
    g.goto(URL + '/settings'); g.wait_for_selector('.page .themes'); ok('寬：直接開設定網址也是側邊面板', g.locator('main.library').count() == 1)
    g.click('.page >> text=匯入電子書'); g.wait_for_selector('.page', state='detached'); ok('寬：從設定到匯入', g.url.endswith('/import'))

    # 系列：左邊選，右邊列書
    g.goto(URL + '/?view=series'); g.wait_for_selector('.tree button')
    ok('寬：系列樹含同名的一項', g.locator('.tree button').all_inner_texts() == ['山徑系列\n1', '大宇宙\n3', '大宇宙\n1', '星海系列\n2'], g.locator('.tree button').all_inner_texts())
    g.click('.tree button >> nth=1'); g.wait_for_timeout(200); ok('寬：選主系列列出底下全部', 'series=s4' in queries[-1], queries[-1])
    g.click('.tree button >> nth=2'); g.wait_for_timeout(200); ok('寬：同名的系列是另外一個', 'series=s5' in queries[-1], queries[-1])
    g.click('.tree button >> nth=3'); g.wait_for_selector('.browser .work >> nth=1'); g.click('.browser .work >> nth=1'); g.wait_for_selector('.page dl'); shot('25-寬系列')
    ok('寬：系列、書、詳細資料三欄並排', box('.tree')['x'] < box('.browser .work')['x'] < box('.page')['x'] and box('.browser .work')['y'] < 400)
    g.fill('main input[type=search]', '星海'); g.wait_for_timeout(200); ok('寬：搜尋系列', g.locator('.tree button').all_inner_texts() == ['星海系列\n2'])

    # 快捷鍵
    g.goto(URL); g.wait_for_selector('.shelf > li'); g.keyboard.press('/'); ok('快捷鍵：/ 到搜尋框，不會打出斜線', g.evaluate("document.activeElement.type") == 'search' and g.input_value('main input[type=search]') == '')
    g.keyboard.press('ArrowDown'); g.wait_for_timeout(100); ok('快捷鍵：打字時方向鍵不換書', 'book=' not in g.url)
    g.click('.work >> nth=0'); g.wait_for_selector('.page dl'); g.keyboard.press('ArrowDown'); g.wait_for_timeout(200); down = g.url; g.keyboard.press('ArrowUp'); g.wait_for_timeout(200)
    ok('快捷鍵：上下換書', 'book=w2' in down and 'book=w1' in g.url); g.keyboard.press('Escape'); g.wait_for_selector('.dock'); ok('快捷鍵：Esc 關閉', 'book=' not in g.url)

    # 封面牆
    WORKS[1]['coverUrl'] = "data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='2' height='3'%3E%3Crect width='2' height='3' fill='%23467'/%3E%3C/svg%3E"; WORKS[2]['coverUrl'] = 'data:image/png,broken'
    g.click('[aria-label=改成封面牆]'); g.reload(); g.wait_for_selector('.covers .work'); g.wait_for_timeout(300)
    ok('封面牆：重新整理後還記得，沒有封面或載入失敗就顯示書名', g.locator('img.art').count() == 1 and g.locator('.plain-art').all_inner_texts() == ['星海的盡頭', '山徑筆記'], g.locator('.plain-art').all_inner_texts())
    g.click('.work >> nth=0'); g.wait_for_selector('.page dl'); g.keyboard.press('ArrowRight'); g.wait_for_timeout(200); ok('封面牆：左右換書', 'book=w2' in g.url); shot('26-寬封面牆')
    g.set_viewport_size(dict(width=390, height=844)); g.goto(URL); g.wait_for_selector('.covers .work'); shot('27-手機封面牆'); g.click('.work >> nth=1'); g.wait_for_selector('.page dl'); ok('封面牆：手機上點了直接開詳細資料', modal()); g.click('.page >> text=返回')
    g.set_viewport_size(dict(width=1280, height=800)); g.goto(URL); g.click('[aria-label=改成清單]'); WORKS[1]['coverUrl'] = WORKS[2]['coverUrl'] = None

    # 整理：左邊勾選，右邊設定
    g.goto(URL + '/names'); g.wait_for_selector('.dock'); g.click('.checks label >> nth=1'); g.click('.checks label >> nth=2'); shot('28-寬整理')
    ok('寬：整理的設定在右欄', box('.sheet')['x'] >= box('.checks')['x'] + box('.checks')['width'] and box('.sheet')['height'] == 800 and g.locator('.picked li').all_inner_texts() == ['林靜', 'Lin Ching'])
    g.click('[aria-label="取消勾選 林靜"]'); ok('寬：從右欄取消勾選', not g.is_checked('.checks input >> nth=1') and g.locator('.picked li').count() == 1); g.click('.checks label >> nth=2'); g.wait_for_selector('.dock')
    count = len(asked); g.click('.entries button >> nth=0'); g.wait_for_selector('.page'); ok('寬：編輯同一人在右欄，清單還能用', not modal() and box('.page')['x'] > 800); shot('29-寬整理編輯')
    g.click('.page [aria-label^="移出"]'); answer[0] = False; g.click('.checks label >> nth=1'); ok('寬：編輯到一半勾選別的會先問，取消就不勾', len(asked) == count + 1 and not g.is_checked('.checks input >> nth=1') and g.locator('.page').count() == 1)
    g.click('main > .segment >> text=標籤'); g.wait_for_timeout(100); ok('寬：編輯到一半換分類會先問，取消就留在原分類', len(asked) == count + 2 and g.locator('main > .segment label:has(:checked)').inner_text() == '作者' and g.locator('.page').count() == 1)
    answer[0] = True; g.click('main > .segment >> text=標籤'); g.wait_for_selector('.entries button'); ok('寬：同意後換分類，只問一次', len(asked) == count + 3 and g.locator('.page').count() == 0)
    g.click('.entries button >> nth=1'); g.wait_for_selector('.page'); ok('寬：標籤在右欄編輯', not modal()); g.keyboard.press('Escape'); g.wait_for_selector('.page', state='detached')
    g.click('main > .segment >> text=系列'); g.click('.entries button >> nth=0'); g.wait_for_selector('.page'); g.click('.entries button:has-text("星海系列")'); g.wait_for_timeout(100); ok('寬：直接換另一個系列編輯', g.input_value('.page form > label input') == '星海系列' and len(asked) == count + 3)

    g.click('main > .segment >> text=作者'); g.wait_for_selector('.checks li'); same = box('main > .segment'); g.click('main > .segment >> text=版本'); g.wait_for_selector('.pairs li'); ok('寬：版本和整理的其他分類一樣寬', box('main > .segment') == same, (same, box('main > .segment')))

    # 新增、匯入
    g.click('nav >> text=新增'); g.wait_for_selector('[aria-label=ISBN]'); ok('電腦：新增先輸入 ISBN，不開相機', g.locator('.scanner').count() == 0 and g.evaluate("document.activeElement.ariaLabel || document.activeElement.getAttribute('aria-label')") == 'ISBN')
    g.keyboard.type(ISBN); g.keyboard.press('Enter'); g.wait_for_selector('.card'); shot('30-電腦新增'); ok('電腦：像條碼槍那樣輸入，表單在右邊', box('.card')['x'] > box('.status')['x'] + 300)
    g.click('.card >> text=加入藏書'); g.wait_for_selector('.suggest'); ok('電腦：存好後游標回到 ISBN，可以接著輸入', g.evaluate("document.activeElement.getAttribute('aria-label')") == 'ISBN')
    g.click('text=用相機掃描'); g.wait_for_selector('.scanner'); ok('電腦：按了才開相機', True)
    g.goto(URL + '/import'); two = [h.bounding_box() for h in g.locator('main h2').all()]; ok('寬：匯入兩欄並排', two[0]['y'] == two[1]['y'] and two[1]['x'] > two[0]['x'] + 300)
    g.goto(URL + '/names?tab=works'); g.wait_for_selector('.pairs li'); row = [x.bounding_box()['y'] for x in g.locator('.pairs li > *').all()]; ok('寬：相近的版本左右對照', max(row) - min(row) < 20, row)

    for width, height in ((700, 900), (820, 1180), (932, 430), (1100, 800), (1400, 900), (1920, 1080), (2048, 1152), (2560, 1440)):
        g.set_viewport_size(dict(width=width, height=height)); wrong = []
        for path in ('/?book=w1', '/?view=series', '/scan', '/scan?check=1', '/names', '/import'):
            g.goto(URL + path); g.wait_for_timeout(250)
            if g.evaluate('document.documentElement.scrollWidth > innerWidth'): wrong.append(path)
        ok(f'{width}px 不會橫向捲動', wrong == [], wrong or '')
    g.set_viewport_size(dict(width=2560, height=1440)); g.goto(URL); g.wait_for_selector('.shelf > li'); rows = [x.bounding_box()['y'] for x in g.locator('.shelf > li').all()]; ok('2K：清單一列有好幾本', len(set(rows)) == 1, rows)
    g.click('.work >> nth=0'); g.wait_for_selector('.page dl'); g.keyboard.press('ArrowRight'); g.wait_for_timeout(200); ok('2K：左右換書', 'book=w2' in g.url)
    g.set_viewport_size(dict(width=820, height=1180)); g.goto(URL); g.click('.book >> nth=0'); g.wait_for_selector('.page dl'); shot('23-中詳細資料')
    ok('中：詳細資料從右側滑出', modal() and box('.page')['x'] > 300 and box('.page')['x'] + box('.page')['width'] >= 800, box('.page'))
    g.mouse.click(200, 700); g.wait_for_selector('.page', state='detached'); ok('中：點旁邊就關閉', 'book=' not in g.url)
    ok('寬、中：沒有錯誤', errors == [], errors or ''); ctx.close()


def test_app(browser, readmoo_file):
    global signed_in
    ctx = browser.new_context(viewport=dict(width=390, height=844), device_scale_factor=2, service_workers='block')
    ctx.route('**/api/**', api)
    ctx.set_default_timeout(8000)
    g, errors, external = ctx.new_page(), [], []
    g.on('pageerror', lambda e: errors.append(str(e)))
    g.on('console', lambda m: errors.append(m.text) if m.type == 'error' and '401' not in m.text else None)
    g.on('request', lambda r: external.append(r.url) if 'localhost' not in r.url and not r.url.startswith(('data', 'blob')) else None)
    g.on('dialog', lambda d: d.accept())
    shot = lambda n: g.screenshot(path=str(SHOTS / f'{n}.png'))

    signed_in = False
    g.goto(URL + '/?signin=denied'); g.wait_for_selector('text=還沒有被加入'); shot('1-登入')
    g.click('text=隱私權政策'); g.wait_for_selector('h1:has-text("隱私權政策")'); shot('1-隱私權')
    ok('沒登入也看得到隱私權政策', g.url.endswith('/privacy'))
    signed_in = True

    g.goto(URL + '/scan?check=1'); g.wait_for_selector('.checked .card', timeout=20000); g.wait_for_timeout(1500); ok('檢查：相機掃到就查，停在鏡頭前不會重複', g.locator('.checked .card .sub').first.inner_text() == ISBN and g.locator('.checked .card').count() == 1)
    g.goto(URL + '/scan'); g.wait_for_selector('.card', timeout=20000)
    ok('掃碼：忽略價格條碼，認出 ISBN', g.locator('label:has-text("ISBN") input').input_value() == ISBN); shot('2-掃描')
    field = lambda n: g.input_value(f'.card label:has-text("{n}") input')
    ok('入庫：可能的系列只列出，不自動填', g.locator('.hints button').all_inner_texts() == ['山徑（3）', '綠野文庫'] and (field('系列'), field('集數')) == ('', ''))
    g.click('.hints button >> nth=0'); first = (field('系列'), field('集數')); shot('2-系列建議'); g.click('.hints button >> nth=1')
    ok('入庫：點一下填入，換另一個會清掉集數', first == ('山徑', '3') and (field('系列'), field('集數')) == ('綠野文庫', ''), first)
    g.click('.hints button >> nth=0')
    before = len(sent); alias = '.card [aria-label=新的書名別名]'; names = lambda: g.locator('.card .tags:has(h2:text-is("書名的別名")) li > span').all_inner_texts()
    title = field('書名'); g.fill(alias, '原文書名'); g.press(alias, 'Enter'); g.click('.card [aria-label="把 原文書名 設為書名"]')
    ok('入庫：別名和書名交換，還沒送出', (field('書名'), names(), len(sent)) == ('原文書名', [title], before), (field('書名'), names())); g.locator(alias).scroll_into_view_if_needed(); shot('2-新增別名')
    g.click(f'.card [aria-label="把 {title} 設為書名"]'); g.fill(alias, '舊譯名')
    options = lambda box: g.locator(box).evaluate('e => [...e.list.options].map((o) => [o.value, o.label])')
    ok('入庫：作者的提示包含別名，並註明是誰', options('.card [aria-label="第 1 位作者"]') == [['筆名甲', '同「測試作家」'], ['林靜', ''], ['Lin Ching', ''], ['甲仔', '同「測試作家」']], options('.card [aria-label="第 1 位作者"]'))
    ok('入庫：出版社的提示', options('.card label:has-text("出版社") input') == [['青空文化', ''], ['青空出版', '同「青空文化」'], ['綠野書房', ''], ['山海社', '']], options('.card label:has-text("出版社") input'))
    ok('入庫：職責可以選審訂', '審訂' in g.locator('.card [aria-label="第 1 位的職責"] option').all_inner_texts())
    tag = '.card [aria-label=新標籤]'; tagged = '.card .tags:has(h2:text-is("標籤")) ul.taglist li'
    g.click('.card [aria-label="加上標籤 散文"]'); g.fill(tag, '#錯印版'); g.press(tag, 'Enter'); g.fill(tag, '散文'); g.press(tag, 'Enter')
    ok('入庫：標籤加在表單裡，Enter 不會送出整張表單，重複的不加', g.locator(tagged).all_inner_texts() == ['散文', '錯印版'] and len(sent) == before, g.locator(tagged).all_inner_texts())
    g.fill(tag, '選字中'); g.locator(tag).dispatch_event('keydown', dict(key='Enter', isComposing=True)); ok('入庫：注音選字的 Enter 不會加標籤', g.input_value(tag) == '選字中')
    g.fill(tag, '待買續集'); g.click('.card [aria-label="拿掉標籤 散文"]')
    g.wait_for_selector('.card >> text=照你的第 2 集帶入'); g.click('.card >> text=新增作者'); g.fill('.card [aria-label="第 4 位作者"]', '推薦的人'); g.select_option('.card [aria-label="第 4 位的職責"]', '推薦人')
    g.fill('.card label:has-text("這本的說明") input', '錯印版：封面印錯'); g.locator(tag).scroll_into_view_if_needed(); shot('2-新增標籤')
    g.locator('.card').get_by_text('已閱讀').click(); g.click('text=加入藏書'); g.wait_for_selector('.suggest')
    ok('入庫：標籤和推薦人一起送出，還沒按加入的標籤也算', sent[-1][2]['tags'] == ['錯印版', '待買續集'] and sent[-1][2]['authors'][-1] == dict(name='推薦的人', role='推薦人'), sent[-1][2])
    ok('入庫：別名一起送出，還沒按加入的也算', sent[-1][2]['aliases'] == ['原文書名', '舊譯名'], sent[-1][2]['aliases'])
    ok('入庫：這本的說明一起送出', sent[-1][2]['copyNote'] == '錯印版：封面印錯')
    ok('入庫：送出的資料', sent[-1][1] == '/books' and sent[-1][2]['status'] == 'finished' and sent[-1][2]['title'] == '山徑筆記' and (sent[-1][2]['series'], sent[-1][2]['seriesNo']) == ('山徑', 3))
    g.click('.suggest >> text=連在一起'); g.wait_for_selector('.suggest', state='detached')
    ok('入庫後連結版本', sent[-1][2] == dict(workIds=['w3', 'w9']))

    g.goto(URL + '/'); g.wait_for_selector('.shelf li'); g.click('.tabs >> text=已閱讀'); g.wait_for_timeout(500)
    ok('藏書：依閱讀狀態篩選', g.locator('.shelf li').count() == 1)
    g.click('.tabs >> text=全部'); g.wait_for_timeout(500); g.click('.book >> nth=0'); shot('3-藏書')
    g.click('.detail >> text=閱讀中'); g.wait_for_timeout(100)
    ok('藏書：改閱讀狀態', sent[-1] == ('PUT', '/works/w1/status', dict(status='reading')))
    g.click('.detail >> text=拆開 >> nth=1'); g.wait_for_timeout(300)
    ok('藏書：拆開版本', sent[-1][1] == '/books/b2/split')

    g.fill('input[type=search]', '山徑'); g.wait_for_timeout(500); ok('藏書：搜尋文字寫進網址', 'q=' in g.url and 'q=' in queries[-1])
    g.click('[aria-label=清除]'); g.wait_for_timeout(500); ok('藏書：X 清空搜尋', g.input_value('input[type=search]') == '' and 'q=' not in g.url and 'q=' not in queries[-1])

    ok('藏書：清單上沒有刪除', g.locator('.shelf >> text=刪除').count() == 0)
    if not g.locator('.detail').count(): g.click('.book >> nth=0')
    g.click('.detail >> text=詳細資料'); g.wait_for_selector('.page dl'); shot('7-詳細資料')
    links = g.locator('.page .card >> nth=0').locator('.link').all_inner_texts()
    ok('詳細資料：作者、出版社、集團、每一層系列都能點', links == ['筆名甲', '測試作家', '林靜', '青空文化', '大集團', '大宇宙', '星海系列'], links)
    g.click('.page >> text=尚未閱讀'); g.wait_for_timeout(200); ok('詳細資料：改閱讀狀態', ('PUT', '/works/w1/status', dict(status='unread')) == sent[-1])
    g.click('.page >> text=已閱讀'); g.fill('.page input[type=date]', '2020-02-29'); g.wait_for_timeout(200); ok('詳細資料：改讀完的日期', sent[-1][2] == dict(status='finished', finishedOn='2020-02-29'), sent[-1])
    g.click('[aria-label="加上標籤 散文"]'); g.wait_for_timeout(200); ok('標籤：點用過的標籤就加上', sent[-1] == ('PUT', '/works/w1/tags', dict(tags=['科幻', '散文'])), sent[-1])
    g.fill('[aria-label=新標籤]', '想重看'); g.press('[aria-label=新標籤]', 'Enter'); g.wait_for_timeout(200); ok('標籤：輸入新標籤', sent[-1][2] == dict(tags=['科幻', '想重看']))
    g.click('[aria-label="拿掉標籤 科幻"]'); g.wait_for_timeout(200); ok('標籤：拿掉', sent[-1][2] == dict(tags=[]))
    ok('詳細資料：顯示每一本的說明', '紙本・書房 A3・簽名書' in g.locator('.page .card >> nth=0').inner_text())
    g.click('.page .card >> nth=0 >> text=編輯'); g.wait_for_selector('.page .card form'); shot('13-編輯書')
    ok('編輯：帶出現有資料', [g.input_value(f'.page .card label:has-text("{n}") input') for n in ('書名', '出版社', '系列', '集數')] == ['星海的盡頭', '青空文化', '星海系列', '1'])
    g.fill('.page .card label:has-text("書名") input', '改好的書名'); g.click('.page .card [aria-label="移除第 2 位"]'); g.fill('.page .card textarea', '簽名本'); g.click('.page .card >> text=再加一個'); g.fill('[aria-label="第 2 個放在哪裡"]', '老家'); g.fill('[aria-label="第 2 個的說明"]', '錯印版')
    g.locator('[aria-label="第 2 個的說明"]').scroll_into_view_if_needed(); shot('13-每一本的說明')
    g.click('.page .card .primary'); g.wait_for_selector('.page .card form', state='detached')
    ok('編輯：送出的資料', sent[-1] == ('PUT', '/books/b1', dict(title='改好的書名', authors=[dict(name='筆名甲', role='著')], publisher='青空文化', series='星海系列', seriesNo=1, isbn=ISBN, pubDate='2025/12', note='簽名本',
       copies=[dict(id='cb1', kind='paper', platform='', location='書房 A3', note='簽名書'), dict(kind='paper', platform='', location='老家', note='錯印版')])), sent[-1])
    g.go_back(); g.wait_for_selector('.page', state='detached'); ok('詳細資料：上一頁回到清單', g.locator('.shelf > li').count() == 3)
    g.click('.tabs >> text=閱讀中'); g.wait_for_timeout(400); g.click('.tabs >> text=全部'); g.wait_for_timeout(400)
    if not g.locator('.detail').count(): g.click('.book >> nth=0')
    g.click('.detail >> text=詳細資料'); g.click('.page .link >> text=大宇宙'); g.wait_for_selector('.page', state='detached'); g.wait_for_timeout(500)
    ok('詳細資料：點了帶入搜尋', g.input_value('input[type=search]') == '大宇宙' and quote('大宇宙') in queries[-1], queries[-1])
    g.go_back(); g.wait_for_selector('.page dl'); ok('詳細資料：再按上一頁回到同一本，搜尋也復原', g.input_value('main .tools input[type=search]') == '')
    g.click('.page .card >> nth=1 >> text=刪除這個版本'); g.wait_for_timeout(300); ok('詳細資料：刪除一個版本後留在原頁', sent[-1][:2] == ('DELETE', '/books/b2') and g.locator('.page').count() == 1)
    g.click('.page >> text=返回'); g.wait_for_selector('.page', state='detached')
    g.goto(URL + '/?book=w3'); g.wait_for_selector('.page dl'); g.click('.page .card >> text=刪除'); g.wait_for_selector('.page', state='detached')
    ok('詳細資料：刪掉最後一個版本後關閉', sent[-1][:2] == ('DELETE', '/books/b4') and 'book=' not in g.url)
    g.click('nav >> text=藏書'); g.wait_for_selector('.shelf > li'); ok('標籤：清單上看得到', '#科幻' in g.locator('.book >> nth=0').inner_text())
    g.click('text=篩選'); g.select_option('.filters label:has-text("標籤") select', '散文'); g.wait_for_timeout(500); ok('標籤：篩選', 'tag=' + quote('散文') in queries[-1]); g.click('text=清除篩選'); g.wait_for_timeout(500); g.click('text=篩選 >> nth=0')

    g.click('.segment >> text=系列'); g.wait_for_selector('.folds > li')
    top = lambda: g.locator('main > .folds > li > .book .title').all_inner_texts()
    ok('系列：只列有書的最上層', top() == ['山徑系列', '大宇宙'], top())
    g.click('.book:has-text("大宇宙")'); inner = g.locator('.folds .folds > li > .book').all_inner_texts()
    ok('系列：主系列底下也列出同名的系列', [t.split('\n')[0] for t in inner] == ['大宇宙', '星海系列'] and '1 本' in inner[0] and '底下有' not in inner[0], inner)
    ok('系列：同名的也算在底下的數量', '底下有 2 個系列' in g.locator('.book:has-text("大宇宙") >> nth=0').inner_text())
    g.click('.folds .folds .book:has-text("大宇宙")'); g.wait_for_selector('.folds .folds .shelf li')
    ok('系列：同名系列只列直接屬於它的書', g.locator('.folds .folds .shelf .title').all_inner_texts() == ['大宇宙前傳'] and 'series=s5' in queries[-1], queries[-1])
    g.click('.folds .folds .book:has-text("星海系列")'); g.wait_for_selector('.folds .folds .shelf li'); g.wait_for_timeout(200); shot('6-系列')
    ok('系列：展開兩層後列出裡面的書', g.locator('.folds .folds .shelf .title').count() == 2 and 'series=s1' in queries[-1])
    g.click('.folds .folds .shelf .book >> nth=0'); g.click('.detail >> text=閱讀中'); g.wait_for_timeout(100)
    ok('系列：展開後也能改閱讀狀態', sent[-1] == ('PUT', '/works/w1/status', dict(status='reading')))
    g.click('.detail >> text=詳細資料'); g.wait_for_selector('.page dl'); g.click('.page >> text=返回'); g.wait_for_selector('.page', state='detached')
    ok('系列：看完詳細資料還是展開的', g.locator('.folds .folds .shelf .title').count() == 2)
    g.click('.book:has-text("大宇宙")'); ok('系列：再點一次收合', g.locator('.folds .shelf').count() == 0)
    g.fill('input[type=search]', '星海'); ok('系列：搜尋時每一層都找', top() == ['星海系列'])
    g.reload(); g.wait_for_selector('.folds > li'); ok('系列：重新整理後還在系列', g.locator('.folds > li').count() == 2)
    g.click('nav >> text=藏書'); g.wait_for_selector('.tabs'); ok('系列：點藏書回到書', g.locator('.folds').count() == 0)

    g.goto(URL + '/names'); g.wait_for_selector('.checks li'); g.click('.checks label >> nth=1'); g.click('.checks label >> nth=2'); shot('8-代表名稱')
    ok('整理：代表名稱列出勾選的名稱', g.locator('.names .check').all_inner_texts() == ['林靜', 'Lin Ching', '其他，自行輸入'])
    g.click('.names >> text=Lin Ching'); g.click('.sheet .primary'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：選一個當代表名稱', sent[-1] == ('POST', '/authors/link', dict(nameIds=['a2', 'a3'], targetId=None, newName='Lin Ching', aliases=[])))
    g.click('.checks label >> nth=1'); g.click('.names >> text=其他'); g.fill('.names input[list]', '測試作家'); g.click('.sheet .primary'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：自行輸入，和現有的同名就併過去', sent[-1] == ('POST', '/authors/link', dict(nameIds=['a2'], targetId='p1', newName=None, aliases=[])))
    g.fill('input[type=search]', 'lin'); ok('整理：篩選名稱', g.locator('.checks li').count() == 1)
    g.click('[aria-label=清除]'); ok('整理：X 清空篩選', g.locator('.checks li').count() == 3)
    g.click('.entries button:has-text("測試作家")'); g.wait_for_selector('.page')
    g.fill('.page input[type=search]', '林'); g.click('.page [aria-label="加入 林靜"]'); g.click('.page [aria-label="移出 筆名甲"]'); g.click('.page .names >> text=林靜'); shot('9-編輯')
    g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('整理：編輯同一人', sent[-1] == ('PUT', '/authors/p1', dict(name='林靜', add=['a2'], remove=['a1'], aliases=[])), sent[-1])
    g.fill('main input[type=search]', '甲仔'); ok('別名：用別名找得到書上的名稱，別名本身不列在勾選清單', [t.split('\n')[0] for t in g.locator('.checks li label').all_inner_texts()] == ['筆名甲'], g.locator('.checks li').all_inner_texts()); g.click('[aria-label=清除]')
    g.click('.entries button:has-text("測試作家")'); g.wait_for_selector('.page'); ok('別名：編輯畫面標出哪些是別名', '甲仔（別名）' in g.locator('.page .pick').first.inner_text())
    box = '.page input[type=search]'; before = len(sent)
    g.fill(box, '新別名'); g.press(box, 'Enter'); g.fill(box, '林靜'); ok('別名：書上已經有的名稱不當成新別名', g.locator('.page .fresh').count() == 0); g.fill(box, '第二個'); g.click('.page .fresh')
    ok('別名：Enter 加入但不送出表單，也能選來當代表名稱', len(sent) == before and '新別名' in g.locator('.page .names').inner_text()); shot('35-輸入別名')
    g.click('.page [aria-label="移出 第二個"]'); g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('別名：送出輸入的別名', sent[-1] == ('PUT', '/authors/p1', dict(name='測試作家', add=[], remove=[], aliases=['新別名'])), sent[-1])
    g.click('[aria-label="編輯 林靜"]'); g.wait_for_selector('.page'); g.fill(box, 'Ching'); g.click('.page .fresh'); g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('別名：還沒對應的名稱也能直接加別名', sent[-1] == ('POST', '/authors/link', dict(nameIds=['a2'], targetId=None, newName='林靜', aliases=['Ching'])), sent[-1])

    sections = lambda: g.locator('main > section').all_inner_texts()
    g.click('.segment >> text=出版社'); g.wait_for_selector('text=山海社')
    ok('整理：集團列出底下的出版社', '大集團' in sections()[0] and '青空文化、綠野書房' in sections()[0] and '沒人用' not in sections()[0])
    ok('整理：同名的出版社不算同一家', '青空出版' in sections()[1] and '綠野書房' not in sections()[1])
    g.click('.checks label >> nth=3'); g.click('.checks label >> nth=2'); g.click('.sheet >> text=同一集團'); shot('5-集團')
    ok('整理：帶出現有的集團', g.locator('.names .check:has(:checked)').inner_text() == '大集團')
    g.click('.sheet .primary'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：設為同一集團', sent[-1] == ('POST', '/publishers/group', dict(nameIds=['n4', 'n3'], groupName='大集團')))
    g.click('.checks label >> nth=2'); g.click('.sheet >> text=移出集團'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：移出集團', sent[-1] == ('POST', '/publishers/group', dict(nameIds=['n3'], groupName=None)))
    g.click('.entries button:has-text("大集團")'); g.click('.page [aria-label="移出 青空文化"]'); g.fill('.page label input >> nth=0', '新集團'); g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('整理：編輯集團，移出的出版社換成所有名稱', sent[-1] == ('PUT', '/publishers/groups/g1', dict(name='新集團', add=[], remove=['n1', 'n2'], aliases=[])), sent[-1])
    g.click('.entries button:has-text("青空出版")'); g.click('.page >> text=全部移出'); g.wait_for_selector('.page', state='detached')
    ok('整理：同一家全部移出', sent[-1] == ('PUT', '/publishers/u1', dict(name='青空文化', add=[], remove=['n1', 'n2'], aliases=[])), sent[-1])

    g.click('.segment >> text=系列'); g.wait_for_selector('.entries'); shot('10-系列整理')
    ok('整理：系列照層次列出', g.locator('.entries button').all_inner_texts() == ['大宇宙\n3 本', '大宇宙\n1 本', '星海系列\n2 本'], g.locator('.entries button').all_inner_texts())
    g.click('.checks label:has-text("星海系列")'); g.click('.checks label:has-text("山徑系列")')
    ok('整理：主系列的選項', g.locator('.names .check').all_inner_texts() == ['大宇宙', '星海系列', '山徑系列', '其他，自行輸入'], g.locator('.names .check').all_inner_texts())
    g.click('.names >> text=山徑系列'); g.click('.sheet .primary'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：設定主系列', sent[-1] == ('POST', '/series/group', dict(ids=['s1', 's3'], mainName='山徑系列')), sent[-1])
    g.click('.checks label:has-text("星海系列")'); g.click('.checks label:has-text("山徑系列")'); g.click('.sheet >> text=合併成一個'); shot('14-合併系列')
    ok('整理：合併只列勾選的名稱', g.locator('.names .check').all_inner_texts() == ['星海系列', '山徑系列', '其他，自行輸入'], g.locator('.names .check').all_inner_texts())
    g.click('.names >> text=山徑系列'); g.click('.sheet .primary'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：合併系列', sent[-1] == ('POST', '/series/merge', dict(ids=['s1', 's3'], name='山徑系列')), sent[-1])
    g.click('[aria-label="編輯 山徑系列"]'); g.wait_for_selector('.page'); g.click('.page >> text=返回'); g.wait_for_selector('.page', state='detached')
    g.click('.entries button >> nth=0'); ok('整理：同名的系列和其他的一樣，可以移出', [t.split() for t in g.locator('.page .pick li').all_inner_texts()] == [['大宇宙', '移出'], ['星海系列', '移出']], g.locator('.page .pick li').all_inner_texts()); shot('18-編輯主系列'); g.click('.page >> text=返回'); g.wait_for_selector('.page', state='detached')
    g.click('.entries button:has-text("星海系列")'); ok('整理：上層系列不能選自己', g.locator('.page select option').all_inner_texts() == ['沒有', '空的系列', '山徑系列', '大宇宙'], g.locator('.page select option').all_inner_texts())
    g.fill('.page input[type=search]', '大宇宙'); found = g.locator('.page li:has([aria-label^="加入 "])').all_inner_texts(); ok('整理：不能把自己的上層加到底下，同名的系列可以', len(found) == 1 and '目前在「大宇宙」底下' in found[0], found)
    g.fill('.page [aria-label=新別名]', 'Stars'); g.press('.page [aria-label=新別名]', 'Enter'); g.fill('.page [aria-label=新別名]', '忘了按加入'); shot('36-系列別名')
    g.click('.page [aria-label="移除 星海舊名"]'); g.select_option('.page select', 's3'); g.click('.page .primary'); g.wait_for_selector('.page', state='detached')
    ok('整理：編輯系列', sent[-1] == ('PUT', '/series/s1', dict(name='星海系列', add=[], remove=[], parentId='s3', addAliases=['Stars', '忘了按加入'], removeAliases=['星海舊名'], share='default')), sent[-1])
    ok('整理：沒有書的系列也列出來', '沒有書' in g.locator('.checks li:has-text("空的系列")').inner_text())
    g.click('[aria-label="編輯 山徑系列"]'); ok('整理：有書的系列沒有刪除鈕', g.locator('.page >> text=刪除這個系列').count() == 0); g.click('.page >> text=返回'); g.wait_for_selector('.page', state='detached')
    g.click('[aria-label="編輯 空的系列"]'); g.click('.page >> text=刪除這個系列'); g.wait_for_selector('.page', state='detached'); ok('整理：刪除沒有書的系列', sent[-1][:2] == ('DELETE', '/series/s2'), sent[-1])

    g.click('.segment >> text=標籤'); g.click('.entries button:has-text("散文")'); g.fill('.page form input', '科幻'); ok('標籤：改成現有名稱時提醒會合併', g.locator('.page .notice').count() == 1); shot('15-標籤')
    g.click('.page .primary'); g.wait_for_selector('.page', state='detached'); ok('標籤：改名', sent[-1] == ('POST', '/tags/rename', dict(name='散文', newName='科幻')))
    g.click('.entries button:has-text("科幻")'); g.click('.page >> text=刪除標籤'); g.wait_for_selector('.page', state='detached'); ok('標籤：刪除', sent[-1] == ('POST', '/tags/rename', dict(name='科幻', newName=None)))

    g.goto(URL + '/import'); g.set_input_files('input[type=file]', str(TMP / 'cam.png')); g.wait_for_selector('[role=alert]')
    g.set_input_files('input[type=file]', str(readmoo_file)); g.wait_for_selector('.card'); g.click('.card .primary'); g.wait_for_selector('text=匯入完成')
    ok('匯入讀墨：送出 2 本', len(sent[-1][2]['items']) == 2)

    palette = lambda: g.evaluate('document.documentElement.dataset.palette')
    g.goto(URL + '/settings'); g.wait_for_selector('.themes'); ok('主題：預設朱印', palette() == 'shuin'); shot('4-設定')
    g.click('.steps summary'); g.locator('.steps').scroll_into_view_if_needed(); g.locator('.steps').screenshot(path=str(SHOTS / '37-安裝iOS.png')); ok('安裝：iPhone 的步驟有圖', g.locator('.steps svg').count() == 3 and '加入主畫面' in g.locator('.steps').inner_text())
    g.click('.steps >> text=Android'); g.locator('.steps').screenshot(path=str(SHOTS / '38-安裝Android.png')); ok('安裝：Android 的步驟有圖', g.locator('.steps svg').count() == 3 and '安裝並建立捷徑' in g.locator('.steps').inner_text())
    g.evaluate("() => { const e = new Event('beforeinstallprompt', { cancelable: true }); e.prompt = async () => { window.prompted = true }; dispatchEvent(e) }"); g.click('text=安裝到這台裝置')
    ok('安裝：Chrome 可以直接安裝，按過就收起來', g.evaluate('window.prompted') and g.locator('text=安裝到這台裝置').count() == 0)
    g.click('.themes >> text=桜鼠'); g.reload(); g.wait_for_selector('.themes'); ok('主題：重新整理後還記得', palette() == 'sakuranezu')
    before = g.evaluate("document.querySelector('meta[name=theme-color]').content"); g.emulate_media(color_scheme='dark'); g.wait_for_timeout(200)
    ok('主題：深色模式會換狀態列顏色', before != g.evaluate("document.querySelector('meta[name=theme-color]').content"))
    dark = lambda: g.evaluate("getComputedStyle(document.body).backgroundColor") != 'rgb(247, 242, 244)'
    ok('深淺：預設跟隨系統', dark() and g.locator('.themes + .segment label:has(:checked)').inner_text() == '跟隨系統'); shot('11-設定深色')
    g.click('.segment >> text=淺色'); g.reload(); g.wait_for_selector('.themes'); ok('深淺：手機是深色也能固定淺色', not dark())
    g.click('.segment >> text=深色'); g.emulate_media(color_scheme='light'); g.reload(); g.wait_for_selector('.themes'); ok('深淺：手機是淺色也能固定深色', dark())
    g.goto(URL + '/?book=w1'); g.wait_for_selector('.page dl'); shot('12-詳細資料深色')
    g.goto(URL + '/settings'); g.click('.steps summary'); g.locator('.steps').screenshot(path=str(SHOTS / '40-安裝深色.png')); g.click('.segment >> text=跟隨系統'); ok('深淺：改回跟隨系統', not dark())

    g.set_viewport_size(dict(width=320, height=640))
    for path in ('/', '/?view=series', '/scan', '/scan?check=1', '/names', '/import', '/settings'):
        g.goto(URL + path); g.wait_for_timeout(500); width = g.evaluate('document.documentElement.scrollWidth')
        ok(f'320px 不會橫向捲動 {path}', width == 320, width)
        ok(f'標題列有 logo {path}', g.locator('header.bar .logo').is_visible() and g.locator('header.bar h1').is_visible())
    for path, open_page in (('/?book=w1', '.page dl'), ('/names', '.entries button')):
        g.goto(URL + path); g.wait_for_selector(open_page)
        if path == '/names': g.click(open_page)
        g.wait_for_selector('.page'); width = g.evaluate("document.querySelector('.page').scrollWidth"); ok(f'320px 全頁畫面不會橫向捲動 {path}', width == 320, width)
    g.goto(URL + '/?book=w1'); g.click('.page .card >> nth=0 >> text=編輯'); g.wait_for_selector('.page .card form'); width = g.evaluate("document.querySelector('.page').scrollWidth"); ok('320px 編輯書不會橫向捲動', width == 320, width); shot('16-窄畫面編輯')
    g.goto(URL + '/names'); g.click('.segment >> text=系列'); g.wait_for_selector('.checks li'); width = g.evaluate('document.documentElement.scrollWidth'); ok('320px 整理系列不會橫向捲動', width == 320, width); shot('17-窄畫面整理')
    ok('沒有主控台錯誤', errors == [], errors or ''); ok('沒有連到外部網站', external == [], external or '')


if __name__ == '__main__':
    SHOTS.mkdir(parents=True, exist_ok=True)
    server = subprocess.Popen(['node', 'node_modules/vite/bin/vite.js', 'preview', '--port', str(PORT), '--strictPort'], cwd=WEB, stdout=subprocess.DEVNULL)
    try:
        for _ in range(40):
            try: urllib.request.urlopen(URL); break
            except OSError: time.sleep(.25)
        camera = fake_camera()
        with sync_playwright() as p:
            browser = p.chromium.launch(args=['--use-fake-ui-for-media-stream', '--use-fake-device-for-media-stream', f'--use-file-for-fake-video-capture={camera}'])
            test_update(browser)
            test_version(browser)
            test_group(browser)
            test_check(browser)
            test_organize(browser)
            test_translators(browser)
            test_cover(browser)
            test_loading(browser)
            test_import(browser)
            test_wide(browser)
            test_app(browser, test_exporter(browser))
        print('全部通過')
    finally:
        server.terminate()
