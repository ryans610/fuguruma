using Fuguruma.Api.Auth;
using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

/// <summary>TargetId：併到現有的人／出版社。NewName：建立新的。兩者都空：取消對應。</summary>
public sealed record LinkInput(Guid[] NameIds, Guid? TargetId, string? NewName);
/// <summary>GroupName 是空的：移出集團。</summary>
public sealed record GroupInput(Guid[] NameIds, string? GroupName);

/// <summary>管理員改的是全體共用的預設值；其他人改的只影響自己（override）。</summary>
public static class AliasEndpoints
{
    public static void MapAliases(this RouteGroupBuilder api)
    {
        api.MapGet("/authors", async (AppDb db, CancellationToken ct) => Results.Ok(new
        {
            // 只列自己藏書裡出現過的署名
            names = await db.AuthorNamesEffective.Where(a => db.BookAuthors.Any(b => b.AuthorNameId == a.Id)).OrderBy(a => a.Name).ToListAsync(ct),
            targets = await db.People.OrderBy(p => p.Name).ToListAsync(ct),
        }));

        api.MapPost("/authors/link", async (LinkInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            var ids = r.NameIds.Distinct().ToList();
            var target = r.TargetId;
            if (target is null && r.NewName?.Trim() is { Length: > 0 } name)
            {
                var p = new Person { Name = name };
                db.People.Add(p);
                target = p.Id;
            }
            if (me.IsAdmin)
                foreach (var a in await db.AuthorNames.Where(a => ids.Contains(a.Id)).ToListAsync(ct)) a.PersonId = target;
            else
            {
                db.AuthorNameOverrides.RemoveRange(await db.AuthorNameOverrides.Where(o => ids.Contains(o.AuthorNameId)).ToListAsync(ct));
                await db.SaveChangesAsync(ct);
                if (target is { } t) db.AuthorNameOverrides.AddRange(ids.Select(id => new AuthorNameOverride { AuthorNameId = id, PersonId = t }));
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapGet("/publishers", async (AppDb db, CancellationToken ct) => Results.Ok(new
        {
            names = await db.PublisherNamesEffective.Where(n => db.Books.Any(b => b.PublisherNameId == n.Id)).OrderBy(n => n.Name).ToListAsync(ct),
            targets = await db.Publishers.OrderBy(p => p.Name).ToListAsync(ct),
            groups = await db.PublisherGroups.OrderBy(g => g.Name).ToListAsync(ct),
        }));

        api.MapPost("/publishers/link", async (LinkInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            var ids = r.NameIds.Distinct().ToList();
            var target = r.TargetId;
            if (target is null && r.NewName?.Trim() is { Length: > 0 } name)
            {
                var p = new Publisher { Name = name };
                db.Publishers.Add(p);
                target = p.Id;
            }
            if (me.IsAdmin)
                foreach (var n in await db.PublisherNames.Where(n => ids.Contains(n.Id)).ToListAsync(ct)) n.PublisherId = target;
            else
            {
                db.PublisherNameOverrides.RemoveRange(await db.PublisherNameOverrides.Where(o => ids.Contains(o.PublisherNameId)).ToListAsync(ct));
                await db.SaveChangesAsync(ct);
                if (target is { } t) db.PublisherNameOverrides.AddRange(ids.Select(id => new PublisherNameOverride { PublisherNameId = id, PublisherId = t }));
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPost("/publishers/group", async (GroupInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            if (!me.IsAdmin) return Results.Problem("只有管理員能設定集團", statusCode: 403);
            var ids = r.NameIds.Distinct().ToList();
            var names = await db.PublisherNames.Where(n => ids.Contains(n.Id)).ToListAsync(ct);
            PublisherGroup? group = null;
            if (r.GroupName?.Trim() is { Length: > 0 } name)
            {
                group = await db.PublisherGroups.FirstOrDefaultAsync(g => g.Name == name, ct);
                if (group is null) db.PublisherGroups.Add(group = new PublisherGroup { Name = name });
            }

            var linked = names.Where(n => n.PublisherId is not null).Select(n => n.PublisherId!.Value).ToList();
            var publishers = await db.Publishers.Where(p => linked.Contains(p.Id)).ToListAsync(ct);
            // 集團掛在出版社上，還沒對應的名稱要先有出版社；移出集團時不需要
            var free = group is null ? [] : names.Where(n => n.PublisherId is null).ToList();
            var freeNames = free.Select(n => n.Name).ToList();
            var sameName = await db.Publishers.Where(p => freeNames.Contains(p.Name)).ToListAsync(ct);
            foreach (var n in free)
            {
                var p = sameName.FirstOrDefault(p => p.Name == n.Name);
                if (p is null) db.Publishers.Add(p = new Publisher { Name = n.Name });
                n.PublisherId = p.Id;
                publishers.Add(p);
            }
            foreach (var p in publishers) p.GroupId = group?.Id;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }
}
