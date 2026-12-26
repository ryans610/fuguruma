using System.Globalization;
using System.Text.RegularExpressions;

namespace Fuguruma.Core;

public sealed record SeriesHint(string Name, decimal? No);

/// <summary>猜測系列和集數。只當成建議，由使用者決定要不要填。</summary>
public static partial class SeriesText
{
    // 「放學後堤防日誌 (第13冊)」「小羊駝 (卷2)」「無職轉生 (25)(小說)」。最多三位數，才不會把年份當成集數
    [GeneratedRegex(@"^(?<n>.+?)\s*[(（](?:第|卷)?\s*(?<v>\d{1,3}(?:\.\d+)?)\s*[冊集卷]?[)）](?:[(（][^()（）]*[)）])?$")]
    private static partial Regex Bracketed();

    // 「少女終末旅行. 3」
    [GeneratedRegex(@"^(?<n>.+?)\.\s(?<v>\d{1,3})$")]
    private static partial Regex Dotted();

    // 「樂活 ; 8」的分號前面有空白，項目之間的「; 」沒有
    [GeneratedRegex(@"(?<!\s);\s*")]
    private static partial Regex Between();

    [GeneratedRegex(@"^\[?第?(?<v>\d{1,5}(?:\.\d+)?)[冊集卷號種輯]?\]?\.?$")]
    private static partial Regex Volume();

    public static IEnumerable<SeriesHint> FromTitle(string title)
    {
        var m = Bracketed().Match(title);
        if (!m.Success) m = Dotted().Match(title);
        if (!m.Success) yield break;
        // 「中文書名= 原文書名」只留中文
        var name = m.Groups["n"].Value.Split("= ")[0].Trim(' ', '.', '=');
        if (name != "") yield return new SeriesHint(name, Number(m));
    }

    /// <summary>圖書館的集叢欄，例如「浮文字; 藍海系列 ; E244」。多半是出版社的書系，不一定是作品的系列。</summary>
    public static IEnumerable<SeriesHint> FromCatalog(string? text)
    {
        foreach (var item in Between().Split(text ?? ""))
        {
            var parts = item.Split(" ;", 2, StringSplitOptions.TrimEntries);
            var name = parts[0].Split(" = ")[0].Trim(' ', '.');
            if (name == "" || Volume().IsMatch(name)) continue;
            yield return new SeriesHint(name, parts.Length > 1 && Volume().Match(parts[1]) is { Success: true } m ? Number(m) : null);
        }
    }

    private static decimal Number(Match m) => decimal.Parse(m.Groups["v"].Value, CultureInfo.InvariantCulture);
}
