using System.Text.RegularExpressions;

namespace Fuguruma.Core;

public sealed record Credit(string Name, string Role);

/// <summary>拆解國圖的作者欄，例如「村上春樹著 ; 賴明珠譯」。只是預填，使用者可以在確認畫面修改。</summary>
public static partial class AuthorText
{
    [GeneratedRegex(@"^(?<n>.{2,}?)(?<r>編著|主編|合著|原著|編譯|翻譯|繪圖|插畫|攝影|審訂|審定|文\s*[.．·、]?\s*圖|著|作|譯|繪|編|撰)$")]
    private static partial Regex RolePattern();

    [GeneratedRegex(@"^(?<n>.{2,})(?<r>文|圖)$")]
    private static partial Regex PictureBookPattern();

    [GeneratedRegex(@"[\u3040-\u30ff\u3400-\u9fff]")]
    private static partial Regex Cjk();

    public static IReadOnlyList<Credit> Parse(string? text)
    {
        var segments = (text ?? "").Split([';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // 「文」「圖」也可能是名字的最後一個字，所以只有兩者同時出現時才當成職責
        var pictureBook = segments.Length > 1 && segments.Any(s => s.EndsWith('文')) && segments.Any(s => s.EndsWith('圖') || s.EndsWith('繪'));

        var result = new List<Credit>();
        foreach (var segment in segments)
        {
            var (names, role) = (segment, "著");
            var m = RolePattern().Match(segment);
            if (!m.Success && pictureBook) m = PictureBookPattern().Match(segment);
            if (m.Success)
            {
                names = m.Groups["n"].Value;
                role = m.Groups["r"].Value switch { "作" or "著" or "撰" or "合著" or "原著" => "著", "審定" => "審訂", var r => r };
            }
            // 西文姓名的逗號是「姓, 名」，不能拆
            var separators = Cjk().IsMatch(names) ? new[] { '、', ',', '，' } : ['、'];
            foreach (var name in names.Split(separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (!result.Any(c => c.Name == name && c.Role == role)) result.Add(new Credit(name, role));
        }
        return result;
    }
}
