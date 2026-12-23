using System.Text.Json;
using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Lookup;

/// <summary>查詢順序：快取 → 國圖 → Google Books → Open Library。缺的欄位由後面的來源補上。</summary>
public sealed class LookupService(AppDb db, NclIndex ncl, GoogleBooks google, OpenLibrary open, ILogger<LookupService> log)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromDays(180);

    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        var cached = await db.LookupCaches.FirstOrDefaultAsync(x => x.Isbn == isbn, ct);
        if (cached is not null && cached.FetchedAt > DateTimeOffset.UtcNow - CacheFor)
            return JsonSerializer.Deserialize<BookInfo>(cached.Payload);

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
        var g = await Try("Google Books", () => google.FindAsync(isbn, ct));
        info = info?.FillFrom(g) ?? g;
        if (info is null || info.CoverUrl is null)
        {
            var o = await Try("Open Library", () => open.FindAsync(isbn, ct));
            info = info?.FillFrom(o) ?? o;
        }
        if (info is null || !allAnswered) return info;   // 查不到或有來源出錯就不快取，下次再試

        if (cached is null) db.LookupCaches.Add(cached = new LookupCache { Isbn = isbn, Payload = "" });
        cached.Payload = JsonSerializer.Serialize(info);
        cached.FetchedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return info;
    }
}
