using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

public sealed record StatusInput(string Status);
public sealed record LinkWorksInput(Guid[] WorkIds);
public sealed record ImportItem(string ExternalId, string Title, AuthorInput[]? Authors, string? Publisher, string? Isbn, string? PubDate,
    string? CoverUrl, string? Series, string? Status, string? FinishedOn);
public sealed record ImportInput(ImportItem[] Items);

public sealed class SuggestionRow
{
    public Guid WorkA { get; set; }
    public string TitleA { get; set; } = "";
    public string InfoA { get; set; } = "";
    public Guid WorkB { get; set; }
    public string TitleB { get; set; } = "";
    public string InfoB { get; set; } = "";
}

public sealed class ImportResult
{
    public int Added { get; set; }
    public int Attached { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
}

/// <summary>閱讀狀態、同一本書的版本連結、外部書櫃匯入。主要邏輯在 db/ 的 SQL 函式。</summary>
public static class WorkEndpoints
{
    private const int MaxImport = 5000;

    public static void MapWorks(this RouteGroupBuilder api)
    {
        api.MapGet("/works/{id:guid}", async (Guid id, AppDb db, CancellationToken ct) =>
            (await db.Database.SqlQuery<string>($"select d as \"Value\" from work_detail({id}) d where d is not null").ToListAsync(ct)) is [var json]
                ? Results.Text(json, "application/json") : Results.NotFound());

        api.MapPut("/works/{id:guid}/status", async (Guid id, StatusInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Status is not ("unread" or "reading" or "finished")) return Results.Problem("閱讀狀態不正確", statusCode: 400);
            var work = await db.Works.FirstOrDefaultAsync(w => w.Id == id, ct);
            if (work is null) return Results.NotFound();
            SetStatus(work, r.Status);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPost("/works/link", async (LinkWorksInput r, AppDb db, CancellationToken ct) =>
        {
            var ids = r.WorkIds.Distinct().ToArray();
            if (ids.Length < 2) return Results.Problem("至少要選兩個版本", statusCode: 400);
            await db.Database.ExecuteSqlAsync($"select link_works({ids})", ct);
            return Results.NoContent();
        });

        api.MapPost("/books/{id:guid}/split", async (Guid id, AppDb db, CancellationToken ct) =>
        {
            await db.Database.ExecuteSqlAsync($"select split_book({id})", ct);
            return Results.NoContent();
        });

        api.MapGet("/works/suggestions", async (AppDb db, CancellationToken ct) => Results.Ok(await SuggestAsync(db, null, ct)));

        api.MapPost("/import/readmoo", async (ImportInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Items.Length > MaxImport) return Results.Problem($"一次最多匯入 {MaxImport} 本", statusCode: 400);
            var payload = JsonSerializer.Serialize(Clean(r.Items));
            var result = await db.Database.SqlQuery<ImportResult>($"select * from import_books('readmoo', 'Readmoo 讀墨', {payload}::jsonb)").ToListAsync(ct);
            return Results.Ok(result[0]);
        });
    }

    public static Task<List<SuggestionRow>> SuggestAsync(AppDb db, Guid? work, CancellationToken ct) =>
        db.Database.SqlQuery<SuggestionRow>($"select * from suggest_links({work}::uuid)").ToListAsync(ct);

    public static void SetStatus(Work work, string status)
    {
        work.Status = status;
        work.FinishedOn = status != "finished" ? null : work.FinishedOn ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));   // 台灣日期
    }

    /// <summary>檔案來自使用者的瀏覽器，格式不能照單全收。</summary>
    public static IEnumerable<object> Clean(IEnumerable<ImportItem> items) => items
        .Where(i => !string.IsNullOrWhiteSpace(i.ExternalId) && !string.IsNullOrWhiteSpace(i.Title))
        .DistinctBy(i => i.ExternalId)
        .Select(i => new
        {
            externalId = i.ExternalId,
            title = i.Title.Trim(),
            isbn = Isbn.TryNormalize(i.Isbn, out var n) ? n : (long?)null,
            authors = (i.Authors ?? []).Where(a => !string.IsNullOrWhiteSpace(a.Name))
                .Select(a => new { name = a.Name.Trim(), role = string.IsNullOrWhiteSpace(a.Role) ? "著" : a.Role.Trim() }).Distinct(),
            publisher = i.Publisher?.Trim() ?? "",
            series = i.Series?.Trim() ?? "",
            pubDate = i.PubDate?.Trim() ?? "",
            coverUrl = Uri.TryCreate(i.CoverUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? i.CoverUrl : null,
            status = i.Status is "reading" or "finished" ? i.Status : "unread",
            finishedOn = DateOnly.TryParseExact(i.FinishedOn, "yyyy-MM-dd", out var d) ? d.ToString("yyyy-MM-dd") : null,
        });
}
