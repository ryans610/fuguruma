using System.Text.Json.Serialization;
using Fuguruma.Core;

namespace Fuguruma.Api.Lookup;

/// <summary>一筆查到的書目。空字串代表該來源沒有提供。</summary>
public sealed record BookInfo(string Title, IReadOnlyList<Credit> Authors, string Publisher, string PubDate, string? CoverUrl, string Source)
{
    /// <summary>作者和出版社都有。封面很多書本來就沒有，不算。</summary>
    [JsonIgnore]
    public bool IsComplete => Authors.Count > 0 && Publisher != "";

    /// <summary>可能的系列，由使用者選擇要不要填</summary>
    public IReadOnlyList<SeriesHint> Series { get; init; } = [];

    /// <summary>圖書館編目的資料：出版社可靠，但書名常缺集數，外國作者也常缺</summary>
    [JsonIgnore]
    public bool FromCatalog { get; init; }

    /// <summary>原文書名，拿來當書名的別名</summary>
    public string OriginalTitle { get; init; } = "";

    /// <summary>漫畫、輕小說或小說，拿來建議標籤。其他類別是空字串</summary>
    public string Category { get; init; } = "";

    /// <summary>限制級。不知道和普遍級都是 false</summary>
    public bool Restricted { get; init; }

    /// <summary>特別的裝訂，例如「平裝首刷限定版」。一般的平裝和精裝是空字串</summary>
    public string Binding { get; init; } = "";

    public bool Ebook { get; init; }

    /// <summary>快取的格式。欄位或合併規則改了就加一，舊的快取會重新查</summary>
    public int Version { get; init; }

    /// <summary>以自己為主，缺的欄位用另一個來源補上。</summary>
    public BookInfo FillFrom(BookInfo? other) => other is null ? this : this with
    {
        Authors = AuthorText.Merge(Authors, other.Authors),
        Publisher = Publisher != "" ? Publisher : other.Publisher,
        PubDate = PubDate != "" ? PubDate : other.PubDate,
        CoverUrl = CoverUrl ?? other.CoverUrl,
        Series = Series.Count > 0 ? Series : other.Series,
        OriginalTitle = OriginalTitle != "" ? OriginalTitle : other.OriginalTitle,
        // 國圖只分到小說，出版社會分出輕小說
        Category = Category == "" || other.Category == "輕小說" ? other.Category : Category,
        Restricted = Restricted || other.Restricted,
        Binding = Binding != "" ? Binding : other.Binding,
        Ebook = Ebook || other.Ebook,
        Source = $"{Source}、{other.Source}",
    };
}
