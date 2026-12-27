using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

/// <summary>MainName 是空的：移出主系列。有給就只當名稱用，和勾選的系列同名也沒有關係。</summary>
public sealed record SeriesGroupInput(Guid[] Ids, string? MainName);
/// <summary>Add、Remove 是直接底下的系列。AddAliases 是自己輸入的別名。</summary>
public sealed record SeriesInput(string? Name, Guid? ParentId, Guid[]? Add, Guid[]? Remove, string[]? RemoveAliases, string[]? AddAliases, string? Share);
public sealed record SeriesMergeInput(Guid[] Ids, string? Name);

/// <summary>list_series 的一列。Count 包含底下各層，Own 只算直接屬於這個系列的。</summary>
public sealed class SeriesRow
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
    public bool IsMain { get; set; }
    public long Count { get; set; }
    public long Own { get; set; }
    /// <summary>合併進來的舊名稱和自己輸入的別名。</summary>
    public string[] Aliases { get; set; } = [];
}

public static class SeriesEndpoints
{
    public static void MapSeries(this RouteGroupBuilder api)
    {
        api.MapGet("/series", async (AppDb db, CancellationToken ct) =>
        {
            var shared = await db.Series.Where(s => s.Shared != null).ToDictionaryAsync(s => s.Id, s => s.Shared, ct);
            var rows = await db.Database.SqlQuery<SeriesRow>($"select * from list_series()").ToListAsync(ct);
            return Results.Ok(rows.Select(s => new { s.Id, s.Name, s.ParentId, s.IsMain, s.Count, s.Own, s.Aliases, shared = shared.GetValueOrDefault(s.Id) }));
        });

        // 新增下一集時帶入譯者：自己同系列的書裡，不超過這一集的最後一集；都比較後面就用最前面的。不看沒有譯者的書
        api.MapGet("/series/translators", async (string? name, decimal? no, AppDb db, CancellationToken ct) =>
        {
            name = name?.Trim() ?? "";
            var rows = await (from b in db.Books
                              join s in db.Series on b.SeriesId equals s.Id
                              join a in db.BookAuthors on b.Id equals a.BookId
                              join n in db.AuthorNames on a.AuthorNameId equals n.Id
                              where a.Role == "譯" && (s.Name == name || db.SeriesAliases.Any(x => x.SeriesId == s.Id && x.Name == name))
                              orderby a.Position
                              select new { b.Id, b.Title, b.SeriesNo, Name = n.Name }).ToListAsync(ct);
            var from = rows.GroupBy(r => (r.Id, r.Title, r.SeriesNo))
                .OrderBy(g => no is null || g.Key.SeriesNo <= no ? 0 : g.Key.SeriesNo > no ? 1 : 2)
                .ThenBy(g => g.Key.SeriesNo > no ? g.Key.SeriesNo : -g.Key.SeriesNo ?? 0).ThenByDescending(g => g.Key.Id).FirstOrDefault();
            return Results.Ok(new { title = from?.Key.Title, no = from?.Key.SeriesNo, names = from?.Select(r => r.Name) ?? [] });
        });

        api.MapPost("/series/group", async (SeriesGroupInput r, AppDb db, CancellationToken ct) =>
        {
            var all = await db.Series.ToDictionaryAsync(s => s.Id, ct);
            var picked = r.Ids.Distinct().Where(all.ContainsKey).Select(id => all[id]).ToList();
            if (r.MainName?.Trim() is not { Length: > 0 } name)
                foreach (var s in picked) s.ParentId = null;
            else
            {
                var main = all.Values.FirstOrDefault(s => s.IsMain && s.Name == name);
                if (picked.All(s => s == main || (main is null && s.Name == name))) return Results.Problem("除了主系列，還要再選至少一個系列", statusCode: 400);
                if (all.Values.FirstOrDefault(s => !s.IsMain && s.Name == name) is { } same) main = await MainAsync(db, all, same, ct);
                else if (main is null) { db.Series.Add(main = new Series { Name = name, IsMain = true }); all[main.Id] = main; }
                foreach (var s in picked.Where(s => s != main))
                {
                    if (IsAbove(all, s, main)) main.ParentId = s.ParentId;   // 上下對調：主系列先移到原本上層的位置
                    s.ParentId = main.Id;
                }
            }
            RemoveEmpty(db, all);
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
            if (!SharingEndpoints.TryShare(r.Share, out var share)) return SharingEndpoints.Invalid();
            if (r.ParentId is { } parent && !all.ContainsKey(parent)) return Results.Problem("找不到上層系列", statusCode: 400);
            if (r.ParentId == id) return Results.Problem("上層系列不能同時在底下", statusCode: 400);
            var typed = (r.AddAliases ?? []).Select(a => a.Trim()).Where(a => a != "" && a != name).Distinct().ToList();
            var used = await db.SeriesAliases.Where(a => typed.Contains(a.Name)).ToListAsync(ct);

            // 名稱被沒有書的系列占住時，直接接收過來，它的別名也一起
            var emptied = new List<Guid>();
            foreach (var same in all.Values.Where(s => s != series && ((s.Name == name && s.IsMain == series.IsMain) || (typed.Contains(s.Name) && !s.IsMain))).ToList())
            {
                if (same.IsMain || same.Id == r.ParentId || (r.Add ?? []).Contains(same.Id) || await db.Books.AnyAsync(b => b.SeriesId == same.Id, ct))
                    return Results.Problem($"已經有「{same.Name}」這個系列，要放在一起請勾選兩個系列後合併", statusCode: 409);
                emptied.Add(same.Id);
            }
            if (used.FirstOrDefault(a => a.SeriesId != id && !emptied.Contains(a.SeriesId)) is { } taken)
                return Results.Problem($"「{taken.Name}」已經是「{all[taken.SeriesId].Name}」的別名", statusCode: 409);
            foreach (var x in emptied) all.Remove(x);

            series.Name = name;
            if (r.Share is not null) series.Shared = share;
            if (r.ParentId != series.ParentId) series.ParentId = r.ParentId is { } p ? (await MainAsync(db, all, all[p], ct)).Id : null;
            foreach (var s in (r.Remove ?? []).Where(all.ContainsKey).Select(x => all[x]).Where(s => s.ParentId == id)) s.ParentId = null;
            var add = (r.Add ?? []).Where(all.ContainsKey).Select(x => all[x]).ToList();
            var main = add.Count > 0 ? await MainAsync(db, all, series, ct) : series;
            foreach (var s in add) s.ParentId = main.Id;
            var aliases = r.RemoveAliases ?? [];
            db.SeriesAliases.RemoveRange(await db.SeriesAliases.Where(a => a.SeriesId == id && aliases.Contains(a.Name)).ToListAsync(ct));
            // 改動的關係都連著這個系列或它的主系列，所以繞成一圈的話一定會經過其中一個
            if (IsAbove(all, series, series) || IsAbove(all, main, main)) return Results.Problem("上層系列不能同時在底下", statusCode: 400);
            RemoveEmpty(db, all);
            if (all.ContainsKey(id)) db.SeriesAliases.AddRange(typed.Except(used.Select(a => a.Name)).Select(a => new SeriesAlias { Name = a, SeriesId = id }));
            if (emptied.Count > 0)
            {
                await db.SeriesAliases.Where(a => emptied.Contains(a.SeriesId)).ExecuteUpdateAsync(a => a.SetProperty(x => x.SeriesId, id), ct);
                await db.Series.Where(s => emptied.Contains(s.Id)).ExecuteDeleteAsync(ct);
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapDelete("/series/{id:guid}", async (Guid id, AppDb db, CancellationToken ct) =>
        {
            var all = await db.Series.ToDictionaryAsync(s => s.Id, ct);
            if (!all.Remove(id, out var series)) return Results.NotFound();
            if (all.Values.Any(s => s.ParentId == id) || await db.Books.AnyAsync(b => b.SeriesId == id, ct)) return Results.Problem("這個系列還有書，不能刪除", statusCode: 409);
            db.Series.Remove(series);
            RemoveEmpty(db, all);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>底下要放別的系列時用的主系列。有書的系列不會自己變成主系列，而是另外建立同名的，自己也放在底下。</summary>
    private static async Task<Series> MainAsync(AppDb db, Dictionary<Guid, Series> all, Series s, CancellationToken ct)
    {
        if (s.IsMain) return s;
        var main = all.Values.FirstOrDefault(m => m.IsMain && m.Name == s.Name);
        if (main is null)
        {
            if (!await db.Books.AnyAsync(b => b.SeriesId == s.Id, ct)) { s.IsMain = true; return s; }
            db.Series.Add(main = new Series { Name = s.Name, ParentId = s.ParentId, IsMain = true });
            all[main.Id] = main;
            s.ParentId = main.Id;
        }
        s.ParentId ??= main.Id;
        return main;
    }

    /// <summary>底下沒有系列的主系列就不留著。</summary>
    private static void RemoveEmpty(AppDb db, Dictionary<Guid, Series> all)
    {
        while (all.Values.FirstOrDefault(m => m.IsMain && all.Values.All(s => s.ParentId != m.Id)) is { } empty)
        {
            all.Remove(empty.Id);
            db.Series.Remove(empty);
        }
    }

    private static bool IsAbove(Dictionary<Guid, Series> all, Series upper, Series lower)
    {
        var seen = new HashSet<Guid>();
        for (var at = lower.ParentId; at is { } id && seen.Add(id) && all.TryGetValue(id, out var s); at = s.ParentId)
            if (id == upper.Id) return true;
        return false;
    }
}
