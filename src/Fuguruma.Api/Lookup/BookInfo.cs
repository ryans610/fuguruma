using Fuguruma.Core;

namespace Fuguruma.Api.Lookup;

/// <summary>一筆查到的書目。空字串代表該來源沒有提供。</summary>
public sealed record BookInfo(string Title, IReadOnlyList<Credit> Authors, string Publisher, string PubDate, string? CoverUrl, string Source)
{
    /// <summary>以自己為主，缺的欄位用另一個來源補上。</summary>
    public BookInfo FillFrom(BookInfo? other) => other is null ? this : this with
    {
        Authors = Authors.Count > 0 ? Authors : other.Authors,
        Publisher = Publisher != "" ? Publisher : other.Publisher,
        PubDate = PubDate != "" ? PubDate : other.PubDate,
        CoverUrl = CoverUrl ?? other.CoverUrl,
        Source = $"{Source}、{other.Source}",
    };
}
