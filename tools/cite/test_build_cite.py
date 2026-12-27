import contextlib, io, json, unittest
import build_cite as b

HEAD = ["書號", "書 名", "EAN", "ISBN", "出版社名稱", "出版日期", "系列名稱", "原著作者", "原文書名", "翻譯作者", "繪圖作者", "內容簡介", "書籍中類別", "級別"]
SPP = ["EAN", "書 號", "書 名", "作 者 姓 名", "商品屬性", "系列名稱", "出版社", "出版日期", "級別"]
A, B, C = 9789571234564, 9789571234571, 9789571234588


def rows(*sheets):
    with contextlib.redirect_stdout(io.StringIO()) as out:
        return b.rows(sheets), out.getvalue()


class T(unittest.TestCase):
    def people(self, raw, role="著"):
        return " ".join(f"{n}:{r}" for n, r in b.people(raw, role))

    def test_people(self):
        for raw, want in {
            "作者甲;作者乙": "作者甲:著 作者乙:著", "作者甲 / 作者乙": "作者甲:著 作者乙:著", "作者甲、作者乙": "作者甲:著 作者乙:著", "作者甲,作者乙": "作者甲:著 作者乙:著",
            "作者甲\n作者乙": "作者甲:著 作者乙:著", "某某人\nSome Body": "某某人(Some Body):著", "某某人\n(Some Body)": "某某人(Some Body):著",
            "Some Body, MD": "Some Body, MD:著", "某某（A/B、C）": "某某（A/B、C）:著", "作者甲  繪者：畫家": "作者甲:著 畫家:繪", "圖／畫家": "畫家:繪",
            "【審訂】某某社": "某某社:審訂", "某某/封面設計": "某某:著", "無": "", "": ""}.items():
            self.assertEqual(self.people(raw), want, raw)

    def test_dates(self):
        for raw, want in {46352.0: "2026-11", 20160106.0: "2016-01", 11511.0: "2026-11", 8904.0: "2000-04", "115.11.12": "2026-11", "102.01.23": "2013-01", "2024/5/1": "2024-05", "": "", "未定": "", 9999: ""}.items():
            self.assertEqual(b.date(raw), want, raw)

    def test_rows(self):
        got, _ = rows(("城邦", [HEAD, ["X", "測試小說", float(A), "", "某社", 46352.0, "書系不歸類", "某甲", "Original Title", "某乙;某丙", "某甲", "不能收的簡介", "奇幻、科幻", "普遍級"],
                                      ["X", "測試小說【新版】", float(A), "", "重複的不收", 46352.0, "", "", "", "", "", "", "", ""],
                                      ["X", "禮盒", 4717702302061.0, "", "某社", 46352.0, "", "", "", "", "", "", "", ""]]),
                      ("尖端漫畫", [SPP, [float(B), "Y", "測試輕小說(03)", "某甲 / 某丁", "輕小說", "浮文字", "尖端出版", 43720.0, "限制級"],
                                          [float(C), "Y", "測試漫畫(1)", "原作者 / 漫畫家", "漫畫", "SPP_青年館", "尖端出版", 43720.0, ""]]))
        self.assertEqual(list(got), [A, B, C])
        self.assertEqual(got[A][1:2] + got[A][3:], ["測試小說", "某社", "", "2026-11", "Original Title", "小說", "false"])
        self.assertEqual(json.loads(got[A][2]), [{"name": "某甲", "role": "著"}, {"name": "某乙", "role": "譯"}, {"name": "某丙", "role": "譯"}])
        self.assertEqual(json.loads(got[B][2]), [{"name": "某甲", "role": "著"}, {"name": "某丁", "role": "繪"}])
        self.assertEqual(got[B][4:], ["浮文字", "2019-09", "", "輕小說", "true"])
        self.assertEqual([c["role"] for c in json.loads(got[C][2])], ["著", "著"])
        self.assertEqual((got[C][4], got[C][7]), ("", "漫畫"))
        self.assertNotIn("不能收的簡介", str(got))

    def test_unknown_sheet_is_skipped(self):
        got, out = rows(("新的", [["甲", "乙"], ["1", "2"]]), ("空的", []))
        self.assertEqual(got, {}); self.assertIn("找不到", out)


if __name__ == "__main__":
    unittest.main()
