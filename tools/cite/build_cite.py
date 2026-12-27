#!/usr/bin/env python3
"""把城邦公開提供下載的圖書目錄整理成 CSV，再由 load.sql 寫進資料庫。

  python build_cite.py --download all_catalog.xls
  python build_cite.py all_catalog.xls cite.csv

只取查書用得到的書目欄位。內容簡介、行銷文字有著作權，不取。
結果不能放進 git、映像檔或 Actions 的 artifact，也不要印出內容，這些都是公開的。
"""
import csv, datetime, json, pathlib, re, sys, urllib.request

URL = "https://www.cite.com.tw/download/all_catalog.xls"
MINIMUM = 10_000   # 目前約兩萬本，少很多就是格式變了
# 每個工作表的標題都不一樣，一律去掉空白後用名稱對應
HEADERS = {
    "isbn": ("EAN", "EAN碼", "ISBN"),
    "title": ("書名",),
    "author": ("原著作者", "作者姓名", "作者"),
    "translator": ("翻譯作者",),
    "illustrator": ("繪圖作者", "繪者"),
    "original": ("原文書名",),
    "publisher": ("出版社名稱", "出版社"),
    "series": ("系列名稱", "叢書系列", "書系", "書系名稱"),
    "date": ("出版日期", "出版日"),
    "kind": ("商品屬性",),
    "shelf": ("書籍中類別",),
    "rating": ("級別",),
}
REQUIRED = {"isbn", "title", "author", "publisher", "date"}
NOVELS = {"推理、恐怖、驚悚", "推理小說", "奇幻、科幻", "浪漫、言情、羅曼史", "歷史、武俠"}
CJK = r"\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af"


def isbn13(raw):
    s = re.sub(r"[\s-]", "", re.sub(r"\.0$", "", str(raw))).upper()
    if re.fullmatch(r"\d{9}[\dX]", s):
        if sum((10 if c == "X" else int(c)) * (10 - i) for i, c in enumerate(s)) % 11:
            return None
        s = "978" + s[:9]
        return int(s + str(-sum(int(c) * (3 if i % 2 else 1) for i, c in enumerate(s)) % 10))
    if not re.fullmatch(r"97[89]\d{10}", s):
        return None   # 套書和贈品組用 4717 開頭的條碼，不是 ISBN
    return int(s) if sum(int(c) * (3 if i % 2 else 1) for i, c in enumerate(s)) % 10 == 0 else None


def tidy(s):
    return re.sub(r"\s+", " ", str(s)).strip()


def date(raw):
    """Excel 的日期是天數，其他工作表寫 20160106、11511（民國年月）或 115.11.12"""
    s = re.sub(r"\.0$", "", str(raw).strip())
    if re.fullmatch(r"[1-5]\d{4}", s) and int(s) >= 25000:
        d = datetime.date(1899, 12, 30) + datetime.timedelta(days=int(s))
        return f"{d.year}-{d.month:02d}"
    m = re.fullmatch(r"((?:19|20)\d\d)(\d\d)(?:\d\d)?", s) or re.fullmatch(r"(\d{2,3})(\d\d)", s) or re.match(r"(\d{2,4})[./-](\d{1,2})(?!\d)", s)
    if not m or not 1 <= int(m[2]) <= 12:
        return ""
    year = int(m[1]) + (1911 if int(m[1]) < 1000 else 0)
    return f"{year}-{int(m[2]):02d}" if 1950 <= year <= 2100 else ""


LABELS = {"圖": "繪", "繪": "繪", "繪者": "繪", "插畫": "繪", "譯": "譯", "譯者": "譯", "譯寫": "譯", "文": "著", "作者": "著", "原著": "著", "原作": "著", "原案": "著", "story": "著", "漫畫": "繪", "作畫": "繪", "審訂": "審訂", "總審訂": "審訂"}
LABEL = re.compile(r"(?:^|(?<=[\s;；、/／]))(" + "|".join(sorted(LABELS, key=len, reverse=True)) + r")\s*[:：/／─—]\s*")


NOBODY = {"無", "不詳", *LABELS, "著", "作", "編", "撰"}


def people(raw, role):
    """「A;B」「A / B」「A、B」「A\n  繪者：B」→ [(名字, 職責)]。括號裡的分隔符號不拆"""
    text = re.sub(r"【(\w+)】", r"\1：", str(raw).replace("\xa0", " ").strip())
    # 外文原名寫在第二行，是同一個人：「大衛卡里\nDavide Calì」
    text = re.sub(rf"(?<=[{CJK}])[ \t]*\n\s*[(（]?([A-Za-zÀ-ž][^\n{CJK}()（）;；]*?)[)）]?[ \t]*(?=\n|$)", r"(\1)", text)
    out, at, now = [], 0, role
    parts = []
    for m in LABEL.finditer(text):
        parts.append((now, text[at:m.start()])); at, now = m.end(), LABELS[m[1]]
    parts.append((now, text[at:]))
    for r, chunk in parts:
        # 西文的逗號是「姓, 名」或頭銜，只拆中日文名字之間的
        for name in re.split(rf"(?:[;；、/／\n]|(?<=[{CJK}])[,，](?=\s*[{CJK}]))(?![^(（]*[)）])", chunk):
            name = tidy(name).strip(" ,，.")
            if name and not re.search(r"(封面|美術|版面)設計$", name) and name not in NOBODY:
                out.append((name, r))
    return out


def light_novel(v):
    return "輕小說" in v["kind"] or v["shelf"] == "輕小說" or v["series"] == "浮文字"


def credits(v):
    authors = people(v["author"], "著")
    # 輕小說固定寫「作者 / 插畫家」。漫畫的第二個人不一定是作畫，不猜
    if light_novel(v) and "漫畫" not in v["kind"] and len(authors) == 2 and all(r == "著" for _, r in authors):
        authors[1] = (authors[1][0], "繪")
    done = {}
    for name, role in authors + people(v["translator"], "譯") + people(v["illustrator"], "繪"):
        done.setdefault((name, role))
    # 自寫自畫的繪本，兩欄是同一個人
    writers = {n for n, r in done if r == "著"}
    return [{"name": n, "role": r} for n, r in done if not (r == "繪" and n in writers)]


def category(v):
    if "漫畫" in v["kind"] or v["shelf"] == "漫畫":
        return "漫畫"
    return "輕小說" if light_novel(v) else "小說" if "小說" in v["kind"] or v["shelf"] in NOVELS else ""


def series(s):
    """「SPP_青年館」「麥田不歸類」是內部分類，不是書上印的書系"""
    return "" if re.search(r"^SPP|不[歸分]類|^其他", s) else s


def rows(sheets):
    """sheets 是 [(名稱, [[儲存格]])]，回傳 {isbn: 一列}"""
    out = {}
    for name, table in sheets:
        header = [re.sub(r"\s", "", str(h)) for h in table[0]] if table else []
        at = {f: [header.index(n) for n in names if n in header] for f, names in HEADERS.items()}
        if missing := [HEADERS[f][0] for f in sorted(REQUIRED) if not at[f]]:
            print(f"::warning::工作表「{name}」找不到{'、'.join(missing)}，整張略過")
            continue
        before = len(out)
        for r in table[1:]:
            isbn = next((n for i in at["isbn"] if (n := isbn13(r[i]))), None)
            v = {f: next((str(r[i]).strip() for i in ix if str(r[i]).strip()), "") for f, ix in at.items()}
            title = tidy(v["title"])
            if not isbn or not title or isbn in out:
                continue
            original = tidy(v["original"])
            if original[:4] == title[:4] or len(original) > 200:   # 有些只是同一個中文書名的舊版寫法
                original = ""
            out[isbn] = [isbn, title, json.dumps(credits(v), ensure_ascii=False), tidy(v["publisher"]), series(tidy(v["series"])), date(v["date"]),
                         original, category(v), "true" if v["rating"] == "限制級" else "false"]
        print(f"{name}：{len(table) - 1} 列，{len(out) - before} 本")
    return out


def main(args):
    if args[0] == "--download":
        with urllib.request.urlopen(urllib.request.Request(URL, headers={"User-Agent": "Fuguruma/0.1 (personal library)"}), timeout=120) as r:
            pathlib.Path(args[1]).write_bytes(r.read())
        return
    import xlrd
    book = xlrd.open_workbook(args[0])
    found = rows([(s.name, [s.row_values(i) for i in range(s.nrows)]) for s in book.sheets()])
    if len(found) < MINIMUM:
        sys.exit(f"只有 {len(found)} 本可用，格式可能變了，不更新")
    with open(args[1], "w", encoding="utf-8", newline="") as f:
        csv.writer(f, quoting=csv.QUOTE_ALL).writerows(found.values())
    print(f"共 {len(found)} 本")


if __name__ == "__main__":
    main(sys.argv[1:])
