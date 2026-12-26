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

    /// <summary>以自己為主，缺的欄位用另一個來源補上。</summary>
    public BookInfo FillFrom(BookInfo? other) => other is null ? this : this with
    {
        Authors = Authors.Count > 0 ? Authors : other.Authors,
        Publisher = Publisher != "" ? Publisher : other.Publisher,
        PubDate = PubDate != "" ? PubDate : other.PubDate,
        CoverUrl = CoverUrl ?? other.CoverUrl,
        Series = Series.Count > 0 ? Series : other.Series,
        Source = $"{Source}、{other.Source}",
    };
}
