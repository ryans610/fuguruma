using System.Security.Cryptography;
using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

public sealed class CoverRow
{
    public string Type { get; set; } = "";
    public byte[] Image { get; set; } = [];
}

/// <summary>自己上傳的封面，存在資料庫。通常一個 ISBN 一張，同一個 ISBN 的某一本也可以有自己的。前端會先縮小再上傳。</summary>
public static class CoverEndpoints
{
    public const string Prefix = "/api/covers/";
    private const int MaxBytes = 1024 * 1024;   // 和 008 的 check 相同

    public static void MapCovers(this RouteGroupBuilder api)
    {
        api.MapGet("/covers/{id:guid}", async (Guid id, AppDb db, HttpContext http, CancellationToken ct) =>
        {
            if (await db.Database.SqlQuery<CoverRow>($"select * from cover_image({id})").ToListAsync(ct) is not [var cover]) return Results.NotFound();
            // 換圖時網址的 v 會變，所以可以一直留著。private：只能留在本人的瀏覽器
            http.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(cover.Image, cover.Type);
        });

        api.MapPut("/books/{id:guid}/cover", async (Guid id, AppDb db, HttpRequest request, CancellationToken ct) =>
        {
            var book = await db.Books.FirstOrDefaultAsync(b => b.Id == id, ct);
            if (book is null) return Results.NotFound();
            var (image, type, problem) = await ReadImageAsync(request, ct);
            if (problem is not null) return problem;

            var cover = await db.BookCovers.FirstOrDefaultAsync(c => c.BookId == id, ct);
            if (cover is null) db.BookCovers.Add(new BookCover { BookId = id, Type = type, Image = image, SourceUrl = book.CoverUrl });
            else (cover.Type, cover.Image) = (type, image);
            book.CoverUrl = Url(id, image);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { book.CoverUrl });
        });

        api.MapDelete("/books/{id:guid}/cover", async (Guid id, AppDb db, CancellationToken ct) =>
        {
            var cover = await db.BookCovers.FirstOrDefaultAsync(c => c.BookId == id, ct);
            if (cover is null) return Results.NotFound();
            (await db.Books.FirstAsync(b => b.Id == id, ct)).CoverUrl = cover.SourceUrl;
            db.BookCovers.Remove(cover);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // 同一個 ISBN 的兩本外觀不同時，某一本自己的封面
        api.MapPut("/copies/{id:guid}/cover", async (Guid id, AppDb db, HttpRequest request, CancellationToken ct) =>
        {
            var copy = await db.Copies.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (copy is null) return Results.NotFound();
            var (image, type, problem) = await ReadImageAsync(request, ct);
            if (problem is not null) return problem;

            var cover = await db.CopyCovers.FirstOrDefaultAsync(c => c.CopyId == id, ct);
            if (cover is null) db.CopyCovers.Add(new CopyCover { CopyId = id, Type = type, Image = image });
            else (cover.Type, cover.Image) = (type, image);
            copy.CoverUrl = Url(id, image);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { copy.CoverUrl });
        });

        api.MapDelete("/copies/{id:guid}/cover", async (Guid id, AppDb db, CancellationToken ct) =>
        {
            var cover = await db.CopyCovers.FirstOrDefaultAsync(c => c.CopyId == id, ct);
            if (cover is null) return Results.NotFound();
            (await db.Copies.FirstAsync(c => c.Id == id, ct)).CoverUrl = null;
            db.CopyCovers.Remove(cover);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // 清單上用這張封面
        api.MapPut("/books/{id:guid}/main-cover", async (Guid id, AppDb db, CancellationToken ct) =>
            await db.Books.FirstOrDefaultAsync(b => b.Id == id, ct) is { } book ? await UseAsync(db, book.WorkId, id, book.CoverUrl, ct) : Results.NotFound());
        api.MapPut("/copies/{id:guid}/main-cover", async (Guid id, AppDb db, CancellationToken ct) =>
            await db.Copies.Where(c => c.Id == id).Join(db.Books, c => c.BookId, b => b.Id, (c, b) => new { b.WorkId, c.CoverUrl }).FirstOrDefaultAsync(ct) is { } copy
                ? await UseAsync(db, copy.WorkId, id, copy.CoverUrl, ct) : Results.NotFound());
    }

    /// <summary>一個作品只有一張，所以其他的要一起取消。</summary>
    private static async Task<IResult> UseAsync(AppDb db, Guid work, Guid id, string? url, CancellationToken ct)
    {
        if (url is null) return Results.Problem("這一本沒有封面", statusCode: 400);
        var books = await db.Books.Where(b => b.WorkId == work).ToListAsync(ct);
        var ids = books.Select(b => b.Id).ToList();
        foreach (var b in books) b.MainCover = b.Id == id;
        foreach (var c in await db.Copies.Where(c => ids.Contains(c.BookId)).ToListAsync(ct)) c.MainCover = c.Id == id;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static string Url(Guid id, byte[] image) => $"{Prefix}{id}?v={Convert.ToHexStringLower(SHA256.HashData(image))[..12]}";

    private static async Task<(byte[] Image, string Type, IResult? Problem)> ReadImageAsync(HttpRequest request, CancellationToken ct)
    {
        if (await ReadAsync(request, ct) is not { } image) return ([], "", Results.Problem("圖片太大，最多 1 MB", statusCode: 413));
        return TypeOf(image) is { } type ? (image, type, null) : ([], "", Results.Problem("只能用 JPEG、PNG 或 WebP 圖片", statusCode: 400));
    }

    /// <summary>超過上限就停止讀取，回 null。</summary>
    private static async Task<byte[]?> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxBytes) return null;
        using var all = new MemoryStream();
        var buffer = new byte[81920];
        for (int n; (n = await request.Body.ReadAsync(buffer, ct)) > 0;)
        {
            if (all.Length + n > MaxBytes) return null;
            all.Write(buffer, 0, n);
        }
        return all.ToArray();
    }

    /// <summary>看檔案開頭，不相信瀏覽器送來的類型。SVG 可以夾帶程式，所以不收。</summary>
    private static string? TypeOf(ReadOnlySpan<byte> b) =>
        b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : b.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : b.Length > 12 && b.StartsWith("RIFF"u8) && b[8..].StartsWith("WEBP"u8) ? "image/webp" : null;
}
