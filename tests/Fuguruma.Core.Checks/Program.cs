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
Check("名字結尾是文", A("陳志文"), "陳志文:著");
Check("名字結尾是文加職責", A("陳志文著"), "陳志文:著");
Check("西文姓名", A("Carle, Eric"), "Carle, Eric:著");
Check("空字串", A(""), "");

Console.WriteLine(failed == 0 ? "全部通過" : $"{failed} 項失敗");
return failed == 0 ? 0 : 1;
