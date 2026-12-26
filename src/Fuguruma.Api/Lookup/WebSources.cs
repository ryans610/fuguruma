using System.Text.Json;
using System.Text.RegularExpressions;
using Fuguruma.Core;

namespace Fuguruma.Api.Lookup;

public sealed partial class GoogleBooks(HttpClient http, IConfiguration cfg)
{
    // 圖書館提供給 Google 的中文書，出版社常是拼音（Da shi guo ji wen hua you xian gong si），填進去只會多一家看不懂的出版社
    [GeneratedRegex(@"\b(gong ?si|chu ?ban|wen ?hua|shu ?ju|shu ?dian)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Pinyin();

    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        // 沒有自己的金鑰會用到全球共用額度，幾乎一定被擋，所以直接跳過
        if (cfg["GoogleBooks:ApiKey"] is not { Length: > 0 } key) return null;
        var options = $"country=TW&key={Uri.EscapeDataString(key)}";
        var found = Parse(await http.GetStringAsync($"https://www.googleapis.com/books/v1/volumes?q=isbn:{isbn}&{options}", ct), isbn);
        if (found is { IsComplete: true }) return found;

        // 有些書用 ISBN 搜尋不到，或搜尋結果的欄位不齊，但 Dynamic Links 查得到編號，再用編號取得完整資料
        try
        {
            if (ParseVolumeId(await http.GetStringAsync($"https://books.google.com/books?bibkeys=ISBN:{isbn}&jscmd=viewapi", ct), isbn) is not { } id) return found;
            var volume = Parse($$"""{"items":[{{await http.GetStringAsync($"https://www.googleapis.com/books/v1/volumes/{Uri.EscapeDataString(id)}?{options}", ct)}}]}""", isbn);
            return found is null ? volume : found.FillFrom(volume) with { Source = found.Source };
        }
        catch (Exception e) when (found is not null && e is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return found;
        }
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
            var publisher = Json.Str(v, "publisher");
            return new BookInfo(title, authors, Pinyin().IsMatch(publisher) ? "" : publisher, Json.Str(v, "publishedDate"), cover == "" ? null : cover, "Google Books");
        }
        return null;
    }

    /// <summary>回應是一段 JavaScript：var _GBSBookInfo = {"ISBN:…":{"info_url":"https://books.google.com/books?id=…"}};</summary>
    public static string? ParseVolumeId(string script, long isbn)
    {
        var (start, end) = (script.IndexOf('{'), script.LastIndexOf('}'));
        if (start < 0 || end < start) return null;
        using var doc = JsonDocument.Parse(script[start..(end + 1)]);
        return doc.RootElement.TryGetProperty($"ISBN:{isbn}", out var b) && VolumeId().Match(Json.Str(b, "info_url")) is { Success: true } m ? m.Groups[1].Value : null;
    }

    [GeneratedRegex(@"[?&]id=([\w-]+)")]
    private static partial Regex VolumeId();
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
