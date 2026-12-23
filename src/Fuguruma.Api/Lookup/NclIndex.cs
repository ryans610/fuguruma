using Fuguruma.Core;
using Microsoft.Data.Sqlite;

namespace Fuguruma.Api.Lookup;

/// <summary>包在映像檔裡的國圖新書書目（唯讀）。由 tools/ncl/build_ncl.py 產生。</summary>
public sealed class NclIndex(IConfiguration cfg)
{
    private readonly string _path = cfg["Ncl:Path"] ?? "/data/ncl.db";

    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        if (!File.Exists(_path)) return null;
        await using var db = new SqliteConnection($"Data Source={_path};Mode=ReadOnly");
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "select title, author, publisher, pub_date from book where isbn = $isbn";
        cmd.Parameters.AddWithValue("$isbn", isbn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new BookInfo(r.GetString(0), AuthorText.Parse(r.GetString(1)), r.GetString(2), r.GetString(3), null, "國家圖書館")
            : null;
    }
}
