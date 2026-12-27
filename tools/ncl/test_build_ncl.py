import contextlib, gzip, io, json, os, pathlib, sqlite3, sys, tempfile, unittest, urllib.error
from unittest import mock
import build_ncl as b

NEW = "申請書名,作者,出版機構,版次,預訂出版日,ISBN,頁數\r\n"
OLD = "ISBN,出版機構,申請書名,作者,預訂出版日\r\n"
NBINET = "ISBN,題名,編著者,版次,出版地,出版者,面頁數尺寸,集叢,出版年,館藏地及索書號\r\n"
HOLDINGS = "年度,系統號,題名,作者,ISBN,出版項,出版年\r\n"
A, B, C, D = 9789571234564, 9789571234571, 9789860000009, 9780306406157   # D 是外文書


def run(*args):
    with mock.patch.object(sys, "argv", ["x", *map(str, args)]), mock.patch.object(b.time, "sleep"), contextlib.redirect_stdout(io.StringIO()) as out:
        b.main()
    return out.getvalue()


def run_with(web, *args):
    def fetch(url):
        if url not in web:
            raise urllib.error.HTTPError(url, 404, "Not Found", None, None)
        return web[url]
    with mock.patch.object(b, "fetch", fetch):
        return run(*args)


def dataset(*items):
    return json.dumps({"result": {"distribution": [dict(resourceDescription=d, resourceDownloadUrl=u, resourceFormat="CSV") for d, u in items]}}).encode()


class T(unittest.TestCase):
    def setUp(self):
        d = tempfile.TemporaryDirectory(); self.addCleanup(d.cleanup); self.d = pathlib.Path(d.name); self.raw = self.d / "raw"; self.raw.mkdir()

    def all(self, name="n.db", columns="isbn, title, author, publisher, pub_date"):
        db = sqlite3.connect(self.d / name); r = db.execute(f"select {columns} from book order by isbn").fetchall(); db.close(); return r

    def put(self, name, text, age=0):
        f = self.raw / f"{name}.csv.gz"; f.write_bytes(gzip.compress(text.encode())); os.utime(f, (1e9 - age, 1e9 - age))

    def test_isbn(self):
        self.assertEqual(b.isbn13("978-0-306-40615-7"), 9780306406157)
        self.assertEqual(b.isbn13("0-306-40615-2"), 9780306406157)
        self.assertEqual(b.isbn13("080442957X"), 9780804429573)
        self.assertIsNone(b.isbn13("9780306406158")); self.assertIsNone(b.isbn13("")); self.assertIsNone(b.isbn13("4710088412345"))

    def test_bom_quotes_and_column_order(self):
        (self.d / "a.csv").write_bytes(("\ufeff" + NEW + '"書名, 有逗號\n換行","甲著 ; 乙譯",青空文化,初版,2025/12,9780306406157,約367分\r\n').encode())
        (self.d / "b.csv").write_bytes((OLD + "9791090636071,綠野,另一本,丙,2024/01\r\n").encode())
        run("--out", self.d / "n.db", "--files", self.d / "a.csv", self.d / "b.csv")
        self.assertEqual(self.all(), [(9780306406157, "書名, 有逗號 換行", "甲著 ; 乙譯", "青空文化", "2025/12"), (9791090636071, "另一本", "丙", "綠野", "2024/01")])

    def test_unknown_header_is_reported(self):
        with self.assertRaisesRegex(b.BadFile, "找不到"):
            b.rows("甲,乙\r\n1,2\r\n".encode())

    def test_html_error_page_rejected(self):
        with self.assertRaises(b.BadFile):
            b.rows(b"<html><body>error</body></html>")

    # ── 圖書館編目格式 ──

    def test_catalog_cleaning(self):
        for raw, want in {"漫畫家入門 /": "漫畫家入門", "狼之時 = Minnesota /": "狼之時", "民主的擂台 :": "民主的擂台", "放學後堤防日誌.": "放學後堤防日誌",
                          "速戰速決 : 分類辭典 /": "速戰速決: 分類辭典", "那個人。後來...": "那個人。後來...", "閱讀(": "閱讀"}.items():
            self.assertEqual(b.clean_title(raw), want)
        for raw, want in {"梁立文, 文字作者": "梁立文著", "小坂泰之 作": "小坂泰之著", "晨羽": "晨羽著", "玉置永吉, 1980-": "玉置永吉著", "林凱雄 (翻譯學), 1980- 譯者": "林凱雄譯",
                          "曾芷琳 (應用美術), 文字作者 https://ld.ncl.edu.tw/authority/1": "曾芷琳著", "平實導師 述著": "平實導師著",
                          "奈斯博 (Nesbø, Jo), 文字作者": "", "Ferry, Tim, author.": "", "": ""}.items():
            self.assertEqual(b.clean_author(raw), want, raw)
        for raw, want in {"新北市 : 八旗文化出版 : 遠足文化事業股份有限公司發行, 2023.09": "八旗文化出版", "臺北市 : 千佛山出版社, 2023.07.01": "千佛山出版社", "Taipei, Taiwan : Caves Books, 2023.": "Caves Books",
                          "知遠文化事業有限公司; 台灣廣廈有聲圖書有限公司發行; 國際學村出版": "國際學村出版", "台北 : 甲圖書": "甲圖書", "青文": "青文", "": ""}.items():
            self.assertEqual(b.clean_publisher(raw), want, raw)
        self.assertEqual([b.short_publisher(x) for x in ("大石國際文化有限公司", "高立圖書有限公司", "遠足文化事業股份有限公司", "青文出版社")], ["大石國際文化", "高立圖書", "遠足文化", "青文出版社"])
        self.assertEqual([b.clean_date(*x) for x in (("甲 : 乙, 2024.08", "2024"), ("甲 : 乙, 1969.", "1969"), ("乙", "20uu"), ("乙", "2026"))], ["2024-08", "1969", "", "2026"])

    def test_catalogs_only_fill_gaps(self):
        self.put("monthly-202601-aaaaaaaa", NEW + f"每月的書,甲著,青空,初版,2026-01,{A},1\r\n另一本,乙著,青空,初版,2026-01,{C},1\r\n")
        self.put("nbinet-2026Q1-bbbbbbbb", NBINET + f'"{A}; 9571234567",季檔的書 /,丙 著,初版,臺北市 :,青空文化事業有限公司,1面,樂活 ; 8,2026,x\r\n'
                 f'{C},另一本 /,乙 著,初版,臺北市 :,青空文化事業有限公司,1面,,2026,x\r\n{B},只有季檔有 /,,初版,臺北市 :,青空文化事業有限公司,1面,書系,2020,x\r\n{D},Foreign book /,"Doe, John",,New York :,Knopf,1p,,2020,x\r\n')
        self.put("holdings-2024-cccccccc", HOLDINGS + f'2024,1,只有季檔有 :,"丁, 文字作者","{B} (平裝) : NT$500","臺北市 : 別家股份有限公司, 2020.05",2020\r\n')
        run("--out", self.d / "n.db", "--raw", self.raw)
        # 出版社改成每月書訊的寫法；館藏書目只補季檔沒有的作者；外文書不收
        self.assertEqual(self.all(columns="isbn, title, author, publisher, pub_date, series, rank"), [
            (A, "每月的書", "甲著", "青空", "2026-01", "樂活 ; 8", 0), (B, "只有季檔有", "丁著", "青空", "2020", "書系", 1), (C, "另一本", "乙著", "青空", "2026-01", "", 0)])
        # 之後每月書訊有了，就換成每月書訊的寫法，系列留著
        for f in self.raw.iterdir(): f.unlink()
        self.put("monthly-202602-dddddddd", NEW + f"正式書名 (第1冊),戊著,綠野,初版,2026-02,{B},1\r\n")
        run("--out", self.d / "m.db", "--previous", self.d / "n.db", "--raw", self.raw)
        self.assertEqual(self.all("m.db", "title, author, publisher, pub_date, series, rank")[1], ("正式書名 (第1冊)", "戊著", "綠野", "2026-02", "書系", 0))

    def test_extra_columns(self):
        head = "申請書名,作者,出版機構,預訂出版日,ISBN,建議上架分類,分級註記,資料類型,其他裝訂方式,關鍵字\r\n"
        self.put("monthly-202601-aaaaaaaa", head + f"漫畫,甲,青空,2026-01,{A},漫畫書,限制級,圖書,平裝首刷限定版,無\r\n輕小說,乙,青空,2026-01,{B},小說,普遍級,數位平台電子書,EPUB,輕小說\r\n大開本,丙,青空,2026-01,{C},考試用書,普遍級,圖書,25K平裝,\r\n")
        run("--out", self.d / "n.db", "--raw", self.raw)
        columns = "category, rating, medium, binding"
        self.assertEqual(self.all(columns=columns), [("漫畫", "限制級", "", "平裝首刷限定版"), ("輕小說", "", "ebook", ""), ("", "", "", "")])
        # 較早的月份沒有這些欄位，不能把已經有的清掉
        self.put("monthly-202602-bbbbbbbb", NEW + f"漫畫,甲,青空,初版,2026-02,{A},1\r\n")
        self.assertIn("這份檔案沒有：", run("--out", self.d / "m.db", "--previous", self.d / "n.db", "--raw", self.raw))
        self.assertEqual(self.all("m.db", columns)[0], ("漫畫", "限制級", "", "平裝首刷限定版"))

    def test_newer_download_of_the_same_month_wins(self):
        self.put("monthly-202601-zzzzzzzz", NEW + f"舊書名,甲著,青空,初版,2026-01,{A},1\r\n", age=100)
        self.put("monthly-202601-aaaaaaaa", NEW + f"更正的書名,甲著,青空,初版,2026-01,{A},1\r\n")
        run("--out", self.d / "n.db", "--raw", self.raw)
        self.assertEqual(self.all()[0][1], "更正的書名")

    def test_upgrades_a_database_from_before_series(self):
        db = sqlite3.connect(self.d / "old.db"); db.executescript(b.SCHEMA); db.execute("insert into book values (?,?,?,?,?)", (A, "舊的", "甲著", "青空", "2024")); db.commit(); db.close()
        self.put("nbinet-2026Q1-bbbbbbbb", NBINET + f"{A},季檔 /,,,,青空,,樂活 ; 8,2026,x\r\n")
        run("--out", self.d / "n.db", "--previous", self.d / "old.db", "--raw", self.raw)
        self.assertEqual(self.all(columns="title, series, rank"), [("舊的", "樂活 ; 8", 0)])

    # ── 下載與存檔 ──

    def web(self, **extra):
        return {b.DATASET.format(6730): dataset(("提供114年12月份各出版者…", "u1"), ("提供115年5月份各出版者…", "u2")), b.DATASET.format(7502): dataset(("NBINet圖書聯合目錄(115年第3季)", "u3")),
                b.DATASET.format(27311): dataset(("國家圖書館113年度新增書目資訊", "u4")), "u1": (NEW + f"新書,甲,青空,初版,2025/12,{A},1\r\n").encode(), "u2": b"\n<html>",
                "u3": (NBINET + f"{B},季檔 /,,,,青空,,,2026,x\r\n").encode(), **extra}

    def test_download_keeps_every_version(self):
        self.raw.rmdir()
        out = run_with(self.web(), "--download", self.raw)
        self.assertIn("monthly-202605 下載失敗", out); self.assertIn("holdings-2024 下載失敗", out)
        first = {f.name for f in self.raw.iterdir()}
        self.assertEqual({n[:-16] for n in first}, {"monthly-202512", "nbinet-2026Q3"})
        content = {f.name: f.read_bytes() for f in self.raw.iterdir()}
        run_with(self.web(), "--download", self.raw)
        self.assertEqual({f.name: f.read_bytes() for f in self.raw.iterdir()}, content)   # 內容一樣，檔名和位元組都一樣
        run_with(self.web(u1=(NEW + f"改過,甲,青空,初版,2025/12,{A},1\r\n").encode()), "--download", self.raw)
        self.assertEqual(len(first - {f.name for f in self.raw.iterdir()}), 0); self.assertEqual(len(list(self.raw.iterdir())), 3)

    def test_one_unreadable_list_does_not_stop_the_others(self):
        web = self.web(); del web[b.DATASET.format(6730)]
        self.assertIn("monthly 的檔案清單讀不到", run_with(web, "--download", self.raw))
        self.assertEqual(len(list(self.raw.iterdir())), 1)

    def test_total_download_failure(self):
        with self.assertRaises(SystemExit):
            run_with({}, "--download", self.raw)

    def test_accumulates_and_survives_one_bad_file(self):
        (self.d / "old.csv").write_bytes((OLD + "9791090636071,綠野,舊月份,丙,2024/01\r\n").encode())
        run("--out", self.d / "old.db", "--files", self.d / "old.csv")
        self.put("monthly-202512-aaaaaaaa", NEW + "新書,甲,青空,初版,2025/12,9780306406157,1\r\n"); self.put("monthly-202605-bbbbbbbb", "格式變了\r\n1\r\n")
        out = run("--out", self.d / "n.db", "--previous", self.d / "old.db", "--raw", self.raw)
        self.assertEqual([r[1] for r in self.all()], ["新書", "舊月份"])
        self.assertIn("monthly-202605-bbbbbbbb.csv.gz 匯入失敗", out); self.assertIn("202512: 1 筆", out)

    def test_total_failure_keeps_old_output(self):
        run("--out", self.d / "n.db", "--empty")
        size = (self.d / "n.db").stat().st_size
        self.put("monthly-202512-aaaaaaaa", "x")
        with self.assertRaises(SystemExit):
            run("--out", self.d / "n.db", "--raw", self.raw)
        self.assertEqual((self.d / "n.db").stat().st_size, size)

    def test_rebuild_starts_over_but_never_shrinks(self):
        self.put("monthly-202601-aaaaaaaa", NEW + f"甲書,甲著,青空,初版,2026-01,{A},1\r\n乙書,乙著,青空,初版,2026-01,{C},1\r\n")
        run("--out", self.d / "old.db", "--raw", self.raw)
        db = sqlite3.connect(self.d / "old.db"); db.execute("update book set title = '錯的'"); db.commit(); db.close()
        run("--out", self.d / "n.db", "--previous", self.d / "old.db", "--raw", self.raw, "--rebuild")
        self.assertEqual({r[1] for r in self.all()}, {"甲書", "乙書"})
        self.put("monthly-202601-aaaaaaaa", NEW + f"甲書,甲著,青空,初版,2026-01,{A},1\r\n")
        with self.assertRaisesRegex(SystemExit, "筆數異常"):
            run("--out", self.d / "n.db", "--previous", self.d / "old.db", "--raw", self.raw, "--rebuild")

    def test_legacy_months(self):
        m = b.legacy("202511")
        self.assertEqual(list(m), ["202511", "202512", "202601", "202602", "202603", "202604"])


if __name__ == "__main__":
    unittest.main()
