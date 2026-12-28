using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Lookup;

/// <summary>catalog_book 的一列</summary>
public sealed class CatalogRow
{
    public string Title { get; set; } = "";
    public string Authors { get; set; } = "[]";
    public string Publisher { get; set; } = "";
    public string Series { get; set; } = "";
    public string PubDate { get; set; } = "";
    public string OriginalTitle { get; set; } = "";
    public string Category { get; set; } = "";
    public bool Restricted { get; set; }
}

public sealed class TranslatedRow
{
    public long Isbn { get; set; }
    public string Title { get; set; } = "";
    public string Authors { get; set; } = "[]";
    public string Publisher { get; set; } = "";
    public string Category { get; set; } = "";
}

/// <summary>城邦的圖書目錄，由 tools/cite 每月寫進資料庫。版權是對方的，只給登入的人查書，不能像國圖書目一樣包進公開的映像檔。</summary>
public sealed class PublisherCatalog(AppDb db)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public async Task<BookInfo?> FindAsync(long isbn, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<CatalogRow>($"""
            select title as "Title", authors::text as "Authors", publisher as "Publisher", series as "Series", pub_date as "PubDate",
              original_title as "OriginalTitle", category as "Category", restricted as "Restricted" from catalog_book where isbn = {isbn}
            """).ToListAsync(ct);
        return rows is [var r] ? new BookInfo(r.Title, JsonSerializer.Deserialize<List<Credit>>(r.Authors, Web) ?? [], r.Publisher, r.PubDate, null, "城邦")
        {
            Series = r.Series == "" ? [] : [new SeriesHint(r.Series, null)],
            OriginalTitle = r.OriginalTitle, Category = r.Category, Restricted = r.Restricted,
        } : null;
    }

    /// <summary>有譯者的書，只留 wants 要的</summary>
    public async Task<List<KnownTranslator>> TranslatedAsync(Func<string, long?, bool> wants, CancellationToken ct)
    {
        const string role = """[{"role": "譯"}]""";
        var rows = await db.Database.SqlQuery<TranslatedRow>($"""
            select isbn as "Isbn", title as "Title", authors::text as "Authors", publisher as "Publisher", category as "Category" from catalog_book where authors @> {role}::jsonb
            """).ToListAsync(ct);
        return [.. rows.Where(r => wants(r.Title, r.Isbn)).Select(r =>
            new KnownTranslator(r.Title, r.Publisher, JsonSerializer.Deserialize<List<Credit>>(r.Authors, Web) ?? [], TranslatorMatch.MediumOf(r.Category, ""), "城邦", r.Isbn))];
    }
}
