"""從 themes.py 重新產生 palettes.css、design/ 的 SVG 和 App 圖示。

  python design/scripts/build_assets.py            需要 playwright（只有圖示 PNG 用到）
  FONT_DIR=/path python design/scripts/build_assets.py --wordmark   連標題外框一起重做（見 title.py）

改了顏色之後會先檢查對比，不到 WCAG AA 就中止，不寫任何檔案。
"""
import pathlib, re, sys
import logo_wa
from themes import THEMES

ROOT = pathlib.Path(__file__).resolve().parents[2]
WEB, DESIGN = ROOT / 'web', ROOT / 'design'
ART = {'J1-shoguruma-crest': logo_wa.kamon, 'J2-sakura-books': logo_wa.sakura, 'J3-library-seal': logo_wa.seal, 'J4-half-wheel-logo': logo_wa.kata}
PAIRS = [('ink', 'bg', 7), ('muted', 'bg', 4.5), ('muted', 'panel', 4.5), ('muted', 'notice', 4.5), ('accent', 'bg', 4.5), ('accent', 'panel', 4.5),
         ('accent', 'notice', 4.5), ('onbtn', 'btn', 4.5), ('danger', 'bg', 4.5), ('danger', 'panel', 4.5), ('navmuted', 'nav', 4.5), ('mark', 'nav', 3)]


def luminance(h):
    v = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    r, g, b = [x / 12.92 if x <= .03928 else ((x + .055) / 1.055) ** 2.4 for x in v]
    return .2126 * r + .7152 * g + .0722 * b


def contrast(a, b):
    a, b = sorted((luminance(a), luminance(b)), reverse=True)
    return (a + .05) / (b + .05)


def check():
    bad = [f'{k} {mode} {a}/{b} = {contrast(t[mode][a], t[mode][b]):.2f}，至少要 {need}'
           for k, t in THEMES.items() for mode in ('light', 'dark') for a, b, need in PAIRS if contrast(t[mode][a], t[mode][b]) < need]
    if bad:
        sys.exit('對比不足：\n' + '\n'.join(bad))


def css():
    v = lambda t: ' '.join(f'--{a}: #{b};' for a, b in t.items())
    out = ('/* 五組日式主題。朱印是預設值，其他由「設定」頁切換（見 theme.ts）。文字對比都達 WCAG AA。\n'
           '   --logo-*：圖示專用色。data-palette 也可以放在任何元素上，只改變那一塊的顏色。\n'
           '   深淺由 theme.ts 寫在 <html data-scheme>，跟隨手機時也一樣，所以這裡不用 prefers-color-scheme。\n'
           '   由 design/scripts/build_assets.py 產生，要改顏色請改 themes.py。 */\n')
    for k, t in THEMES.items():
        q, g = (':root, ' if k == 'shuin' else '') + f'[data-palette="{k}"]', t['logo']
        out += f'\n/* {t["name"]} {t["kana"]} */\n{q} {{ {v(t["light"])}\n  ' + ' '.join(f'--spine-{i}: #{x};' for i, x in enumerate(t['spines'], 1))
        out += f'\n  --logo-bg: #{g["ink"]}; --logo-wheel: #{g["pop"]}; --logo-page: #{g["paper"]}; --seal: #{g["deep"]}; }}\n' + ', '.join(f':root[data-scheme="dark"]{sep}[data-palette="{k}"]' for sep in ('', ' ')) + f' {{ {v(t["dark"])} }}\n'
    (WEB / 'src/palettes.css').write_text(out, encoding='utf-8', newline='\n')


def art():
    for k, t in THEMES.items():
        c = {a: '#' + b for a, b in t['logo'].items()}
        (DESIGN / k).mkdir(exist_ok=True)
        for name, draw in ART.items():
            (DESIGN / k / f'{name}.svg').write_text(draw(c), encoding='utf-8', newline='\n')


def icons():
    from playwright.sync_api import sync_playwright
    c = {a: '#' + b for a, b in THEMES['shuin']['logo'].items()}
    svg = logo_wa.kata(c)
    (WEB / 'public/icon.svg').write_text(svg, encoding='utf-8', newline='\n')
    with sync_playwright() as p:
        browser = p.chromium.launch()
        for name, size, zoom in (('icon-192', 192, 1), ('icon-512', 512, 1), ('icon-maskable-512', 512, .88), ('apple-touch-icon', 180, 1)):
            page = browser.new_page(viewport={'width': size, 'height': size})
            page.set_content(f'<style>*{{margin:0}}body{{background:{c["ink"]};overflow:hidden}}svg{{display:block;width:{size}px;height:{size}px;transform:scale({zoom})}}</style>{svg}')
            page.screenshot(path=str(WEB / f'public/{name}.png'))


def wordmark():
    from title import text
    font, main, sub = 'zen-antique', 'FUGURUMA', '積ん読文車'
    a, width = text(font, 400, main, 92, 10, y=80)
    _, sub_width = text(font, 400, sub, 42, 12)
    for name, x in (('wordmark', 3), ('wordmark-centered', (width - sub_width) / 2)):
        b, _ = text(font, 400, sub, 42, 12, x=x, y=142)
        for mode, ink, red in (('light', '#1f1e1d', '#d9421c'), ('dark', '#f3f3f1', '#f0562c')):
            (DESIGN / f'{name}-{mode}.svg').write_text(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {round(width + 2)} 154"><path d="{a}" fill="{ink}"/><path d="{b}" fill="{red}"/></svg>', encoding='utf-8', newline='\n')
    print('標題 SVG 已更新。web/src/components/Wordmark.vue 的 path 要手動貼上 wordmark-centered 的內容。')


if __name__ == '__main__':
    check(); css(); art(); icons()
    if '--wordmark' in sys.argv: wordmark()
    print('完成')
