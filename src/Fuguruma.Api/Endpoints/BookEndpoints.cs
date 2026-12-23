using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Api.Lookup;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

public sealed record AuthorInput(string Name, string? Role);
public sealed record BookInput(string? Isbn, string Title, AuthorInput[]? Authors, string? Publisher, string? Series, decimal? SeriesNo,
    string? PubDate, string? CoverUrl, string? Note, string Kind, string? Platform, string? Location, string? Status);

/// <summary>search_books 的一列：一個作品，底下的版本放在 Editions（JSON）。</summary>
public sealed class BookRow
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
            return Results.Ok(new { isbn = n.ToString(), owned, ownedKinds, info = await lookup.FindAsync(n, ct) });
        });

        api.MapGet("/books", async (string? q, Guid? person, Guid? publisher, Guid? group, Guid? series, string? kind, string? status, int? limit, int? offset, AppDb db, CancellationToken ct) =>
        {
            var rows = await db.Database.SqlQuery<BookRow>(
                $"""select * from search_books({q ?? ""}::text, {person}::uuid, {publisher}::uuid, {group}::uuid, {series}::uuid, {kind}::text, {status}::text, {limit ?? 50}, {offset ?? 0})""").ToListAsync(ct);
            return Results.Ok(new
            {
                total = rows.Count > 0 ? rows[0].Total : 0,
                items = rows.Select(r => new { r.WorkId, r.Status, r.FinishedOn, r.Title, r.Authors, r.Series, r.SeriesNo, r.CoverUrl, r.Kinds, editions = JsonSerializer.Deserialize<JsonElement>(r.Editions) }),
            });
        });

        api.MapGet("/series", async (AppDb db, CancellationToken ct) => Results.Ok(await db.Series.OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.Name, Count = db.Books.Where(b => b.SeriesId == s.Id).Select(b => b.WorkId).Distinct().Count() }).ToListAsync(ct)));

        api.MapPost("/books", async (BookInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Kind is not ("paper" or "ebook")) return Results.Problem("kind 只能是 paper 或 ebook", statusCode: 400);
            if (r.Status is not (null or "unread" or "reading" or "finished")) return Results.Problem("閱讀狀態不正確", statusCode: 400);
            if (string.IsNullOrWhiteSpace(r.Title)) return Results.Problem("書名不能空白", statusCode: 400);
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
                var work = new Work();
                WorkEndpoints.SetStatus(work, r.Status ?? "unread");
                db.Works.Add(work);
                book = new Book
                {
                    WorkId = work.Id,
                    Isbn = isbn, Title = r.Title.Trim(), SeriesNo = r.SeriesNo, PubDate = r.PubDate?.Trim() ?? "", Note = r.Note ?? "",
                    CoverUrl = Uri.TryCreate(r.CoverUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? r.CoverUrl : null,
                    PublisherNameId = await PublisherNameIdAsync(db, r.Publisher, ct),
                    SeriesId = await SeriesIdAsync(db, r.Series, ct),
                };
                db.Books.Add(book);
                await AddAuthorsAsync(db, book.Id, r.Authors ?? [], ct);
            }
            db.Copies.Add(new Copy { BookId = book.Id, Kind = r.Kind, Platform = r.Platform?.Trim() ?? "", Location = r.Location?.Trim() ?? "" });
            await db.SaveChangesAsync(ct);
            // 順便看看是不是已經有同一本書的其他版本
            var similar = isNew ? await WorkEndpoints.SuggestAsync(db, book.WorkId, ct) : [];
            return Results.Ok(new { book.Id, book.WorkId, isNew, similar });
        });

        api.MapDelete("/books/{id:guid}", async (Guid id, AppDb db, CancellationToken ct) =>
            await db.Books.Where(b => b.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());
    }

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
        var x = await db.Series.FirstOrDefaultAsync(s => s.Name == n, ct);
        if (x is null) db.Series.Add(x = new Series { Name = n });
        return x.Id;
    }

    private static async Task AddAuthorsAsync(AppDb db, Guid bookId, AuthorInput[] authors, CancellationToken ct)
    {
        var credits = authors.Where(a => !string.IsNullOrWhiteSpace(a.Name))
            .Select(a => (Name: a.Name.Trim(), Role: a.Role?.Trim() is { Length: > 0 } role ? role : "著")).Distinct().ToList();
        var names = credits.Select(c => c.Name).Distinct().ToList();
        var known = await db.AuthorNames.Where(a => names.Contains(a.Name)).ToDictionaryAsync(a => a.Name, ct);
        for (var i = 0; i < credits.Count; i++)
        {
            var (name, role) = credits[i];
            if (!known.TryGetValue(name, out var a)) db.AuthorNames.Add(known[name] = a = new AuthorName { Name = name });
            db.BookAuthors.Add(new BookAuthor { BookId = bookId, AuthorNameId = a.Id, Role = role, Position = i });
        }
    }
}
