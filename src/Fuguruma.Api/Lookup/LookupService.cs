using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Lookup;

/// <summary>查詢順序：快取 → 國圖每月書訊 → 出版社目錄 → Google Books → Open Library。缺的欄位由後面的來源補上。
/// 國圖資料中屬於圖書館編目的書，以出版社目錄為主；目錄裡沒有的，以 Google Books 的書名和作者為主、國圖的出版社為主。</summary>
public sealed class LookupService(AppDb db, NclIndex ncl, PublisherCatalog catalog, GoogleBooks google, OpenLibrary open, ILogger<LookupService> log)
{
    private const int Format = 2;

    /// <summary>缺作者或出版社的只留一天，來源補上資料後才查得到。</summary>
    private static TimeSpan CacheFor(BookInfo info) => TimeSpan.FromDays(info.IsComplete ? 180 : 1);

    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        var cached = await db.LookupCaches.FirstOrDefaultAsync(x => x.Isbn == isbn, ct);
        if (cached is not null && JsonSerializer.Deserialize<BookInfo>(cached.Payload) is { Version: Format } known && cached.FetchedAt > DateTimeOffset.UtcNow - CacheFor(known)) return known;

        var allAnswered = true;
        async Task<BookInfo?> Try(string name, Func<Task<BookInfo?>> find)
        {
            try { return await find(); }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                allAnswered = false;
                log.LogWarning(e, "{Source} 查詢 {Isbn} 失敗", name, isbn);
                return null;
            }
        }

        var info = await Try("國圖", () => ncl.FindAsync(isbn, ct));
        var p = await Try("出版社目錄", () => catalog.FindAsync(isbn, ct));
        info = info is null or { FromCatalog: true } ? p?.FillFrom(info) ?? info : info.FillFrom(p);
        var g = await Try("Google Books", () => google.FindAsync(isbn, ct));
        info = info switch
        {
            null => g,
            { FromCatalog: true } when g is not null => g.FillFrom(info) with { Publisher = info.Publisher != "" ? info.Publisher : g.Publisher },
            _ => info.FillFrom(g),
        };
        if (info is null or { CoverUrl: null } or { IsComplete: false })
        {
            var o = await Try("Open Library", () => open.FindAsync(isbn, ct));
            info = info?.FillFrom(o) ?? o;
        }
        // 書名推出來的比圖書館的集叢準，放前面
        info = info is null ? null : info with { Series = [.. SeriesText.FromTitle(info.Title).Concat(info.Series).DistinctBy(s => s.Name)], Version = Format };
        if (info is null || !allAnswered) return info;   // 查不到或有來源出錯就不快取，下次再試

        if (cached is null) db.LookupCaches.Add(cached = new LookupCache { Isbn = isbn, Payload = "" });
        cached.Payload = JsonSerializer.Serialize(info);
        cached.FetchedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return info;
    }
}
