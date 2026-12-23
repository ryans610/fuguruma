#!/usr/bin/env python3
"""把國圖「臺灣出版新書預告書訊」開放資料做成唯讀 SQLite。只用 Python 標準函式庫。

資料來源：國家圖書館，政府資料開放授權條款第 1 版，https://data.gov.tw/dataset/6730

data.gov.tw 只列出最近 12 個月，而且 2026 年 5 月起網址沒有規律。
所以每次都從舊的 ncl.db 往上累加，過期的月份才不會消失。

  python build_ncl.py --out ncl.db --previous old.db        一般更新
  python build_ncl.py --out ncl.db --legacy-from 202401     第一次建立，順便抓舊網址的月份
  python build_ncl.py --out ncl.db --files a.csv b.csv      匯入手動下載的 CSV
  python build_ncl.py --out ncl.db --empty                  建立空檔
"""
import argparse, csv, datetime, io, json, pathlib, re, shutil, sqlite3, sys, time, urllib.error, urllib.request

DATASET = "https://data.gov.tw/api/v2/rest/dataset/6730"
LEGACY = "https://isbn.ncl.edu.tw/NEW_ISBNNet/opendata/{}_isbn.csv"
# 欄位數量與順序逐年不同，一律用名稱對應。左邊是我們的欄位，右邊是可接受的標題。
HEADERS = {
    "isbn": ("ISBN", "國際標準書號"),
    "title": ("申請書名", "書名", "題名"),
    "author": ("作者", "著者"),
    "publisher": ("出版機構", "出版者", "出版社"),
    "pub_date": ("預訂出版日", "預定出版日", "出版日期", "出版年月"),
}
SCHEMA = """
create table if not exists book (
  isbn integer primary key, title text not null, author text not null, publisher text not null, pub_date text not null);
create table if not exists source (name text primary key, imported integer not null, imported_at text not null);
"""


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


def rows(data):
    text = data.decode("utf-8-sig")
    reader = csv.reader(io.StringIO(text, newline=""))
    header = [h.strip() for h in next(reader, [])]
    at = {}
    for field, names in HEADERS.items():
        found = next((header.index(n) for n in names if n in header), None)
        if found is None:
            raise BadFile(f"找不到「{field}」欄位，實際標題是：{header[:30]}")
        at[field] = found
    total = 0
    good = []
    for r in reader:
        if not any(c.strip() for c in r):
            continue
        total += 1
        get = lambda f: re.sub(r"\s+", " ", r[at[f]]).strip() if at[f] < len(r) else ""
        n, title = isbn13(get("isbn")), get("title")
        if n and title:
            good.append((n, title, get("author"), get("publisher"), get("pub_date")))
    if total == 0 or len(good) < total * 0.5:
        raise BadFile(f"{total} 筆中只有 {len(good)} 筆可用，格式可能變了")
    return good


def load(db, name, data):
    good = rows(data)
    with db:
        db.executemany("insert into book values (?,?,?,?,?) on conflict (isbn) do update set "
                       "title=excluded.title, author=excluded.author, publisher=excluded.publisher, pub_date=excluded.pub_date", good)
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


def month_of(item):
    """「提供114年12月份…」→ 202512"""
    m = re.search(r"(\d{3})年(\d{1,2})月", item.get("resourceDescription") or "")
    return f"{int(m[1]) + 1911}{int(m[2]):02d}" if m else None


def listed():
    dist = json.loads(fetch(DATASET))["result"]["distribution"]
    return {month_of(d) or d["resourceDownloadUrl"]: d["resourceDownloadUrl"] for d in dist}


def legacy(start):
    y, m = int(start[:4]), int(start[4:])
    out = {}
    while (y, m) <= (2026, 4):
        out[f"{y}{m:02d}"] = LEGACY.format(f"{y}{m:02d}")
        y, m = (y + 1, 1) if m == 12 else (y, m + 1)
    return out


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("--out", required=True, type=pathlib.Path)
    a.add_argument("--previous", type=pathlib.Path)
    a.add_argument("--legacy-from", metavar="YYYYMM")
    a.add_argument("--files", nargs="+", type=pathlib.Path)
    a.add_argument("--empty", action="store_true")
    a = a.parse_args()

    tmp = a.out.with_suffix(".tmp")
    tmp.unlink(missing_ok=True)
    if a.previous:
        shutil.copyfile(a.previous, tmp)
    db = sqlite3.connect(tmp)
    db.executescript(SCHEMA)
    before = db.execute("select count(*) from book").fetchone()[0]

    failed = []
    if a.files:
        for f in a.files:
            load(db, f.name, f.read_bytes())
    elif not a.empty:
        sources = {**(legacy(a.legacy_from) if a.legacy_from else {}), **listed()}
        for name, url in sorted(sources.items()):
            try:
                load(db, name, fetch(url))
            except (BadFile, UnicodeDecodeError, OSError) as e:   # 單月失敗不影響其他月份
                failed.append(name)
                print(f"::warning::{name} 匯入失敗：{e}")
            time.sleep(1)
        if len(failed) == len(sources):
            sys.exit("所有月份都失敗，不產生檔案")

    after = db.execute("select count(*) from book").fetchone()[0]
    if after < before or (after == 0 and not a.empty):
        sys.exit(f"筆數異常：原本 {before}，現在 {after}，不產生檔案")
    db.execute("vacuum")
    db.close()
    tmp.replace(a.out)
    print(f"完成：{before} → {after} 筆，{a.out.stat().st_size / 1e6:.1f} MB" + (f"，失敗 {len(failed)} 個月" if failed else ""))


if __name__ == "__main__":
    main()
