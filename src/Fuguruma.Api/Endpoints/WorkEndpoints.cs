using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

public sealed record StatusInput(string Status, DateOnly? FinishedOn);
public sealed record TagsInput(string[]? Tags);
public sealed record AliasesInput(string[]? Aliases);
public sealed record TitleInput(string? Alias);
/// <summary>NewName 和現有的標籤相同就合併；是空的就刪除標籤。</summary>
public sealed record RenameTagInput(string? Name, string? NewName);
public sealed record LinkWorksInput(Guid[] WorkIds);
public sealed record ImportItem(string ExternalId, string Title, AuthorInput[]? Authors, string? Publisher, string? Isbn, string? PubDate,
    string? CoverUrl, string? Series, decimal? SeriesNo, string? Status, string? FinishedOn);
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
    /// <summary>來源代號和持有版本上顯示的平台。代號存在資料庫裡，用來認出匯入過的書，不能改。</summary>
    private static readonly Dictionary<string, string> ImportPlatforms = new()
    {
        ["readmoo"] = "Readmoo 讀墨", ["kobo"] = "Kobo", ["kindle-us"] = "Kindle 美國", ["kindle-jp"] = "Kindle 日本",
    };
    private const int MaxTag = 50;

    public static void MapWorks(this RouteGroupBuilder api)
    {
        api.MapGet("/works/{id:guid}", async (Guid id, AppDb db, CancellationToken ct) =>
            (await db.Database.SqlQuery<string>($"select d as \"Value\" from (select coalesce(work_detail({id}), shared_work_detail({id})) as d) x where d is not null").ToListAsync(ct)) is [var json]
                ? Results.Text(json, "application/json") : Results.NotFound());

        api.MapPut("/works/{id:guid}/status", async (Guid id, StatusInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Status is not ("unread" or "reading" or "finished")) return Results.Problem("閱讀狀態不正確", statusCode: 400);
            var work = await db.Works.FirstOrDefaultAsync(w => w.Id == id, ct);
            if (work is null) return Results.NotFound();
            SetStatus(work, r.Status, r.FinishedOn);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPut("/works/{id:guid}/tags", async (Guid id, TagsInput r, AppDb db, CancellationToken ct) =>
        {
            if (!TryTags(r.Tags, out var tags)) return TagTooLong();
            if (!await db.Works.AnyAsync(w => w.Id == id, ct)) return Results.NotFound();
            var old = await db.WorkTags.Where(t => t.WorkId == id).ToListAsync(ct);
            db.WorkTags.RemoveRange(old.Where(o => !tags.Contains(o.Name)));
            db.WorkTags.AddRange(tags.Where(t => old.All(o => o.Name != t)).Select(t => new WorkTag { WorkId = id, Name = t }));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPut("/works/{id:guid}/aliases", async (Guid id, AliasesInput r, AppDb db, CancellationToken ct) =>
        {
            var names = AliasNames(r.Aliases);
            if (!await db.Works.AnyAsync(w => w.Id == id, ct)) return Results.NotFound();
            var old = await db.WorkAliases.Where(a => a.WorkId == id).ToListAsync(ct);
            db.WorkAliases.RemoveRange(old.Where(o => !names.Contains(o.Name)));
            db.WorkAliases.AddRange(names.Where(n => old.All(o => o.Name != n)).Select(n => new WorkAlias { WorkId = id, Name = n }));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // 別名和書名交換。書名每個版本各自記，換的是清單上顯示的那個，其他版本原本就相同的一起換
        api.MapPost("/works/{id:guid}/title", async (Guid id, TitleInput r, AppDb db, CancellationToken ct) =>
        {
            var alias = await db.WorkAliases.FirstOrDefaultAsync(a => a.WorkId == id && a.Name == r.Alias, ct);
            if (alias is null) return Results.NotFound();
            // 順序和 search_books 的代表版本相同
            var title = (await db.Database.SqlQuery<string>($"select title as \"Value\" from book where work_id = {id} order by series_id is null, created_at, id").ToListAsync(ct))[0];
            var books = await db.Books.Where(b => b.WorkId == id && b.Title == title).ToListAsync(ct);
            foreach (var b in books) b.Title = alias.Name;
            db.WorkAliases.Remove(alias);
            if (title != alias.Name && !await db.WorkAliases.AnyAsync(a => a.WorkId == id && a.Name == title, ct)) db.WorkAliases.Add(new WorkAlias { WorkId = id, Name = title });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapGet("/tags", async (AppDb db, CancellationToken ct) => Results.Ok(await db.WorkTags.GroupBy(t => t.Name)
            .Select(g => new { Name = g.Key, Count = g.Count() }).OrderByDescending(t => t.Count).ThenBy(t => t.Name).ToListAsync(ct)));

        api.MapPost("/tags/rename", async (RenameTagInput r, AppDb db, CancellationToken ct) =>
        {
            var name = TagName(r.NewName);
            if (name.Length > MaxTag) return TagTooLong();
            if (name == r.Name) return Results.NoContent();
            var old = await db.WorkTags.Where(t => t.Name == r.Name).ToListAsync(ct);
            db.WorkTags.RemoveRange(old);
            if (name != "")
            {
                var has = await db.WorkTags.Where(t => t.Name == name).Select(t => t.WorkId).ToListAsync(ct);
                db.WorkTags.AddRange(old.Where(t => !has.Contains(t.WorkId)).Select(t => new WorkTag { WorkId = t.WorkId, Name = name }));
            }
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

        api.MapPost("/import/{source}", async (string source, ImportInput r, AppDb db, CancellationToken ct) =>
        {
            if (!ImportPlatforms.TryGetValue(source, out var platform)) return Results.NotFound();
            if (r.Items.Length > MaxImport) return Results.Problem($"一次最多匯入 {MaxImport} 本", statusCode: 400);
            var payload = JsonSerializer.Serialize(Clean(r.Items));
            var result = await db.Database.SqlQuery<ImportResult>($"select * from import_books({source}, {platform}, {payload}::jsonb)").ToListAsync(ct);
            return Results.Ok(result[0]);
        });
    }

    /// <summary>有人習慣打 #，拿掉後才不會變成兩個標籤。</summary>
    private static string TagName(string? s) => (s ?? "").Trim().TrimStart('#', '＃').Trim();
    public static List<string> AliasNames(string[]? input) => [.. (input ?? []).Select(a => a.Trim()).Where(a => a != "").Distinct()];
    public static IResult TagTooLong() => Results.Problem($"標籤最多 {MaxTag} 個字", statusCode: 400);
    public static bool TryTags(string[]? input, out List<string> tags)
    {
        tags = [.. (input ?? []).Select(TagName).Where(t => t != "").Distinct()];
        return tags.All(t => t.Length <= MaxTag);
    }

    public static Task<List<SuggestionRow>> SuggestAsync(AppDb db, Guid? work, CancellationToken ct) =>
        db.Database.SqlQuery<SuggestionRow>($"select * from suggest_links({work}::uuid)").ToListAsync(ct);

    public static void SetStatus(Work work, string status, DateOnly? finishedOn = null)
    {
        work.Status = status;
        work.FinishedOn = status != "finished" ? null : finishedOn ?? work.FinishedOn ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));   // 台灣日期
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
            seriesNo = i.SeriesNo is >= 0 and < 1_000_000 ? i.SeriesNo : null,
            pubDate = i.PubDate?.Trim() ?? "",
            coverUrl = Uri.TryCreate(i.CoverUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? i.CoverUrl : null,
            status = i.Status is "reading" or "finished" ? i.Status : "unread",
            finishedOn = DateOnly.TryParseExact(i.FinishedOn, "yyyy-MM-dd", out var d) ? d.ToString("yyyy-MM-dd") : null,
        });
}
