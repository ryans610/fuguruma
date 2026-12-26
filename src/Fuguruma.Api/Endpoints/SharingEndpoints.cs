using Fuguruma.Api.Auth;
using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

/// <summary>Share：open、closed，或 default（拿掉設定）。沒有送就不變，舊的前端才不會把設定清掉。</summary>
public sealed record ShareInput(string? Share);
public sealed record DisplayNameInput(string? Name);
public sealed record NamesShareInput(Guid[] NameIds, string? Share);

public sealed class PeerRow
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string[] Groups { get; set; } = [];
}

/// <summary>開放給群組的設定。別人的書由 008 的 SQL 函式讀取，群組由資料庫擁有者設定。</summary>
public static class SharingEndpoints
{
    public static void MapSharing(this RouteGroupBuilder api)
    {
        api.MapGet("/sharing", async (AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            var user = await db.Users.Where(u => u.Id == me.Id).Select(u => new { u.DisplayName, u.ShareDefault }).FirstOrDefaultAsync(ct);
            return Results.Ok(new
            {
                name = user?.DisplayName ?? "",
                shared = user?.ShareDefault ?? false,
                peers = await db.Database.SqlQuery<PeerRow>($"select * from group_peers()").ToListAsync(ct),
            });
        });

        api.MapPut("/sharing/name", async (DisplayNameInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            // 有 @ 的會被 member_name() 當成信箱，不給別人看
            if (r.Name?.Trim() is not { Length: > 0 and <= 20 } name || name.Contains('@')) return Results.Problem("顯示名稱要 1 到 20 個字，不能有 @", statusCode: 400);
            await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, name), ct);
            return Results.NoContent();
        });

        api.MapPut("/sharing", async (ShareInput r, AppDb db, CancellationToken ct) =>
        {
            if (!TryShare(r.Share, out var shared) || shared is null) return Invalid();
            await db.Database.ExecuteSqlAsync($"select set_share_default({shared.Value})", ct);
            return Results.NoContent();
        });

        api.MapPut("/works/{id:guid}/share", async (Guid id, ShareInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Share is null || !TryShare(r.Share, out var shared)) return Invalid();
            var work = await db.Works.FirstOrDefaultAsync(w => w.Id == id, ct);
            if (work is null) return Results.NotFound();
            work.Shared = shared;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPut("/authors/share", async (NamesShareInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Share is null || !TryShare(r.Share, out var shared)) return Invalid();
            // 同一人的每個署名都存，之後拆開也還留著
            var people = db.AuthorNamesEffective.Where(a => r.NameIds.Contains(a.Id) && a.PersonId != null).Select(a => a.PersonId);
            var ids = await db.AuthorNamesEffective.Where(a => r.NameIds.Contains(a.Id) || people.Contains(a.PersonId)).Select(a => a.Id).ToListAsync(ct);
            var old = await db.AuthorShares.Where(s => ids.Contains(s.AuthorNameId)).ToListAsync(ct);
            if (shared is not { } value) db.AuthorShares.RemoveRange(old);
            else
            {
                foreach (var s in old) s.Shared = value;
                db.AuthorShares.AddRange(ids.Except(old.Select(s => s.AuthorNameId)).Select(n => new AuthorShare { AuthorNameId = n, Shared = value }));
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPut("/publishers/share", async (NamesShareInput r, AppDb db, CancellationToken ct) =>
        {
            if (r.Share is null || !TryShare(r.Share, out var shared)) return Invalid();
            var publishers = db.PublisherNamesEffective.Where(n => r.NameIds.Contains(n.Id) && n.PublisherId != null).Select(n => n.PublisherId);
            var ids = await db.PublisherNamesEffective.Where(n => r.NameIds.Contains(n.Id) || publishers.Contains(n.PublisherId)).Select(n => n.Id).ToListAsync(ct);
            var old = await db.PublisherShares.Where(s => ids.Contains(s.PublisherNameId)).ToListAsync(ct);
            if (shared is not { } value) db.PublisherShares.RemoveRange(old);
            else
            {
                foreach (var s in old) s.Shared = value;
                db.PublisherShares.AddRange(ids.Except(old.Select(s => s.PublisherNameId)).Select(n => new PublisherShare { PublisherNameId = n, Shared = value }));
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    public static IResult Invalid() => Results.Problem("開放設定不正確", statusCode: 400);
    public static bool TryShare(string? share, out bool? shared)
    {
        shared = share switch { "open" => true, "closed" => false, _ => null };
        return share is null or "open" or "closed" or "default";
    }
}
