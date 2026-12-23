"""前端整體測試：假 API + 假相機，不需要後端。

  cd web && npm ci && npm run build
  pip install playwright pillow && playwright install chromium     另外需要 ffmpeg
  python tests/smoke.py [截圖資料夾]

API 的回應是寫死的假資料，所以這支測試抓不到後端的問題。
"""
import json, pathlib, subprocess, sys, tempfile, time, urllib.request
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
                copies=[dict(kind=kind, platform=where if kind == 'ebook' else '', location=where if kind == 'paper' else '')])


def work(i, title, authors, series, no, status, kinds, editions):
    return dict(workId=i, title=title, authors=authors, series=series, seriesNo=no, status=status, finishedOn='2026-05-01' if status == 'finished' else None,
                coverUrl=None, kinds=kinds, editions=editions)


WORKS = [
    work('w1', '星海的盡頭', '筆名甲、林靜（譯）', '星海系列', 1, 'finished', 'ebook,paper',
         [edition('b1', '星海的盡頭', 'paper', '書房 A3', '青空文化'), edition('b2', '星海的盡頭【暢銷增訂版】', 'ebook', 'Readmoo 讀墨', '青空出版')]),
    work('w2', '星海的盡頭 2：一個相當長的副標題用來測試換行', '筆名乙', '星海系列', 2, 'reading', 'ebook', [edition('b3', '星海的盡頭 2', 'ebook', 'Readmoo 讀墨', '青空文化')]),
    work('w3', '山徑筆記', '陳志文', None, None, 'unread', 'ebook', [edition('b4', '山徑筆記', 'ebook', 'Readmoo 讀墨', '綠野書房')]),
]
SIMILAR = [dict(workA='w3', titleA='山徑筆記', infoA='電子書・綠野書房', workB='w9', titleB='山徑筆記（二版）：在雲裡走路', infoB='紙本・2025/12')]
AUTHORS = dict(names=[dict(id='a1', name='筆名甲', personId='p1', isOverride=False), dict(id='a2', name='林靜', personId=None, isOverride=False),
                      dict(id='a3', name='Lin Ching', personId=None, isOverride=False)], targets=[dict(id='p1', name='測試作家')])
PUBLISHERS = dict(names=[dict(id='n1', name='青空文化', publisherId='u1', isOverride=False), dict(id='n2', name='青空出版', publisherId='u1', isOverride=False),
                         dict(id='n3', name='綠野書房', publisherId='u2', isOverride=False), dict(id='n4', name='山海社', publisherId=None, isOverride=False)],
                  targets=[dict(id='u1', name='青空文化', groupId='g1'), dict(id='u2', name='綠野書房', groupId='g1')], groups=[dict(id='g1', name='大集團'), dict(id='g2', name='沒人用')])
sent = []
signed_in = True


def api(route):
    path, method = route.request.url.split('/api')[1], route.request.method
    if method != 'GET':
        sent.append((method, path, route.request.post_data_json if route.request.post_data else None))
    if path == '/me':
        return route.fulfill(json=dict(name='測試', isAdmin=True)) if signed_in else route.fulfill(status=401, body='')
    if path.startswith('/lookup'):
        return route.fulfill(json=dict(isbn=path.split('/')[-1], owned=None, ownedKinds=[], info=dict(title='山徑筆記', authors=[dict(name='陳志文', role='著')],
                                       publisher='綠野書房', pubDate='2025/12', coverUrl=None, source='國家圖書館')))
    if path.startswith('/books?'):
        found = [w for w in WORKS if ('status=' not in path or f"status={w['status']}" in path) and ('series=s1' not in path or w['series'])]
        return route.fulfill(json=dict(total=len(found), items=found))
    fixed = {'/books': dict(id='x', workId='w9', isNew=True, similar=SIMILAR), '/works/suggestions': SIMILAR, '/series': [dict(id='s1', name='星海系列', count=2), dict(id='s2', name='空的系列', count=0), dict(id='s3', name='山徑系列', count=1)],
             '/import/readmoo': dict(added=2, attached=0, updated=0, unchanged=0), '/authors': AUTHORS, '/publishers': PUBLISHERS}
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


def test_app(browser, readmoo_file):
    global signed_in
    ctx = browser.new_context(viewport=dict(width=390, height=844), device_scale_factor=2, service_workers='block')
    ctx.route('**/api/**', api)
    g, errors, external = ctx.new_page(), [], []
    g.on('pageerror', lambda e: errors.append(str(e)))
    g.on('console', lambda m: errors.append(m.text) if m.type == 'error' and '401' not in m.text else None)
    g.on('request', lambda r: external.append(r.url) if 'localhost' not in r.url and not r.url.startswith(('data', 'blob')) else None)
    g.on('dialog', lambda d: d.accept())
    shot = lambda n: g.screenshot(path=str(SHOTS / f'{n}.png'))

    signed_in = False
    g.goto(URL + '/?signin=denied'); g.wait_for_selector('text=還沒有被加入'); shot('1-登入')
    signed_in = True

    g.goto(URL + '/scan'); g.wait_for_selector('.card', timeout=20000)
    ok('掃碼：忽略價格條碼，認出 ISBN', g.locator('label:has-text("ISBN") input').input_value() == ISBN); shot('2-掃描')
    g.locator('.card').get_by_text('已閱讀').click(); g.click('text=加入藏書'); g.wait_for_selector('.suggest')
    ok('入庫：送出的資料', sent[-1][1] == '/books' and sent[-1][2]['status'] == 'finished' and sent[-1][2]['title'] == '山徑筆記')
    g.click('.suggest >> text=連在一起'); g.wait_for_selector('.suggest', state='detached')
    ok('入庫後連結版本', sent[-1][2] == dict(workIds=['w3', 'w9']))

    g.goto(URL + '/'); g.wait_for_selector('.shelf li'); g.click('.tabs >> text=已閱讀'); g.wait_for_timeout(500)
    ok('藏書：依閱讀狀態篩選', g.locator('.shelf li').count() == 1)
    g.click('.tabs >> text=全部'); g.wait_for_timeout(500); g.click('.book >> nth=0'); shot('3-藏書')
    g.click('.detail >> text=閱讀中'); g.wait_for_timeout(100)
    ok('藏書：改閱讀狀態', sent[-1] == ('PUT', '/works/w1/status', dict(status='reading')))
    g.click('.detail >> text=拆開 >> nth=1'); g.wait_for_timeout(300)
    ok('藏書：拆開版本', sent[-1][1] == '/books/b2/split')

    g.click('.segment >> text=系列'); g.wait_for_selector('.folds > li')
    ok('系列：只列有書的系列', g.locator('.folds > li > .book .title').all_inner_texts() == ['星海系列', '山徑系列'])
    g.click('.folds > li > .book >> nth=0'); g.wait_for_selector('.folds .shelf li'); g.wait_for_timeout(200); shot('6-系列')
    ok('系列：展開後列出裡面的書', g.locator('.folds .shelf .title').count() == 2)
    g.click('.folds .shelf .book >> nth=0'); g.click('.detail >> text=閱讀中'); g.wait_for_timeout(100)
    ok('系列：展開後也能改閱讀狀態', sent[-1] == ('PUT', '/works/w1/status', dict(status='reading')))
    g.click('.folds > li > .book >> nth=0'); ok('系列：再點一次收合', g.locator('.folds .shelf').count() == 0)
    g.fill('input[type=search]', '山徑'); ok('系列：搜尋名稱', g.locator('.folds > li').count() == 1)
    g.reload(); g.wait_for_selector('.folds > li'); ok('系列：重新整理後還在系列', g.locator('.folds > li').count() == 2)
    g.click('nav >> text=藏書'); g.wait_for_selector('.tabs'); ok('系列：點藏書回到書', g.locator('.folds').count() == 0)

    g.goto(URL + '/names'); g.wait_for_selector('.checks li'); g.click('.checks label >> nth=1'); g.click('.checks label >> nth=2'); g.click('.sheet .primary'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：設為同一人', sent[-1] == ('POST', '/authors/link', dict(nameIds=['a2', 'a3'], targetId=None, newName='林靜')))

    sections = lambda: g.locator('main > section').all_inner_texts()
    g.click('.segment >> text=出版社'); g.wait_for_selector('text=山海社')
    ok('整理：集團列出底下的出版社', '大集團' in sections()[0] and '青空文化、綠野書房' in sections()[0] and '沒人用' not in sections()[0])
    ok('整理：同名的出版社不算同一家', '青空出版' in sections()[1] and '綠野書房' not in sections()[1])
    g.click('.checks label >> nth=3'); g.click('.checks label >> nth=2'); g.click('.sheet >> text=同一集團'); shot('5-集團')
    ok('整理：帶出現有的集團', g.locator('.sheet input[list=groups]').input_value() == '大集團')
    g.click('.sheet .primary'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：設為同一集團', sent[-1] == ('POST', '/publishers/group', dict(nameIds=['n4', 'n3'], groupName='大集團')))
    g.click('.checks label >> nth=2'); g.click('.sheet >> text=移出集團'); g.wait_for_selector('.sheet', state='detached')
    ok('整理：移出集團', sent[-1] == ('POST', '/publishers/group', dict(nameIds=['n3'], groupName=None)))

    g.goto(URL + '/import'); g.set_input_files('input[type=file]', str(TMP / 'cam.png')); g.wait_for_selector('[role=alert]')
    g.set_input_files('input[type=file]', str(readmoo_file)); g.wait_for_selector('.card'); g.click('.card .primary'); g.wait_for_selector('text=匯入完成')
    ok('匯入讀墨：送出 2 本', len(sent[-1][2]['items']) == 2)

    palette = lambda: g.evaluate('document.documentElement.dataset.palette')
    g.goto(URL + '/settings'); g.wait_for_selector('.themes'); ok('主題：預設朱印', palette() == 'shuin'); shot('4-設定')
    g.click('.themes >> text=桜鼠'); g.reload(); g.wait_for_selector('.themes'); ok('主題：重新整理後還記得', palette() == 'sakuranezu')
    before = g.evaluate("document.querySelector('meta[name=theme-color]').content"); g.emulate_media(color_scheme='dark'); g.wait_for_timeout(200)
    ok('主題：深色模式會換狀態列顏色', before != g.evaluate("document.querySelector('meta[name=theme-color]').content"))

    g.set_viewport_size(dict(width=320, height=640))
    for path in ('/', '/?view=series', '/scan', '/names', '/import', '/settings'):
        g.goto(URL + path); g.wait_for_timeout(500); width = g.evaluate('document.documentElement.scrollWidth')
        ok(f'320px 不會橫向捲動 {path}', width == 320, width)
        ok(f'標題列有 logo {path}', g.locator('header.bar .logo').is_visible() and g.locator('header.bar h1').is_visible())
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
            test_app(browser, test_exporter(browser))
        print('全部通過')
    finally:
        server.terminate()
