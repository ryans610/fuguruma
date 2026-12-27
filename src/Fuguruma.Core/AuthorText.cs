using System.Text.RegularExpressions;

namespace Fuguruma.Core;

public sealed record Credit(string Name, string Role);

/// <summary>拆解國圖的作者欄，例如「村上春樹著 ; 賴明珠譯」。只是預填，使用者可以在確認畫面修改。</summary>
public static partial class AuthorText
{
    /// <summary>國圖的寫法 → 我們用的職責。「漫畫」另外處理。</summary>
    private static readonly Dictionary<string, string> Roles = new()
    {
        ["著"] = "著", ["作"] = "著", ["撰"] = "著", ["合著"] = "著", ["原著"] = "著", ["原作"] = "著", ["原案"] = "著", ["撰文"] = "著", ["[作]"] = "著", ["講述"] = "著", ["口述"] = "著",
        ["譯"] = "譯", ["翻譯"] = "譯", ["譯者"] = "譯", ["譯注"] = "譯", ["譯註"] = "譯", ["譯寫"] = "譯", ["編譯"] = "編譯",
        ["繪"] = "繪", ["繪圖"] = "繪", ["插畫"] = "繪", ["插圖"] = "繪", ["作畫"] = "繪", ["漫畫"] = "漫畫",
        ["編"] = "編", ["編輯"] = "編", ["編寫"] = "編", ["執行編輯"] = "編", ["編著"] = "編著", ["主編"] = "主編", ["總編輯"] = "主編",
        ["攝影"] = "攝影", ["審訂"] = "審訂", ["審定"] = "審訂", ["監修"] = "審訂", ["朗讀"] = "朗讀",
    };

    [GeneratedRegex(@"^(?<n>.+?)(?<r>執行編輯|總編輯|編著|主編|編譯|編輯|編寫|合著|原著|原作|原案|撰文|\[作\]|講述|口述|翻譯|譯者|譯注|譯註|譯寫|繪圖|插畫|插圖|作畫|漫畫|攝影|審訂|審定|監修|朗讀|文\s*[.．·、]?\s*圖|圖\s*[.．·、]\s*文|著|作|譯|繪|編|撰)$")]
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
            // 只有一個字的譯名（「困譯」「H譯」）不會排在第一個。第一個只有兩個字的多半就是名字
            if (m.Success && m.Groups["n"].Length < 2 && (segment == segments[0] || Roles.ContainsKey(segment))) m = Match.Empty;
            if (!m.Success && pictureBook) m = PictureBookPattern().Match(segment);
            if (m.Success)
            {
                names = m.Groups["n"].Value;
                role = Roles.GetValueOrDefault(m.Groups["r"].Value, m.Groups["r"].Value);
            }
            // 西文姓名的逗號是「姓, 名」，不能拆
            var separators = Cjk().IsMatch(names) ? new[] { '、', ',', '，' } : ['、'];
            foreach (var name in names.Split(separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (!result.Any(c => c.Name == name && c.Role == role)) result.Add(new Credit(name, role));
        }
        // 有原作時，漫畫家算繪者；沒有的話，漫畫家就是作者
        var drawn = result.Any(c => c.Role == "著") ? "繪" : "著";
        return [.. result.Select(c => c.Role == "漫畫" ? c with { Role = drawn } : c).Distinct()];
    }

    /// <summary>以 main 為主，用另一個來源補上譯者、繪者等職責。有的來源不分職責，全部當成作者。</summary>
    public static IReadOnlyList<Credit> Merge(IReadOnlyList<Credit> main, IReadOnlyList<Credit> other)
    {
        if (main.Count == 0) return other;
        var known = other.Where(o => o.Role != "著").ToList();
        // 另一個來源說這個人只是譯者，而且作者是別人，就改成譯者
        var result = main.Select(c => c.Role == "著" && main.Count > 1 && !other.Any(o => o.Role == "著" && Same(o, c)) && known.Find(o => Same(o, c)) is { } o ? c with { Role = o.Role } : c).ToList();
        var have = result.Select(c => c.Role).ToHashSet();
        result.AddRange(known.Where(o => !have.Contains(o.Role) && !result.Any(c => Same(c, o))));
        return result;
    }

    [GeneratedRegex(@"[(（].*?[)）]|[^\p{L}\p{N}]")]
    private static partial Regex NotName();

    private static bool Same(Credit a, Credit b) => string.Equals(NotName().Replace(a.Name, ""), NotName().Replace(b.Name, ""), StringComparison.OrdinalIgnoreCase);
}
