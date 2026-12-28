using Fuguruma.Core;
using Microsoft.Data.Sqlite;

namespace Fuguruma.Api.Lookup;

/// <summary>包在映像檔裡的國圖書目（唯讀）。由 tools/ncl/build_ncl.py 產生。</summary>
public sealed class NclIndex(IConfiguration cfg)
{
    private readonly string _path = cfg["Ncl:Path"] ?? "/data/ncl.db";

    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        if (!File.Exists(_path)) return null;
        await using var db = new SqliteConnection($"Data Source={_path};Mode=ReadOnly");
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "select * from book where isbn = $isbn";
        cmd.Parameters.AddWithValue("$isbn", isbn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        // 映像檔裡的書目每月才更新一次，可能還沒有後來加的欄位
        var at = Enumerable.Range(0, r.FieldCount).ToDictionary(r.GetName);
        string Text(string column) => at.TryGetValue(column, out var i) ? r.GetString(i) : "";
        return new BookInfo(Text("title"), AuthorText.Parse(Text("author")), Text("publisher"), Text("pub_date"), null, "國家圖書館")
        {
            Series = [.. SeriesText.FromCatalog(Text("series"))], FromCatalog = r.GetInt32(at["rank"]) > 0,
            Category = Text("category"), Restricted = Text("rating") == "限制級", Binding = Text("binding"), Ebook = Text("medium") == "ebook",
        };
    }

    /// <summary>有譯者的書，只留 wants 要的。整份看過一次，只用在補譯者</summary>
    public async Task<List<KnownTranslator>> TranslatedAsync(Func<string, long?, bool> wants, CancellationToken ct)
    {
        var found = new List<KnownTranslator>();
        if (!File.Exists(_path)) return found;
        await using var db = new SqliteConnection($"Data Source={_path};Mode=ReadOnly");
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "select * from book where author like '%譯%'";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var (isbn, title, author, publisher) = (r.GetOrdinal("isbn"), r.GetOrdinal("title"), r.GetOrdinal("author"), r.GetOrdinal("publisher"));
        var category = Enumerable.Range(0, r.FieldCount).FirstOrDefault(i => r.GetName(i) == "category", -1);   // 舊的書目沒有這一欄
        while (r.Read())
        {
            if (!wants(r.GetString(title), r.GetInt64(isbn)) || AuthorText.Parse(r.GetString(author)) is var authors && !authors.Any(a => a.Role == "譯")) continue;
            found.Add(new(r.GetString(title), r.GetString(publisher), authors, TranslatorMatch.MediumOf(category < 0 ? "" : r.GetString(category), r.GetString(author)), "國家圖書館", r.GetInt64(isbn)));
        }
        return found;
    }
}
