using Fuguruma.Api.Auth;
using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

/// <summary>TargetId：併到現有的人／出版社。NewName：建立新的。兩者都空：取消對應。</summary>
public sealed record LinkInput(Guid[] NameIds, Guid? TargetId, string? NewName);
public sealed record GroupInput(string? GroupName);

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

        api.MapPut("/publishers/{id:guid}/group", async (Guid id, GroupInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            if (!me.IsAdmin) return Results.Problem("只有管理員能設定集團", statusCode: 403);
            var pub = await db.Publishers.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (pub is null) return Results.NotFound();
            if (r.GroupName?.Trim() is not { Length: > 0 } name) pub.GroupId = null;
            else
            {
                var g = await db.PublisherGroups.FirstOrDefaultAsync(g => g.Name == name, ct);
                if (g is null) db.PublisherGroups.Add(g = new PublisherGroup { Name = name });
                pub.GroupId = g.Id;
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }
}
