using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

/// <summary>MainName 是空的：移出主系列。</summary>
public sealed record SeriesGroupInput(Guid[] Ids, string? MainName);
/// <summary>Add、Remove 是直接底下的系列。</summary>
public sealed record SeriesInput(string? Name, Guid? ParentId, Guid[]? Add, Guid[]? Remove, string[]? RemoveAliases);
public sealed record SeriesMergeInput(Guid[] Ids, string? Name);

/// <summary>list_series 的一列。Count 包含底下各層，Own 只算直接屬於這個系列的。</summary>
public sealed class SeriesRow
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
    public long Count { get; set; }
    public long Own { get; set; }
    /// <summary>合併進來的舊名稱。</summary>
    public string[] Aliases { get; set; } = [];
}

public static class SeriesEndpoints
{
    public static void MapSeries(this RouteGroupBuilder api)
    {
        api.MapGet("/series", async (AppDb db, CancellationToken ct) =>
            Results.Ok(await db.Database.SqlQuery<SeriesRow>($"select * from list_series()").ToListAsync(ct)));

        api.MapPost("/series/group", async (SeriesGroupInput r, AppDb db, CancellationToken ct) =>
        {
            var all = await db.Series.ToDictionaryAsync(s => s.Id, ct);
            var picked = r.Ids.Distinct().Where(all.ContainsKey).Select(id => all[id]).ToList();
            if (r.MainName?.Trim() is not { Length: > 0 } name)
                foreach (var s in picked) s.ParentId = null;
            else
            {
                var main = all.Values.FirstOrDefault(s => s.Name == name);
                if (main is null) { db.Series.Add(main = new Series { Name = name }); all[main.Id] = main; }
                if (picked.All(s => s == main)) return Results.Problem("除了主系列，還要再選至少一個系列", statusCode: 400);
                foreach (var s in picked.Where(s => s != main))
                {
                    if (IsAbove(all, s, main)) main.ParentId = s.ParentId;   // 上下對調：主系列先移到原本上層的位置
                    s.ParentId = main.Id;
                }
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPost("/series/merge", async (SeriesMergeInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Name?.Trim() is not { Length: > 0 } name) return Results.Problem("名稱不能空白", statusCode: 400);
            var ids = r.Ids.Distinct().ToArray();
            var picked = await db.Series.Where(s => ids.Contains(s.Id)).Select(s => s.Name).ToListAsync(ct);
            var others = picked.Count(n => n != name);
            if (others == 0 || (others == 1 && picked.Count == 1 && !await db.Series.AnyAsync(s => s.Name == name, ct)))
                return Results.Problem("至少要選兩個系列", statusCode: 400);
            await db.Database.ExecuteSqlAsync($"select merge_series({ids}, {name})", ct);
            return Results.NoContent();
        });

        api.MapPut("/series/{id:guid}", async (Guid id, SeriesInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Name?.Trim() is not { Length: > 0 } name) return Results.Problem("名稱不能空白", statusCode: 400);
            var all = await db.Series.ToDictionaryAsync(s => s.Id, ct);
            if (!all.TryGetValue(id, out var series)) return Results.NotFound();
            if (r.ParentId is { } parent && !all.ContainsKey(parent)) return Results.Problem("找不到上層系列", statusCode: 400);
            if (all.Values.Any(s => s.Name == name && s != series)) return Results.Problem($"已經有「{name}」這個系列", statusCode: 409);
            series.Name = name;
            series.ParentId = r.ParentId;
            foreach (var s in (r.Remove ?? []).Where(all.ContainsKey).Select(x => all[x]).Where(s => s.ParentId == id)) s.ParentId = null;
            foreach (var s in (r.Add ?? []).Where(all.ContainsKey).Select(x => all[x])) s.ParentId = id;
            var aliases = r.RemoveAliases ?? [];
            db.SeriesAliases.RemoveRange(await db.SeriesAliases.Where(a => a.SeriesId == id && aliases.Contains(a.Name)).ToListAsync(ct));
            // 改動的關係都連著這個系列，所以繞成一圈的話一定會經過它
            if (IsAbove(all, series, series)) return Results.Problem("上層系列不能同時在底下", statusCode: 400);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static bool IsAbove(Dictionary<Guid, Series> all, Series upper, Series lower)
    {
        var seen = new HashSet<Guid>();
        for (var at = lower.ParentId; at is { } id && seen.Add(id) && all.TryGetValue(id, out var s); at = s.ParentId)
            if (id == upper.Id) return true;
        return false;
    }
}
