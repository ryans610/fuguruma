using System.Globalization;
using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Api.Lookup;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

public sealed record AuthorInput(string Name, string? Role);
public sealed record BookInput(string? Isbn, string Title, AuthorInput[]? Authors, string? Publisher, string? Series, decimal? SeriesNo,
    string? PubDate, string? CoverUrl, string? Note, string Kind, string? Platform, string? Location, string? Status, string[]? Tags, string? CopyNote, string? Share, string[]? Aliases);
/// <summary>Id 是現有的持有版本；沒有就新增，沒列出來的就刪除。Note 是 null 表示不變，還沒更新的前端不會送這一欄。</summary>
public sealed record CopyInput(Guid? Id, string Kind, string? Platform, string? Location, string? Note);
public sealed record BookEdit(string? Isbn, string? Title, AuthorInput[]? Authors, string? Publisher, string? Series, decimal? SeriesNo,
    string? PubDate, string? Note, CopyInput[]? Copies);

/// <summary>search_books 的一列：一個作品，底下的版本放在 Editions（JSON）。</summary>
public class BookRow
{
    public Guid WorkId { get; set; }
    public string Status { get; set; } = "";
    public string? FinishedOn { get; set; }
    public string Title { get; set; } = "";
    public string? Authors { get; set; }
    public string? Series { get; set; }
    public decimal? SeriesNo { get; set; }
    public string? CoverUrl { get; set; }
    public string? Kinds { get; set; }
    public string Editions { get; set; } = "[]";
    public long Total { get; set; }
    public string[] Tags { get; set; } = [];
}

/// <summary>search_shared_books 的一列：群組成員開放的作品。</summary>
public sealed class SharedBookRow : BookRow
{
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
}

/// <summary>visible_titles 的一列。</summary>
public sealed class TitleRow
{
    public Guid WorkId { get; set; }
    public string Title { get; set; } = "";
    public decimal? SeriesNo { get; set; }
    public bool Mine { get; set; }
}

public static class BookEndpoints
{
    public static void MapBooks(this RouteGroupBuilder api)
    {
        api.MapGet("/lookup/{isbn}", async (string isbn, AppDb db, LookupService lookup, CancellationToken ct) =>
        {
            if (!Isbn.TryNormalize(isbn, out var n)) return Results.Problem("ISBN 格式不正確", statusCode: 400);
            var owned = await db.Books.Where(b => b.Isbn == n).Select(b => new { b.Id, b.Title }).FirstOrDefaultAsync(ct);
            var ownedKinds = owned is null ? [] : await db.Copies.Where(c => c.BookId == owned.Id).Select(c => c.Kind).Distinct().ToListAsync(ct);
            var peers = await db.Database.SqlQuery<string>($"""select o as "Value" from shared_owners({n}) o""").ToListAsync(ct);
            return Results.Ok(new { isbn = n.ToString(), owned, ownedKinds, peers, info = await lookup.FindAsync(n, ct) });
        });

        // 買書前檢查重複：同一本書的其他版本 ISBN 不同，改用書名找。先查國圖書目和出版社目錄，沒有才查外部網站（有快取）
        api.MapGet("/similar/{isbn}", async (string isbn, AppDb db, NclIndex ncl, PublisherCatalog catalog, LookupService lookup, CancellationToken ct) =>
        {
            if (!Isbn.TryNormalize(isbn, out var n)) return Results.Problem("ISBN 格式不正確", statusCode: 400);
            if ((await ncl.FindAsync(n, ct) ?? await catalog.FindAsync(n, ct) ?? await lookup.FindAsync(n, ct)) is not { } info) return Results.Ok(new { title = (string?)null, items = Array.Empty<object>(), volumes = Array.Empty<decimal>() });
            var wanted = TitleText.Parse(info.Title);
            var titles = await db.Database.SqlQuery<TitleRow>($"select * from visible_titles()").ToListAsync(ct);
            var rows = new List<BookRow>();
            foreach (var t in titles.Where(t => TitleText.Parse(t.Title).WithVolume(t.SeriesNo).IsSameBook(wanted)).DistinctBy(t => t.WorkId).OrderByDescending(t => t.Mine).Take(10))
                rows.AddRange((t.Mine
                    ? await db.Database.SqlQuery<BookRow>($"select * from search_books({t.Title}, null, null, null, null, null, null, 200, 0)").ToListAsync(ct)
                    : [.. await db.Database.SqlQuery<SharedBookRow>($"select * from search_shared_books({t.Title}, null, null, null, null, null, null, null, 200, 0)").ToListAsync(ct)])
                    .Where(r => r.WorkId == t.WorkId));
            // 查到的書名沒有寫集數，自己又有同名的好幾集：分不出是哪一集，列出已經有的集數讓人自己看
            var volumes = rows.Count > 0 || wanted.Volume != "" ? [] : titles.Where(t => t.Mine)
                .Select(t => TitleText.Parse(t.Title).WithVolume(t.SeriesNo)).Where(t => t.IsSameSeries(wanted))
                .Select(t => decimal.TryParse(t.Volume, CultureInfo.InvariantCulture, out var v) ? v : (decimal?)null).OfType<decimal>().Distinct().Order().ToList();
            return Results.Ok(new { title = info.Title, items = rows.Select(Item), volumes });
        });

        api.MapGet("/books", async (string? q, Guid? person, Guid? publisher, Guid? group, string? series, bool? direct, string? kind, string? status, string? tag, string? owner, string? share, int? limit, int? offset, AppDb db, CancellationToken ct) =>
        {
            // owner：沒有給就只有自己的，all 是自己的再接群組的，也可以是某個成員
            if (owner is { Length: > 0 } and not "all" && !Guid.TryParse(owner, out _)) return Results.Problem("找不到這個成員", statusCode: 400);
            Guid? peer = Guid.TryParse(owner, out var g) ? g : null;
            // series：none 是沒有放在任何系列的書，在 search_books 是「直接屬於」加上沒有指定系列
            Guid? inSeries = Guid.TryParse(series, out var s0) ? s0 : null;
            if (series is { Length: > 0 } and not "none" && inSeries is null) return Results.Problem("找不到這個系列", statusCode: 400);
            var directOnly = series == "none" || (inSeries is not null && direct == true);
            if (share is not (null or "" or "open" or "closed")) return SharingEndpoints.Invalid();
            bool? shared = string.IsNullOrEmpty(share) ? null : share == "open";
            var (take, skip) = (Math.Clamp(limit ?? 50, 1, 200), Math.Max(offset ?? 0, 0));
            Task<List<BookRow>> Own(int take, int skip) => db.Database.SqlQuery<BookRow>(
                $"""select * from search_books({q ?? ""}::text, {person}::uuid, {publisher}::uuid, {group}::uuid, {inSeries}::uuid, {kind}::text, {status}::text, {take}, {skip}, {directOnly}, {tag}::text, {shared}::boolean)""").ToListAsync(ct);
            Task<List<SharedBookRow>> Shared(int take, int skip) => db.Database.SqlQuery<SharedBookRow>(
                $"""select * from search_shared_books({q ?? ""}::text, {peer}::uuid, {person}::uuid, {publisher}::uuid, {group}::uuid, {kind}::text, {status}::text, {tag}::text, {take}, {skip})""").ToListAsync(ct);
            // 總數寫在每一列上，這一頁剛好沒有資料時要另外問
            static async Task<long> TotalAsync<T>(List<T> rows, int skip, Func<int, int, Task<List<T>>> query) where T : BookRow =>
                rows.Count > 0 ? rows[0].Total : skip > 0 && await query(1, 0) is [var first] ? first.Total : 0;

            List<BookRow> rows = [];
            long total = 0;
            if (peer is null)
            {
                rows = await Own(take, skip);
                total = await TotalAsync(rows, skip, Own);
            }
            if ((peer is not null || owner == "all") && string.IsNullOrEmpty(series) && shared != false)   // 系列是各人自己的，用系列篩選時沒有別人的書。看得到的別人的書都是開放的
            {
                var from = (int)Math.Max(skip - total, 0);
                var theirs = await Shared(Math.Max(take - rows.Count, 1), from);
                total += await TotalAsync(theirs, from, Shared);
                rows.AddRange(theirs.Take(take - rows.Count));
            }
            return Results.Ok(new
            {
                total,
                items = rows.Select(Item),
            });
        });

        api.MapPost("/books", async (BookInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Kind is not ("paper" or "ebook")) return Results.Problem("kind 只能是 paper 或 ebook", statusCode: 400);
            if (r.Status is not (null or "unread" or "reading" or "finished")) return Results.Problem("閱讀狀態不正確", statusCode: 400);
            if (string.IsNullOrWhiteSpace(r.Title)) return Results.Problem("書名不能空白", statusCode: 400);
            if (!WorkEndpoints.TryTags(r.Tags, out var tags)) return WorkEndpoints.TagTooLong();
            if (!SharingEndpoints.TryShare(r.Share, out var share)) return SharingEndpoints.Invalid();
            long? isbn = null;
            if (!string.IsNullOrWhiteSpace(r.Isbn))
            {
                if (!Isbn.TryNormalize(r.Isbn, out var n)) return Results.Problem("ISBN 格式不正確", statusCode: 400);
                isbn = n;
            }

            // 已經有同一個 ISBN：只加一個持有版本，不重複建書
            var book = isbn is null ? null : await db.Books.FirstOrDefaultAsync(b => b.Isbn == isbn, ct);
            var isNew = book is null;
            if (book is null)
            {
                var work = new Work { Shared = share };
                WorkEndpoints.SetStatus(work, r.Status ?? "unread");
                db.Works.Add(work);
                db.WorkTags.AddRange(tags.Select(t => new WorkTag { WorkId = work.Id, Name = t }));
                db.WorkAliases.AddRange(WorkEndpoints.AliasNames(r.Aliases).Where(a => a != r.Title.Trim()).Select(a => new WorkAlias { WorkId = work.Id, Name = a }));
                book = new Book
                {
                    WorkId = work.Id,
                    Isbn = isbn, Title = r.Title.Trim(), SeriesNo = r.SeriesNo, PubDate = r.PubDate?.Trim() ?? "", Note = r.Note ?? "",
                    CoverUrl = Uri.TryCreate(r.CoverUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? r.CoverUrl : null,
                    PublisherNameId = await PublisherNameIdAsync(db, r.Publisher, ct),
                    SeriesId = await SeriesIdAsync(db, r.Series, ct),
                };
                db.Books.Add(book);
                await SetAuthorsAsync(db, book.Id, r.Authors ?? [], ct);
            }
            var added = new Copy { BookId = book.Id, Kind = r.Kind, Platform = r.Platform?.Trim() ?? "", Location = r.Location?.Trim() ?? "", Note = r.CopyNote?.Trim() ?? "" };
            db.Copies.Add(added);
            await db.SaveChangesAsync(ct);
            // 順便看看是不是已經有同一本書的其他版本
            var similar = isNew ? await WorkEndpoints.SuggestAsync(db, book.WorkId, ct) : [];
            return Results.Ok(new { book.Id, book.WorkId, copyId = added.Id, isNew, similar });
        });

        api.MapPut("/books/{id:guid}", async (Guid id, BookEdit r, AppDb db, CancellationToken ct) =>
        {
            if (r.Title?.Trim() is not { Length: > 0 } title) return Results.Problem("書名不能空白", statusCode: 400);
            if (r.SeriesNo is < 0 or >= 1_000_000) return Results.Problem("集數不正確", statusCode: 400);
            var wanted = r.Copies ?? [];
            if (wanted.Length == 0) return Results.Problem("至少要留一個版本", statusCode: 400);
            if (wanted.Any(c => c.Kind is not ("paper" or "ebook"))) return Results.Problem("kind 只能是 paper 或 ebook", statusCode: 400);
            long? isbn = null;
            if (!string.IsNullOrWhiteSpace(r.Isbn))
            {
                if (!Isbn.TryNormalize(r.Isbn, out var n)) return Results.Problem("ISBN 格式不正確", statusCode: 400);
                isbn = n;
            }
            var book = await db.Books.FirstOrDefaultAsync(b => b.Id == id, ct);
            if (book is null) return Results.NotFound();
            if (isbn is not null && await db.Books.Where(b => b.Isbn == isbn && b.Id != id).Select(b => b.Title).FirstOrDefaultAsync(ct) is { } same)
                return Results.Problem($"「{same}」已經用了這個 ISBN", statusCode: 409);

            (book.Isbn, book.Title, book.SeriesNo, book.PubDate, book.Note) = (isbn, title, r.SeriesNo, r.PubDate?.Trim() ?? "", r.Note?.Trim() ?? "");
            book.PublisherNameId = await PublisherNameIdAsync(db, r.Publisher, ct);
            book.SeriesId = await SeriesIdAsync(db, r.Series, ct);
            await SetAuthorsAsync(db, id, r.Authors ?? [], ct);

            // 更新而不是重建，匯入來源的編號才會留著
            var copies = await db.Copies.Where(c => c.BookId == id).ToListAsync(ct);
            db.Copies.RemoveRange(copies.Where(c => wanted.All(w => w.Id != c.Id)));
            foreach (var w in wanted)
            {
                var copy = copies.FirstOrDefault(c => c.Id == w.Id);
                if (copy is null) db.Copies.Add(copy = new Copy { BookId = id, Kind = w.Kind });
                (copy.Kind, copy.Platform, copy.Location, copy.Note) = (w.Kind, w.Platform?.Trim() ?? "", w.Location?.Trim() ?? "", w.Note?.Trim() ?? copy.Note);
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapDelete("/books/{id:guid}", async (Guid id, AppDb db, CancellationToken ct) =>
            await db.Books.Where(b => b.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());
    }

    private static object Item(BookRow r) => new
    {
        r.WorkId, r.Status, r.FinishedOn, r.Title, r.Authors, r.Series, r.SeriesNo, r.CoverUrl, r.Kinds, r.Tags, editions = JsonSerializer.Deserialize<JsonElement>(r.Editions),
        owner = r is SharedBookRow s ? new { id = s.OwnerId, name = s.OwnerName } : null,
    };

    private static async Task<Guid?> PublisherNameIdAsync(AppDb db, string? name, CancellationToken ct)
    {
        if (name?.Trim() is not { Length: > 0 } n) return null;
        var x = await db.PublisherNames.FirstOrDefaultAsync(p => p.Name == n, ct);
        if (x is null) db.PublisherNames.Add(x = new PublisherName { Name = n });
        return x.Id;
    }

    private static async Task<Guid?> SeriesIdAsync(AppDb db, string? name, CancellationToken ct)
    {
        if (name?.Trim() is not { Length: > 0 } n) return null;
        return (await db.Database.SqlQuery<Guid>($"""select series_for({n}) as "Value" """).ToListAsync(ct))[0];
    }

    private static async Task SetAuthorsAsync(AppDb db, Guid bookId, AuthorInput[] authors, CancellationToken ct)
    {
        var credits = authors.Where(a => !string.IsNullOrWhiteSpace(a.Name))
            .Select(a => (Name: a.Name.Trim(), Role: a.Role?.Trim() is { Length: > 0 } role ? role : "著")).Distinct().ToList();
        var names = credits.Select(c => c.Name).Distinct().ToList();
        var known = await db.AuthorNames.Where(a => names.Contains(a.Name)).ToDictionaryAsync(a => a.Name, ct);
        var old = await db.BookAuthors.Where(a => a.BookId == bookId).ToListAsync(ct);
        var keep = new HashSet<BookAuthor>();
        for (var i = 0; i < credits.Count; i++)
        {
            var (name, role) = credits[i];
            if (!known.TryGetValue(name, out var a)) db.AuthorNames.Add(known[name] = a = new AuthorName { Name = name });
            if (old.FirstOrDefault(o => o.AuthorNameId == a.Id && o.Role == role) is { } same) { same.Position = i; keep.Add(same); }
            else db.BookAuthors.Add(new BookAuthor { BookId = bookId, AuthorNameId = a.Id, Role = role, Position = i });
        }
        db.BookAuthors.RemoveRange(old.Where(o => !keep.Contains(o)));
    }
}
