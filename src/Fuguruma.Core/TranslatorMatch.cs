using System.Globalization;
using System.Text.RegularExpressions;

namespace Fuguruma.Core;

/// <summary>缺譯者的書。People 是作者和繪者</summary>
public sealed record NeedsTranslator(Guid Id, Guid WorkId, long? Isbn, string Title, Guid? SeriesId, string? Series, decimal? SeriesNo, string Publisher, IReadOnlyList<string> People);
/// <summary>知道譯者的書。Medium 是「小說」「漫畫」，不知道就是空字串。自己的書才有 WorkId 和 SeriesId</summary>
public sealed record KnownTranslator(string Title, string Publisher, IReadOnlyList<Credit> Authors, string Medium, string Source, long? Isbn = null, decimal? No = null, Guid? WorkId = null, Guid? SeriesId = null);
/// <summary>Kind：isbn 是同一個 ISBN；title 是書名和集數相同；guess 是同一部作品的其他集</summary>
public sealed record TranslatorFound(NeedsTranslator Book, KnownTranslator From, string Kind);

/// <summary>替缺譯者的書找譯者。只當成建議，由使用者決定要不要採用。</summary>
public static partial class TranslatorMatch
{
    private sealed record Row(KnownTranslator Known, TitleText Title, HashSet<string> People, HashSet<string> Artists);

    /// <summary>這本書值不值得比對。書目有好幾萬筆，先用書名開頭和 ISBN 篩過，才不用全部拆解</summary>
    public static Func<string, long?, bool> Filter(IReadOnlyList<NeedsTranslator> books)
    {
        var starts = books.SelectMany(b => new[] { TitleText.Parse(b.Title).Name, TitleText.Parse(b.Series ?? "").Name }).Where(n => n != "").Select(n => n[0]).ToHashSet();
        var isbns = books.Select(b => b.Isbn).OfType<long>().ToHashSet();
        return (title, isbn) => TitleText.MayStartWith(title, starts) || (isbn is { } i && isbns.Contains(i));
    }

    public static List<TranslatorFound> Find(IReadOnlyList<NeedsTranslator> books, IEnumerable<KnownTranslator> known)
    {
        // 書名可能帶著副標題，所以也用系列名稱找
        var wanted = books.Select(b =>
        {
            var title = TitleText.Parse(b.Title).WithVolume(b.SeriesNo);
            return (Book: b, Title: title, Series: b.Series is null ? null : TitleText.Parse(b.Series) with { Volume = title.Volume, Medium = title.Medium });
        }).ToList();

        var byIsbn = new Dictionary<long, KnownTranslator>();
        var bySeries = new Dictionary<Guid, List<Row>>();
        var byName = new Dictionary<string, List<Row>>();
        void Learn(KnownTranslator k)
        {
            var t = TitleText.Parse(k.Title).WithVolume(k.No);
            var row = new Row(k, t with { Medium = k.Medium != "" ? k.Medium : t.Medium }, [.. k.Authors.Where(a => a.Role != "譯").Select(a => Key(a.Name))], [.. k.Authors.Where(a => a.Role == "繪").Select(a => Key(a.Name))]);
            if (k.SeriesId is { } s) Add(bySeries, s, row);
            Add(byName, t.Name, row);
        }
        foreach (var k in known)
        {
            if (k.Isbn is { } i) byIsbn.TryAdd(i, k);
            Learn(k);
        }

        var result = new List<TranslatorFound>();
        // ISBN 對到的書也能當作同系列其他集的依據，而且作者的寫法和自己的書一致
        foreach (var (b, _, _) in wanted)
            if (b.Isbn is { } i && byIsbn.TryGetValue(i, out var same))
            {
                result.Add(new(b, same, "isbn"));
                Learn(same with { Title = b.Title, No = b.SeriesNo, Publisher = b.Publisher, WorkId = b.WorkId, SeriesId = b.SeriesId, Authors = [.. b.People.Select(p => new Credit(p, "著")), .. same.Authors.Where(a => a.Role == "譯")] });
            }
        foreach (var (b, title, series) in wanted)
        {
            if (b.Isbn is { } i && byIsbn.ContainsKey(i)) continue;

            var people = b.People.Select(Key).ToHashSet();
            var titles = new[] { title, series }.OfType<TitleText>().ToList();
            var named = titles.SelectMany(t => (byName.GetValueOrDefault(t.Name) ?? []).Where(r => (t with { Medium = "" }).IsSameSeries(r.Title with { Medium = "" })))
                .Where(r => SamePublisher(b.Publisher, r.Known.Publisher)).Distinct().ToList();

            // 小說改編的漫畫常常和小說同名，譯者卻不同。書名沒寫是哪一種時，看有沒有那位漫畫家
            var artists = named.Where(r => r.Known.WorkId is null && r.Title.Medium == "漫畫").SelectMany(r => r.Artists).ToHashSet();
            string MediumFor(string written, HashSet<string> who) => written != "" ? written : artists.Count == 0 || who.Count == 0 ? "" : who.Overlaps(artists) ? "漫畫" : "小說";
            var medium = MediumFor(title.Medium, people);
            bool Fits(Row r)
            {
                var theirs = MediumFor(r.Title.Medium, r.People);
                if (medium != "" && theirs != "" && medium != theirs) return false;
                if (theirs == "漫畫" && r.Artists.Count > 0) return people.Count == 0 || people.Overlaps(r.Artists);
                // 漫畫有兩個人以上，對方卻只有一個：多半是原作小說
                return SamePeople(people, r.People) && !(medium == "漫畫" && theirs == "" && people.Count > 1 && r.People.Count == 1);
            }

            var volume = Number(title.Volume);
            var best = named.Concat(b.SeriesId is { } s ? bySeries.GetValueOrDefault(s) ?? [] : []).Distinct().Where(Fits)
                .Select(r => (r.Known, Edition: r.Known.WorkId == b.WorkId, Mine: r.Known.WorkId is not null, No: Number(r.Title.Volume),
                    Book: titles.Any(t => t.IsSameBook(r.Title) && (t.Subtitle == "" || r.Title.Subtitle == "" || t.Subtitle == r.Title.Subtitle))))
                .OrderByDescending(x => x.Edition).ThenByDescending(x => x.Book).ThenByDescending(x => x.Mine)
                // 不超過這一集的最後一集；都比較後面就用最前面的
                .ThenBy(x => volume is null || x.No <= volume ? 0 : x.No > volume ? 1 : 2).ThenBy(x => x.No > volume ? x.No : -x.No ?? 0)
                .FirstOrDefault();
            if (best.Known is not null) result.Add(new(b, best.Known, best.Edition || best.Book ? "title" : "guess"));
        }
        return result;

        static void Add<K>(Dictionary<K, List<Row>> d, K key, Row r) where K : notnull
        {
            if (!d.TryGetValue(key, out var list)) d[key] = list = [];
            list.Add(r);
        }
        static decimal? Number(string v) => decimal.TryParse(v, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    /// <summary>國圖的作者欄寫著原作或漫畫家，就是改編的漫畫</summary>
    public static string MediumOf(string category, string author) =>
        category == "漫畫" || author.Contains("原作") || author.Contains("漫畫") || author.Contains("作畫") ? "漫畫" : category is "小說" or "輕小說" ? "小說" : "";

    /// <summary>兩邊都有兩個人以上時，要有兩個人相同。只有原作者相同的可能是小說和漫畫</summary>
    private static bool SamePeople(HashSet<string> a, HashSet<string> b) => a.Count(b.Contains) >= Math.Min(2, Math.Min(a.Count, b.Count));

    private static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    [GeneratedRegex(@"股份|有限|分公司|公司|出版社|出版|文化|事業|國際|圖書|書店|集團|\W")]
    private static partial Regex CompanyWords();

    /// <summary>「尖端出版」和「城邦文化事業股份有限公司尖端出版」是同一家。有一邊沒寫就當成相同</summary>
    public static bool SamePublisher(string a, string b)
    {
        var (x, y) = (Name(a), Name(b));
        return x.Contains(y) || y.Contains(x);
        static string Name(string s) => CompanyWords().Replace(s.Replace('臺', '台'), "");
    }
}
