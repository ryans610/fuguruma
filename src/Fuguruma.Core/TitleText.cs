using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Fuguruma.Core;

/// <summary>比對不同來源的書名是不是同一本，例如「龍使 (第7冊)」和「龍使(7)(小說)」。只用來提醒，不會自動合併。</summary>
public sealed partial record TitleText(string Name, string Subtitle, string Volume, string Medium)
{
    // 「(第13冊)」「(卷2)」「(8.5)」「(上)」，可以在書名中間
    [GeneratedRegex(@"\(\s*(?:第|卷|vol\.?)?\s*(?<v>\d{1,3}(?:\.\d+)?|[上中下])\s*[冊集卷部]?\s*\)|第\s*(?<v>\d{1,3})\s*[冊集卷]")]
    private static partial Regex Bracketed();

    // 「. 3」「 6」「血脈2」，後面只能是副標題、原文書名、括號或結尾
    [GeneratedRegex(@"(?<=\D)[.\s]*(?<![\d.])(?<v>\d{1,3}(?:\.\d+)?)(?=\s*(?:[:=(]|$))|\.\s*(?<v>[上中下])(?=\s*(?:[:=(]|$))")]
    private static partial Regex Trailing();

    [GeneratedRegex(@"\(\s*(?<m>小說|漫畫)\s*\)|^輕(?<m>小說)\s")]
    private static partial Regex MediumMark();

    [GeneratedRegex(@"[(\[【〔](?:[^()\[\]【】〔〕]*(?:版|刷|電子書|平裝|精裝|裝幀|紀念|典藏|書衣)[^()\[\]【】〔〕]*|\s*全\s*)[)\]】〕]")]
    private static partial Regex EditionMark();

    public static TitleText Parse(string title)
    {
        var s = HalfWidth(title).ToLowerInvariant();
        s = EditionMark().Replace(s, " ");
        var medium = MediumMark().Match(s).Groups["m"].Value;
        s = MediumMark().Replace(s, " ").Trim();
        var volume = Bracketed().Match(s);
        if (!volume.Success) volume = Trailing().Match(s);
        if (volume.Success && Key(s.Remove(volume.Index, volume.Length)) != "") s = s.Remove(volume.Index, volume.Length).Insert(volume.Index, " ");
        else volume = Match.Empty;
        var parts = s.Split(':', 2);
        return new(Key(parts[0]), parts.Length > 1 ? Key(parts[1]) : "", Number(volume.Groups["v"].Value), medium);
    }

    /// <summary>先粗略看書名開頭，不用整個拆解。開頭是括號（「【電子書】…」）或「輕小說」時看不出來，一律當成可能</summary>
    public static bool MayStartWith(string title, IReadOnlySet<char> starts)
    {
        var s = HalfWidth(title.Length > 3 ? title[..3] : title).ToLowerInvariant();
        return s == "" || !char.IsLetterOrDigit(s[0]) || s == "輕小說" || starts.Contains(Same(s[0]));
    }

    /// <summary>另外填了集數的書，書名裡可能沒有寫</summary>
    public TitleText WithVolume(decimal? no) => Volume == "" && no is { } n ? this with { Volume = Number(n.ToString(CultureInfo.InvariantCulture)) } : this;

    public bool IsSameBook(TitleText other)
    {
        if (Name == "" || other.Name == "" || Volume != other.Volume || (Medium != "" && other.Medium != "" && Medium != other.Medium)) return false;
        // 有的來源把副標題接在書名後面，沒有用冒號隔開
        var (mine, theirs) = (Name + Subtitle, other.Name + other.Subtitle);
        if (mine == theirs || Name == theirs || mine == other.Name) return true;
        return Name == other.Name && (Volume != "" || Subtitle == "" || other.Subtitle == "");
    }

    /// <summary>不看集數。用在查到的書名沒有寫集數的時候</summary>
    public bool IsSameSeries(TitleText other) => (this with { Volume = "" }).IsSameBook(other with { Volume = "" });

    // 專案設定了 InvariantGlobalization，string.Normalize 不會做任何事
    private static string HalfWidth(string s) => string.Concat(s.Select(c => c is >= '\uff01' and <= '\uff5e' ? (char)(c - 0xfee0) : c == '\u3000' ? ' ' : c));

    /// <summary>只留文字和數字。「中文書名= 原文書名」只留前面</summary>
    private static string Key(string s)
    {
        var key = new StringBuilder();
        foreach (var c in s.Split('=')[0]) if (char.IsLetterOrDigit(c)) key.Append(Same(c));
        return key.ToString();
    }

    private static char Same(char c) => c switch { '祕' => '秘', '臺' => '台', '裏' => '裡', _ => c };

    private static string Number(string v) => decimal.TryParse(v, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n.ToString("0.###", CultureInfo.InvariantCulture) : v;
}
