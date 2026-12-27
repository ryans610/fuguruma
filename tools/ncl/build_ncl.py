#!/usr/bin/env python3
"""把國圖的開放資料做成唯讀 SQLite。只用 Python 標準函式庫。

資料來源：國家圖書館，政府資料開放授權條款第 1 版
  monthly   臺灣出版新書預告書訊  https://data.gov.tw/dataset/6730   只列最近 12 個月
  nbinet    NBINet 圖書聯合目錄   https://data.gov.tw/dataset/7502   只列最新一季
  holdings  國家圖書館館藏書目    https://data.gov.tw/dataset/27311  只列最新一年

過期的檔案會從官方清單消失，所以分成兩步：先把原始檔全部存下來，再從上一版 ncl.db 往上累加。
想多收欄位或改合併規則時，用存下來的原始檔全部重建。

  python build_ncl.py --download raw                          下載目前公開的檔案
  python build_ncl.py --download raw --legacy-from 202401     順便抓已經不在清單上的舊月份
  python build_ncl.py --out ncl.db --previous old.db --raw raw   一般更新
  python build_ncl.py --out ncl.db --previous old.db --raw raw --rebuild   全部重建，筆數不能比上一版少
  python build_ncl.py --out ncl.db --files a.csv b.csv        匯入手動下載的每月 CSV
  python build_ncl.py --out ncl.db --empty                    建立空檔
"""
import argparse, collections, contextlib, csv, datetime, gzip, hashlib, io, json, pathlib, re, shutil, sqlite3, sys, time, urllib.error, urllib.request

DATASET = "https://data.gov.tw/api/v2/rest/dataset/{}"
LEGACY = "https://isbn.ncl.edu.tw/NEW_ISBNNet/opendata/{}_isbn.csv"
# 順序就是優先順序：每月書訊的書名、作者、出版社寫法最完整，其他來源只補沒有的書和空白的欄位
KINDS = {"monthly": 6730, "nbinet": 7502, "holdings": 27311}
# 欄位數量與順序逐年不同，一律用名稱對應。左邊是我們的欄位，右邊是可接受的標題。
HEADERS = {
    "monthly": {
        "isbn": ("ISBN", "國際標準書號"),
        "title": ("申請書名", "書名", "題名"),
        "author": ("作者", "著者"),
        "publisher": ("出版機構", "出版者", "出版社"),
        "pub_date": ("預訂出版日", "預定出版日", "出版日期", "出版年月"),
    },
    "nbinet": {"isbn": ("ISBN",), "title": ("題名", "書名"), "author": ("編著者", "作者"), "publisher": ("出版者",), "pub_date": ("出版年",), "series": ("集叢", "集叢名")},
    "holdings": {"isbn": ("ISBN",), "title": ("題名", "書名"), "author": ("作者",), "publisher": ("出版項",), "pub_date": ("出版年",)},
}
# 有就收，沒有也不算格式錯誤。較早的月份不一定有
OPTIONAL = {"monthly": {"shelf": ("建議上架分類",), "rating": ("分級註記",), "medium": ("資料類型",), "binding": ("其他裝訂方式",), "keywords": ("關鍵字",)}}
SCHEMA = """
create table if not exists book (
  isbn integer primary key, title text not null, author text not null, publisher text not null, pub_date text not null);
create table if not exists source (name text primary key, imported integer not null, imported_at text not null);
"""
FIELDS = ("title", "author", "publisher", "pub_date", "series", "category", "rating", "medium", "binding")


class BadFile(Exception):
    pass


def isbn13(raw):
    s = re.sub(r"[^0-9Xx]", "", raw or "").upper()
    if re.fullmatch(r"\d{9}[\dX]", s):
        if sum((10 if c == "X" else int(c)) * (10 - i) for i, c in enumerate(s)) % 11:
            return None
        s = "978" + s[:9]
        return int(s + str(-sum(int(c) * (3 if i % 2 else 1) for i, c in enumerate(s)) % 10))
    if not re.fullmatch(r"97[89]\d{10}", s):
        return None
    return int(s) if sum(int(c) * (3 if i % 2 else 1) for i, c in enumerate(s)) % 10 == 0 else None


# ── 圖書館編目格式的清理（nbinet、holdings）─────────────────────

ROLES = {"文字作者": "著", "作者": "著", "author": "著", "著": "著", "作": "著", "原作": "著", "原著": "著", "文": "著", "圖文": "著", "漫畫": "著", "撰": "著",
         "編著": "編著", "編著者": "編著", "主編": "主編", "總編輯": "主編", "編輯": "編", "編者": "編", "編": "編", "editor": "編",
         "譯者": "譯", "譯": "譯", "translator": "譯", "插圖者": "繪", "圖": "繪", "繪": "繪", "illustrator": "繪", "攝影": "攝影", "攝影者": "攝影",
         "述": "著", "述著": "著", "口述": "著", "編撰": "編", "編纂": "編", "編譯": "編譯"}


def clean_title(s):
    """「狼之時 = Minnesota /」→「狼之時」。檔案只留到子欄位的分隔符號，後面的副題名或冊次已經沒了。"""
    s = re.split(r"\s*=\s", s + " ")[0]
    return re.sub(r"\s+:\s+", ": ", re.sub(r"[\s/:;=]+$|(?<!\.)\.\s*$", "", s.rstrip(" /:;=(（"))).strip()


def clean_author(s):
    """「梁立文, 文字作者」→「梁立文著」。外國作者在這裡只有姓的譯名，不是書上印的名字，所以留空給其他來源補。"""
    out = []
    for one in re.sub(r"https?://\S+", "", s).split("|"):
        if re.search(r"\([^)]*[A-Za-zÀ-ž]{2,}[^)]*\)", one):
            continue
        one = re.sub(r"\([^)]*\)|（[^）]*）", "", one)
        one = re.sub(r",?\s*(1\d|20)\d\d\??-(\d{4})?", "", one).strip(" .,")
        m = re.fullmatch(r"(.+?)[\s,]+(\S+)", one)
        name, role = (m[1].strip(" ,"), ROLES[m[2]]) if m and m[2] in ROLES else (one, "著")
        if re.search(r"[\u3040-\u30ff\u3400-\u9fff]", name) and "," not in name:
            out.append(name + role)
    return "; ".join(out)


PLACE = re.compile(r".{1,4}[市縣](.{1,3}[區鄉鎮市])?|[臺台][灣北中南東]|高雄|新竹|出版[地者]不詳|S\.[ln]\.?|(New )?(Taiwan|Taipei|Taichung|Tainan|Kaohsiung|Hsinchu)( City)?(, *(Taiwan|R\.?O\.?C\.?))*\.?")


def clean_publisher(s):
    """「新北市 : 八旗文化出版 : 遠足文化事業股份有限公司發行, 2023.09」→「八旗文化出版」"""
    parts = [p.strip(" ,[]") for p in re.split(r"\s*[:;]\s*", re.sub(r",?\s*[\[c]?\d{4}[\d.\]\-\s]*$", "", s))]
    parts = [p for p in parts if p and not PLACE.fullmatch(p)]
    own = [p for p in parts if not re.search(r"(發行|經銷|代理|印刷)$", p)] or parts
    return re.sub(r"社出版$", "社", next((p for p in own if p.endswith("出版")), own[0] if own else ""))


def short_publisher(s):
    return re.sub(r"(文化)?(事業)?(股份)?有限公司.*$", lambda m: m[1] or "", s) or s


def clean_date(field, raw):
    m = re.search(r"((?:19|20)\d\d)(?:\.(\d{1,2}))?[\d.\]\-\s]*$", field) or re.search(r"((?:19|20)\d\d)()", raw)
    return "" if not m else f"{m[1]}-{int(m[2]):02d}" if m[2] and 1 <= int(m[2]) <= 12 else m[1]


def extra(v):
    """每月書訊的其他欄位，只留新增書時用得到的：分類拿來建議標籤，裝訂拿來分辨特裝版"""
    novel = "輕小說" if "輕小說" in v["title"] + v.get("keywords", "") else "小說"
    medium = v.get("medium", "")
    binding = v.get("binding", "")
    return {"category": {"漫畫書": "漫畫", "小說": novel}.get(v.get("shelf"), ""),
            "rating": "限制級" if v.get("rating") == "限制級" else "",
            "medium": "ebook" if "電子書" in medium else "",
            # 「EPUB」「25K平裝」不是版本；「平裝首刷限定版」「平裝附光碟片」才是
            "binding": binding if medium == "圖書" and re.search("版|附|盒", binding) else ""}


def rows(data, kind="monthly"):
    """回傳 [(isbn, {欄位: 值})]"""
    text = data.decode("utf-8-sig")
    reader = csv.reader(io.StringIO(text, newline=""))
    header = [h.strip() for h in next(reader, [])]
    at = {}
    for field, names in HEADERS[kind].items():
        found = next((header.index(n) for n in names if n in header), None)
        if found is None:
            raise BadFile(f"找不到「{field}」欄位，實際標題是：{header[:30]}")
        at[field] = found
    optional = {field: header.index(n) for field, names in OPTIONAL.get(kind, {}).items() for n in names if n in header}
    if missing := OPTIONAL.get(kind, {}).keys() - optional.keys():
        print(f"  這份檔案沒有：{'、'.join(OPTIONAL[kind][m][0] for m in sorted(missing))}")
    at |= optional
    total = 0
    good = []
    for r in reader:
        if not any(c.strip() for c in r):
            continue
        total += 1
        v = {f: re.sub(r"\s+", " ", r[i]).strip() if i < len(r) else "" for f, i in at.items()}
        raw = v.pop("isbn")
        if kind == "monthly":
            isbns = {isbn13(raw)} - {None}
            v = {f: v[f] for f in ("title", "author", "publisher", "pub_date")} | extra(v)
        else:
            # 一格可能有好幾個號碼和裝訂、定價。外文書交給 Google Books 和 Open Library，它們的書名和作者比較完整
            isbns = {n for p in re.split(r"[^0-9Xx-]+", raw) if (n := isbn13(p)) and re.match(r"978(957|986|626)", str(n))}
            v = {"title": clean_title(v["title"]), "author": clean_author(v["author"]), "publisher": clean_publisher(v["publisher"]),
                 "pub_date": clean_date(v["publisher"], v["pub_date"]), "series": v.get("series", "").strip(" .;")}
        if v["title"]:
            good += [(n, dict.fromkeys(FIELDS, "") | v) for n in sorted(isbns)]
    if total == 0 or len(good) < total * (0.5 if kind == "monthly" else 0.1):
        raise BadFile(f"{total} 筆中只有 {len(good)} 筆可用，格式可能變了")
    return good


def load(db, name, data, kind="monthly"):
    good, rank = rows(data, kind), list(KINDS).index(kind)
    if rank:
        # 圖書館寫公司全名，每月書訊寫慣用名。用兩邊都有的書找出對應，同一家出版社才不會有兩種寫法
        known = dict(db.execute("select isbn, publisher from book where rank = 0"))
        seen = collections.defaultdict(collections.Counter)
        for n, v in good:
            if n in known and v["publisher"]:
                seen[v["publisher"]][known[n]] += 1
        same = {p: c.most_common(1)[0] for p, c in seen.items()}
        for _, v in good:
            usual, count = same.get(v["publisher"], ("", 0))
            v["publisher"] = usual if usual and count >= 2 and count >= sum(seen[v["publisher"]].values()) * 0.8 else short_publisher(v["publisher"])
    keep = "case when (excluded.{0} <> '' and excluded.rank <= book.rank) or book.{0} = '' then excluded.{0} else book.{0} end"
    with db:
        db.executemany(f"insert into book (isbn, {', '.join(FIELDS)}, rank) values ({', '.join('?' * (len(FIELDS) + 2))}) on conflict (isbn) do update set "
                       + ", ".join(f"{f} = {keep.format(f)}" for f in FIELDS) + ", rank = min(excluded.rank, book.rank)",
                       [(n, *(v[f] for f in FIELDS), rank) for n, v in good])
        db.execute("insert or replace into source values (?,?,?)", (name, len(good), datetime.date.today().isoformat()))
    print(f"{name}: {len(good)} 筆")


def fetch(url):
    req = urllib.request.Request(url, headers={"User-Agent": "Fuguruma/0.1 (personal library)"})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(req, timeout=90) as r:
                return r.read()
        except urllib.error.HTTPError as e:
            if e.code < 500 or attempt == 2:
                raise
        except (urllib.error.URLError, TimeoutError):
            if attempt == 2:
                raise
        time.sleep(5 * (attempt + 1))


def period(kind, item):
    """「提供114年12月份…」→ 202512，「(115年第3季)」→ 2026Q3，「113年度…」→ 2024。看不出來就用網址，不會蓋掉別的檔案"""
    text = item.get("resourceDescription") or ""
    m = re.search({"monthly": r"(\d{3})年(\d{1,2})月", "nbinet": r"(\d{3})年第(\d)季", "holdings": r"(\d{3})()年"}[kind], text)
    if not m:
        return hashlib.sha256(item["resourceDownloadUrl"].encode()).hexdigest()[:12]
    year = int(m[1]) + 1911
    return {"monthly": lambda: f"{year}{int(m[2]):02d}", "nbinet": lambda: f"{year}Q{m[2]}", "holdings": lambda: str(year)}[kind]()


def listed(kind):
    dist = json.loads(fetch(DATASET.format(KINDS[kind])))["result"]["distribution"]
    return {period(kind, d): d["resourceDownloadUrl"] for d in dist if (d.get("resourceFormat") or "CSV").upper() == "CSV"}


def legacy(start):
    y, m = int(start[:4]), int(start[4:])
    out = {}
    while (y, m) <= (2026, 4):
        out[f"{y}{m:02d}"] = LEGACY.format(f"{y}{m:02d}")
        y, m = (y + 1, 1) if m == 12 else (y, m + 1)
    return out


def download(folder, legacy_from):
    """檔名帶內容的雜湊：同樣的檔案不會重存，國圖改了內容就另存一份，不會蓋掉舊的。"""
    folder.mkdir(parents=True, exist_ok=True)
    saved = failed = 0
    for kind in KINDS:
        try:
            sources = {**(legacy(legacy_from) if legacy_from and kind == "monthly" else {}), **listed(kind)}
        except (OSError, ValueError, KeyError) as e:
            failed += 1
            print(f"::warning::{kind} 的檔案清單讀不到：{e}")
            continue
        for name, url in sorted(sources.items()):
            try:
                data = fetch(url)
                if data.lstrip()[:1] in (b"", b"<"):
                    raise BadFile("拿到的是網頁或空檔，不是 CSV")
                target = folder / f"{kind}-{name}-{hashlib.sha256(data).hexdigest()[:8]}.csv.gz"
                target.write_bytes(gzip.compress(data, mtime=0))
                saved += 1
                print(f"{kind}-{name}: {len(data) / 1e6:.1f} MB")
            except (BadFile, OSError) as e:   # 單一檔案失敗不影響其他檔案
                failed += 1
                print(f"::warning::{kind}-{name} 下載失敗：{e}")
            time.sleep(1)
    if not saved:
        sys.exit("全部下載失敗")
    print(f"下載 {saved} 個檔案" + (f"，失敗 {failed} 個" if failed else ""))


def open_db(path):
    db = sqlite3.connect(path)
    db.executescript(SCHEMA)
    have = {r[1] for r in db.execute("pragma table_info(book)")}
    # 舊版只有每月書訊，所以 rank 都是 0
    for column in FIELDS + ("rank",):
        if column not in have:
            db.execute(f"alter table book add column {column} " + ("integer not null default 0" if column == "rank" else "text not null default ''"))
    return db


def count(path):
    with contextlib.closing(sqlite3.connect(path)) as db:
        return db.execute("select count(*) from book").fetchone()[0]


def build(db, a, before):
    failed = []
    for f in a.files or []:
        load(db, f.name, f.read_bytes())
    if a.raw:
        # 每月書訊要先進去，其他來源才能對照出版社的寫法。同一期有好幾份時，後下載的蓋過先下載的
        files = [(list(KINDS).index(k), n, f.stat().st_mtime, f) for f in a.raw.glob("*.csv.gz") for k, n, _ in [f.name.split("-", 2)] if k in KINDS]
        for rank, n, _, f in sorted(files):
            kind = list(KINDS)[rank]
            try:
                load(db, n if kind == "monthly" else f"{kind}-{n}", gzip.decompress(f.read_bytes()), kind)
            except (BadFile, UnicodeDecodeError, OSError, EOFError) as e:   # 單一檔案失敗不影響其他檔案
                failed.append(f.name)
                print(f"::warning::{f.name} 匯入失敗：{e}")
        if len(failed) == len(files):
            sys.exit("沒有任何檔案可以匯入，不產生檔案")
    after = db.execute("select count(*) from book").fetchone()[0]
    if after < before or (after == 0 and not a.empty):
        sys.exit(f"筆數異常：原本 {before}，現在 {after}，不產生檔案")
    db.execute("vacuum")
    return failed


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("--download", metavar="DIR", type=pathlib.Path)
    a.add_argument("--legacy-from", metavar="YYYYMM")
    a.add_argument("--out", type=pathlib.Path)
    a.add_argument("--previous", type=pathlib.Path)
    a.add_argument("--raw", metavar="DIR", type=pathlib.Path)
    a.add_argument("--rebuild", action="store_true")
    a.add_argument("--files", nargs="+", type=pathlib.Path)
    a.add_argument("--empty", action="store_true")
    p, a = a, a.parse_args()
    if a.download:
        return download(a.download, a.legacy_from)
    if not a.out or not (a.raw or a.files or a.empty):
        p.error("要有 --download，或 --out 加上 --raw、--files、--empty 其中一個")

    tmp = a.out.with_suffix(".tmp")
    tmp.unlink(missing_ok=True)
    before = count(a.previous) if a.previous else 0
    if a.previous and not a.rebuild:
        shutil.copyfile(a.previous, tmp)
    with contextlib.closing(open_db(tmp)) as db:
        failed = build(db, a, before)
    tmp.replace(a.out)
    print(f"完成：{before} → {count(a.out)} 筆，{a.out.stat().st_size / 1e6:.1f} MB" + (f"，失敗 {len(failed)} 個檔案" if failed else ""))


if __name__ == "__main__":
    main()
