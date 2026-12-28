using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Api.Lookup;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

public sealed record TranslatorItem(Guid BookId, string[]? Names);
public sealed record TranslatorsInput(TranslatorItem[]? Items);

/// <summary>替現有的書補譯者。只列出建議，使用者勾選後才寫入。</summary>
public static class TranslatorEndpoints
{
    private const int Max = 5000;

    public static void MapTranslators(this RouteGroupBuilder api)
    {
        api.MapGet("/translators", async (AppDb db, NclIndex ncl, PublisherCatalog catalog, CancellationToken ct) =>
        {
            var credits = (await (from a in db.BookAuthors join n in db.AuthorNames on a.AuthorNameId equals n.Id orderby a.Position select new { a.BookId, n.Name, a.Role }).ToListAsync(ct))
                .ToLookup(a => a.BookId, a => new Credit(a.Name, a.Role));
            var books = await (from b in db.Books
                               join s in db.Series on b.SeriesId equals s.Id into ss from s in ss.DefaultIfEmpty()
                               join p in db.PublisherNames on b.PublisherNameId equals p.Id into ps from p in ps.DefaultIfEmpty()
                               orderby b.SeriesNo, b.Title
                               select new { b.Id, b.WorkId, b.Isbn, b.Title, b.SeriesId, Series = s == null ? null : s.Name, b.SeriesNo, Publisher = p == null ? "" : p.Name }).ToListAsync(ct);
            var missing = books.Where(b => !credits[b.Id].Any(c => c.Role is "譯" or "編譯"))
                .Select(b => new NeedsTranslator(b.Id, b.WorkId, b.Isbn, b.Title, b.SeriesId, b.Series, b.SeriesNo, b.Publisher, [.. credits[b.Id].Select(c => c.Name)])).ToList();
            var known = books.Where(b => credits[b.Id].Any(c => c.Role == "譯"))
                .Select(b => new KnownTranslator(b.Title, b.Publisher, [.. credits[b.Id]], "", "你的藏書", b.Isbn, b.SeriesNo, b.WorkId, b.SeriesId)).ToList();
            if (missing.Count > 0)
            {
                var wants = TranslatorMatch.Filter(missing);
                known.AddRange(await ncl.TranslatedAsync(wants, ct));
                known.AddRange(await catalog.TranslatedAsync(wants, ct));
            }
            return Results.Ok(new
            {
                missing = missing.Count,
                items = TranslatorMatch.Find(missing, known).Select(f => new
                {
                    bookId = f.Book.Id, f.Book.Title, f.Book.Series, f.Book.SeriesNo, f.Kind, names = f.From.Authors.Where(a => a.Role == "譯").Select(a => a.Name), from = f.From.Title, f.From.Source,
                }),
            });
        });

        api.MapPost("/translators", async (TranslatorsInput r, AppDb db, CancellationToken ct) =>
        {
            var wanted = (r.Items ?? []).DistinctBy(i => i.BookId)
                .Select(i => (i.BookId, Names: (i.Names ?? []).Select(n => n.Trim()).Where(n => n != "").Distinct().ToList())).Where(i => i.Names.Count > 0).ToList();
            if (wanted.Count > Max) return Results.Problem($"一次最多 {Max} 本", statusCode: 400);
            var ids = wanted.Select(w => w.BookId).ToList();
            var mine = (await db.Books.Where(b => ids.Contains(b.Id)).Select(b => b.Id).ToListAsync(ct)).ToHashSet();
            var authors = (await db.BookAuthors.Where(a => ids.Contains(a.BookId)).ToListAsync(ct)).ToLookup(a => a.BookId);
            var all = wanted.SelectMany(w => w.Names).Distinct().ToList();
            var known = await db.AuthorNames.Where(a => all.Contains(a.Name)).ToDictionaryAsync(a => a.Name, ct);
            var updated = 0;
            // 清單打開之後可能已經在別的地方填了譯者，有譯者的就不再動
            foreach (var (id, names) in wanted.Where(w => mine.Contains(w.BookId) && !authors[w.BookId].Any(a => a.Role is "譯" or "編譯")))
            {
                var next = authors[id].Select(a => a.Position + 1).DefaultIfEmpty(0).Max();
                foreach (var name in names)
                {
                    if (!known.TryGetValue(name, out var a)) db.AuthorNames.Add(known[name] = a = new AuthorName { Name = name });
                    // 有的來源不分職責，譯者已經列成作者的就改過來。只有一個人時他就是作者
                    if (authors[id].Count() > 1) db.BookAuthors.RemoveRange(authors[id].Where(x => x.AuthorNameId == a.Id && x.Role == "著"));
                    db.BookAuthors.Add(new BookAuthor { BookId = id, AuthorNameId = a.Id, Role = "譯", Position = next++ });
                }
                updated++;
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { updated });
        });
    }
}
