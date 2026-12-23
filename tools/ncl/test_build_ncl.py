import contextlib, io, json, pathlib, sqlite3, sys, tempfile, unittest
from unittest import mock
import build_ncl as b

NEW = "申請書名,作者,出版機構,版次,預訂出版日,ISBN,頁數\r\n"
OLD = "ISBN,出版機構,申請書名,作者,預訂出版日\r\n"


def run(*args):
    with mock.patch.object(sys, "argv", ["x", *map(str, args)]), mock.patch.object(b.time, "sleep"), contextlib.redirect_stdout(io.StringIO()) as out:
        b.main()
    return out.getvalue()


class T(unittest.TestCase):
    def setUp(self):
        d = tempfile.TemporaryDirectory(); self.addCleanup(d.cleanup); self.d = pathlib.Path(d.name)

    def all(self, name="n.db"):
        db = sqlite3.connect(self.d / name); r = db.execute("select * from book order by isbn").fetchall(); db.close(); return r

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

    def test_accumulates_and_survives_one_bad_month(self):
        (self.d / "old.csv").write_bytes((OLD + "9791090636071,綠野,舊月份,丙,2024/01\r\n").encode())
        run("--out", self.d / "old.db", "--files", self.d / "old.csv")
        api = {"result": {"distribution": [
            {"resourceDescription": "提供114年12月份各出版者…", "resourceDownloadUrl": "u1"},
            {"resourceDescription": "提供115年5月份各出版者…", "resourceDownloadUrl": "u2"}]}}
        web = {b.DATASET: json.dumps(api).encode(), "u1": (NEW + "新書,甲,青空,初版,2025/12,9780306406157,1\r\n").encode(), "u2": b"<html>"}
        out = run_with(web, "--out", self.d / "n.db", "--previous", self.d / "old.db")
        self.assertEqual([r[1] for r in self.all()], ["新書", "舊月份"])
        self.assertIn("202605 匯入失敗", out); self.assertIn("202512: 1 筆", out)

    def test_total_failure_keeps_old_output(self):
        run("--out", self.d / "n.db", "--empty")
        size = (self.d / "n.db").stat().st_size
        web = {b.DATASET: json.dumps({"result": {"distribution": [{"resourceDescription": "", "resourceDownloadUrl": "u"}]}}).encode(), "u": b"x"}
        with self.assertRaises(SystemExit):
            run_with(web, "--out", self.d / "n.db")
        self.assertEqual((self.d / "n.db").stat().st_size, size)

    def test_legacy_months(self):
        m = b.legacy("202511")
        self.assertEqual(list(m), ["202511", "202512", "202601", "202602", "202603", "202604"])


def run_with(web, *args):
    with mock.patch.object(b, "fetch", web.__getitem__):
        return run(*args)


if __name__ == "__main__":
    unittest.main()
