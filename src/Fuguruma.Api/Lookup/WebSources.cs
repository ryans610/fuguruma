using System.Text.Json;
using Fuguruma.Core;

namespace Fuguruma.Api.Lookup;

public sealed class GoogleBooks(HttpClient http, IConfiguration cfg)
{
    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        // 沒有自己的金鑰會用到全球共用額度，幾乎一定被擋，所以直接跳過
        if (cfg["GoogleBooks:ApiKey"] is not { Length: > 0 } key) return null;
        using var res = await http.GetAsync($"https://www.googleapis.com/books/v1/volumes?q=isbn:{isbn}&country=TW&key={Uri.EscapeDataString(key)}", ct);
        res.EnsureSuccessStatusCode();
        return Parse(await res.Content.ReadAsStringAsync(ct), isbn);
    }

    public static BookInfo? Parse(string json, long isbn)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return null;
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("volumeInfo", out var v)) continue;
            // Google 偶爾會回傳不相干的書，所以要核對 ISBN
            var match = v.TryGetProperty("industryIdentifiers", out var ids) && ids.EnumerateArray()
                .Any(i => i.TryGetProperty("identifier", out var x) && Isbn.TryNormalize(x.GetString(), out var n) && n == isbn);
            if (!match || Json.Str(v, "title") is not { Length: > 0 } title) continue;
            if (Json.Str(v, "subtitle") is { Length: > 0 } sub) title += "：" + sub;
            var authors = v.TryGetProperty("authors", out var a) ? a.EnumerateArray().Select(x => new Credit(x.GetString()!, "著")).ToList() : [];
            var cover = v.TryGetProperty("imageLinks", out var img) ? Json.Str(img, "thumbnail").Replace("http://", "https://") : "";
            return new BookInfo(title, authors, Json.Str(v, "publisher"), Json.Str(v, "publishedDate"), cover == "" ? null : cover, "Google Books");
        }
        return null;
    }
}

public sealed class OpenLibrary(HttpClient http)
{
    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        using var res = await http.GetAsync($"https://openlibrary.org/api/books?bibkeys=ISBN:{isbn}&format=json&jscmd=data", ct);
        res.EnsureSuccessStatusCode();
        return Parse(await res.Content.ReadAsStringAsync(ct), isbn);
    }

    public static BookInfo? Parse(string json, long isbn)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty($"ISBN:{isbn}", out var b) || Json.Str(b, "title") is not { Length: > 0 } title) return null;
        IEnumerable<string> Names(string key) => b.TryGetProperty(key, out var a) ? a.EnumerateArray().Select(x => Json.Str(x, "name")).Where(x => x != "") : [];
        var cover = b.TryGetProperty("cover", out var c) ? Json.Str(c, "medium") : "";
        return new BookInfo(title, Names("authors").Select(n => new Credit(n, "著")).ToList(), Names("publishers").FirstOrDefault() ?? "",
            Json.Str(b, "publish_date"), cover == "" ? null : cover, "Open Library");
    }
}

internal static class Json
{
    public static string Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}
