using Fuguruma.Core;

// 不依賴測試框架，CI 直接 dotnet run；有任何一項失敗就回傳 1。
var failed = 0;
void Check(string what, object? actual, object? expected)
{
    if (Equals(actual, expected)) return;
    failed++;
    Console.Error.WriteLine($"FAIL {what}: 得到 {actual}，預期 {expected}");
}
object? N(string? s) => Isbn.TryNormalize(s, out var v) ? v : null;
string S(IEnumerable<SeriesHint> hints) => string.Join("|", hints.Select(h => $"{h.Name}:{h.No}"));
string A(string? s) => string.Join("|", AuthorText.Parse(s).Select(c => $"{c.Name}:{c.Role}"));

Check("13 碼", N("978-0-306-40615-7"), 9780306406157L);
Check("10 碼轉 13 碼", N("0-306-40615-2"), 9780306406157L);
Check("10 碼尾碼 X", N("080442957X"), 9780804429573L);
Check("979 開頭", N("9791090636071"), 9791090636071L);
Check("檢查碼錯", N("9780306406158"), null);
Check("非書籍條碼", N("4710088412345"), null);
Check("X 位置錯", N("0X0442957X"), null);
Check("太長", N("97803064061570"), null);
Check("空值", N(null), null);

Check("著與譯", A("村上春樹著 ; 賴明珠譯"), "村上春樹:著|賴明珠:譯");
Check("多位作者", A("王小明, 李大華、陳美麗編著"), "王小明:編著|李大華:編著|陳美麗:編著");
Check("繪本", A("林良文 ; 鄭明進圖"), "林良:文|鄭明進:圖");
Check("審訂", A("王小明著 ; 李大華, 陳美麗審訂 ; 林靜審定"), "王小明:著|李大華:審訂|陳美麗:審訂|林靜:審訂");
Check("名字結尾是文", A("陳志文"), "陳志文:著");
Check("名字結尾是文加職責", A("陳志文著"), "陳志文:著");
Check("西文姓名", A("Carle, Eric"), "Carle, Eric:著");
Check("空字串", A(""), "");
Check("原作與漫畫", A("琴子原作; カモ漫畫; 湯伊蘋譯"), "琴子:著|カモ:繪|湯伊蘋:譯");
Check("只有漫畫家", A("阮光民漫畫"), "阮光民:著");
Check("一個字的譯名", A("夏原サイケ作; 困譯"), "夏原サイケ:著|困:譯");
Check("名字只有兩個字", A("張譯; 王繪"), "張譯:著|王:繪");
Check("譯注", A("康德(Immanuel Kant)著; 李秋零譯注"), "康德(Immanuel Kant):著|李秋零:譯");
Check("插圖、總編輯", A("甲甲文; 乙乙插圖; 丙丙總編輯"), "甲甲:文|乙乙:繪|丙丙:主編");
string M(string a, string b) => string.Join("|", AuthorText.Merge(AuthorText.Parse(a), AuthorText.Parse(b)).Select(c => $"{c.Name}:{c.Role}"));
Check("補上譯者", M("布蘭登．山德森(Brandon Sanderson)著", "布蘭登.山德森著; 陳岳辰譯"), "布蘭登．山德森(Brandon Sanderson):著|陳岳辰:譯");
Check("不分職責的來源", M("甲甲著; 乙乙著", "甲甲著; 乙乙譯"), "甲甲:著|乙乙:譯");
Check("已經有譯者就不補", M("甲甲著; 乙乙譯", "甲甲著; 丙丙譯"), "甲甲:著|乙乙:譯");
Check("另一個來源的作者不補", M("甲甲著", "丙丙著"), "甲甲:著");
Check("唯一的作者不會變成譯者", M("甲甲著", "甲甲譯"), "甲甲:著");
Check("自己沒有作者", M("", "甲甲著; 乙乙譯"), "甲甲:著|乙乙:譯");

Check("書名的冊次", S(SeriesText.FromTitle("放學後堤防日誌 (第13冊)")), "放學後堤防日誌:13");
Check("書名的卷次", S(SeriesText.FromTitle("小羊駝 (卷2)")), "小羊駝:2");
Check("書名的集數加註記", S(SeriesText.FromTitle("無職轉生～到了異世界～ (25)(小說)")), "無職轉生～到了異世界～:25");
Check("書名的原文不算", S(SeriesText.FromTitle("聖女= 聖女であること (第2冊)")), "聖女:2");
Check("書名結尾的數字", S(SeriesText.FromTitle("少女終末旅行. 3")), "少女終末旅行:3");
Check("年份不是集數", S(SeriesText.FromTitle("實用技巧 (2024)")), "");
Check("沒有集數", S(SeriesText.FromTitle("安達與島村99.9")), "");
Check("集叢", S(SeriesText.FromCatalog("浮文字; 藍海系列 ; E244; 樂活 ; 8.")), "浮文字:|藍海系列:|樂活:8");
Check("集叢的副名稱", S(SeriesText.FromCatalog("貓戰士八部曲. 無星氏族 ; 3.")), "貓戰士八部曲. 無星氏族:3");
Check("集叢的原文", S(SeriesText.FromCatalog("青文文庫 = CW novel")), "青文文庫:");
Check("沒有集叢", S(SeriesText.FromCatalog("")), "");

// 左邊是國圖或別的來源的寫法，右邊是藏書裡的
bool Same(string a, string b) => TitleText.Parse(a).IsSameBook(TitleText.Parse(b)) && TitleText.Parse(b).IsSameBook(TitleText.Parse(a));
foreach (var (a, b) in new[]
{
    ("龍使 (第7冊)", "龍使(7)"), ("龍使. 7", "龍使(07)"), ("冒險的廚師!?. 7", "冒險的廚師!? (7)(小說)"), ("(好消息)不起眼的鄰居。 (第2冊)", "【好消息】不起眼的鄰居。 (2)(小說)"),
    ("到異世界: 就拿出真本事 (第20冊)", "到異世界～就拿出真本事～ (20)(小說)"), ("流浪廚師. 5", "流浪廚師(5)：炸物×海洋"), ("祕密結社 (下冊)", "秘密結社(下)"), ("聖女= 聖女であること (第2冊)", "聖女 (2)"),
    ("山徑筆記: 在雲裡走路", "山徑筆記"), ("山徑筆記", "山徑筆記【暢銷增訂版】"), ("在秋天那日(全)", "在秋天那日"), ("魔法革命. 8", "輕小說 魔法革命(08)"), ("噩夢島 2", "噩夢島 (2)"), ("龍使 (第12冊)", "龍使（１２）（小說）"), ("New game!. 13", "ＮＥＷ　ＧＡＭＥ！ (13)"), ("史萊姆 (第8.5冊)", "史萊姆 (8.5)(小說)"),
}) Check($"同一本：{a}／{b}", Same(a, b), true);
foreach (var (a, b) in new[]
{
    ("龍使 (第7冊)", "龍使(8)"), ("龍使 (第7冊)", "龍使"), ("星海 (上)", "星海 (下)"), ("龍使 (7)(漫畫)", "龍使 (7)(小說)"), ("山徑筆記: 在雲裡走路", "山徑筆記：在海邊"), ("山徑筆記", "山徑筆記外傳"), ("史萊姆 (8)", "史萊姆 (8.5)"), ("!?", "……"), ("7", "8"),
}) Check($"不同本：{a}／{b}", Same(a, b), false);
Check("不看集數", TitleText.Parse("龍使. 7").IsSameSeries(TitleText.Parse("龍使")), true);
Check("不看集數但書名不同", TitleText.Parse("龍使外傳. 7").IsSameSeries(TitleText.Parse("龍使")), false);
Check("另外填的集數", TitleText.Parse("龍使").WithVolume(7m).IsSameBook(TitleText.Parse("龍使. 7")), true);

Console.WriteLine(failed == 0 ? "全部通過" : $"{failed} 項失敗");
return failed == 0 ? 0 : 1;
