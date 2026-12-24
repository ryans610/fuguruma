using Fuguruma.Api.Auth;
using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

/// <summary>TargetId：併到現有的人／出版社。NewName：建立新的。兩者都空：取消對應。</summary>
public sealed record LinkInput(Guid[] NameIds, Guid? TargetId, string? NewName);
/// <summary>GroupName 是空的：移出集團。</summary>
public sealed record GroupInput(Guid[] NameIds, string? GroupName);
/// <summary>修改現有的人、出版社或集團。只送有變動的名稱：清單只列自己藏書裡的，看不到的不能動到。</summary>
public sealed record EditInput(string? Name, Guid[]? Add, Guid[]? Remove);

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

        api.MapPut("/authors/{id:guid}", async (Guid id, EditInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            if (r.Name?.Trim() is not { Length: > 0 } name) return Results.Problem("名稱不能空白", statusCode: 400);
            var person = await db.People.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (person is null) return Results.NotFound();
            var (add, remove) = (r.Add ?? [], r.Remove ?? []);

            // 改成別人已經在用的名稱，就併過去
            var target = name == person.Name ? person : await db.People.FirstOrDefaultAsync(p => p.Name == name, ct);
            if (me.IsAdmin)
            {
                if (target is null) (target = person).Name = name;
                foreach (var a in await db.AuthorNames.Where(a => a.PersonId == id || add.Contains(a.Id)).ToListAsync(ct))
                    a.PersonId = remove.Contains(a.Id) ? null : target.Id;
            }
            else
            {
                if (target is null) db.People.Add(target = new Person { Name = name });
                var ids = await db.AuthorNamesEffective.Where(a => a.PersonId == id || add.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
                var overrides = await db.AuthorNameOverrides.Where(o => ids.Contains(o.AuthorNameId)).ToDictionaryAsync(o => o.AuthorNameId, ct);
                foreach (var a in await db.AuthorNames.Where(a => ids.Contains(a.Id)).ToListAsync(ct))
                {
                    var own = target.Id;
                    if (remove.Contains(a.Id))
                    {
                        // 共用預設值就是這個人時，要指到只代表自己的人才拿得掉
                        own = a.PersonId ?? Guid.Empty;
                        if (own == id)
                        {
                            var self = await db.People.FirstOrDefaultAsync(p => p.Name == a.Name && p.Id != id, ct);
                            if (self is null) db.People.Add(self = new Person { Name = a.Name });
                            own = self.Id;
                        }
                    }
                    var old = overrides.GetValueOrDefault(a.Id);
                    if (own == (a.PersonId ?? Guid.Empty)) { if (old is not null) db.AuthorNameOverrides.Remove(old); }
                    else if (old is not null) old.PersonId = own;
                    else db.AuthorNameOverrides.Add(new AuthorNameOverride { AuthorNameId = a.Id, PersonId = own });
                }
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

        api.MapPut("/publishers/{id:guid}", async (Guid id, EditInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            if (r.Name?.Trim() is not { Length: > 0 } name) return Results.Problem("名稱不能空白", statusCode: 400);
            var publisher = await db.Publishers.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (publisher is null) return Results.NotFound();
            var (add, remove) = (r.Add ?? [], r.Remove ?? []);

            var target = name == publisher.Name ? publisher : await db.Publishers.FirstOrDefaultAsync(p => p.Name == name, ct);
            if (me.IsAdmin)
            {
                if (target is null) (target = publisher).Name = name;
                target.GroupId ??= publisher.GroupId;   // 併過去時不要弄丟集團
                foreach (var n in await db.PublisherNames.Where(n => n.PublisherId == id || add.Contains(n.Id)).ToListAsync(ct))
                    n.PublisherId = remove.Contains(n.Id) ? null : target.Id;
            }
            else
            {
                if (target is null) db.Publishers.Add(target = new Publisher { Name = name, GroupId = publisher.GroupId });
                var ids = await db.PublisherNamesEffective.Where(n => n.PublisherId == id || add.Contains(n.Id)).Select(n => n.Id).ToListAsync(ct);
                var overrides = await db.PublisherNameOverrides.Where(o => ids.Contains(o.PublisherNameId)).ToDictionaryAsync(o => o.PublisherNameId, ct);
                foreach (var n in await db.PublisherNames.Where(n => ids.Contains(n.Id)).ToListAsync(ct))
                {
                    var own = target.Id;
                    if (remove.Contains(n.Id))
                    {
                        own = n.PublisherId ?? Guid.Empty;
                        if (own == id)
                        {
                            var self = await db.Publishers.FirstOrDefaultAsync(p => p.Name == n.Name && p.Id != id, ct);
                            if (self is null) db.Publishers.Add(self = new Publisher { Name = n.Name });
                            own = self.Id;
                        }
                    }
                    var old = overrides.GetValueOrDefault(n.Id);
                    if (own == (n.PublisherId ?? Guid.Empty)) { if (old is not null) db.PublisherNameOverrides.Remove(old); }
                    else if (old is not null) old.PublisherId = own;
                    else db.PublisherNameOverrides.Add(new PublisherNameOverride { PublisherNameId = n.Id, PublisherId = own });
                }
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPost("/publishers/group", async (GroupInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            if (!me.IsAdmin) return Results.Problem("只有管理員能設定集團", statusCode: 403);
            PublisherGroup? group = null;
            if (r.GroupName?.Trim() is { Length: > 0 } name)
            {
                group = await db.PublisherGroups.FirstOrDefaultAsync(g => g.Name == name, ct);
                if (group is null) db.PublisherGroups.Add(group = new PublisherGroup { Name = name });
            }
            await SetGroupAsync(db, r.NameIds, group, ct);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPut("/publishers/groups/{id:guid}", async (Guid id, EditInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            if (!me.IsAdmin) return Results.Problem("只有管理員能設定集團", statusCode: 403);
            if (r.Name?.Trim() is not { Length: > 0 } name) return Results.Problem("名稱不能空白", statusCode: 400);
            var group = await db.PublisherGroups.FirstOrDefaultAsync(g => g.Id == id, ct);
            if (group is null) return Results.NotFound();
            if (await db.PublisherGroups.FirstOrDefaultAsync(g => g.Name == name && g.Id != id, ct) is { } other)
            {
                foreach (var p in await db.Publishers.Where(p => p.GroupId == id).ToListAsync(ct)) p.GroupId = other.Id;
                db.PublisherGroups.Remove(group);
                group = other;
            }
            else group.Name = name;
            await SetGroupAsync(db, r.Add ?? [], group, ct);
            await SetGroupAsync(db, r.Remove ?? [], null, ct);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>集團掛在出版社上。group 是 null 就移出集團。呼叫端負責儲存。</summary>
    private static async Task SetGroupAsync(AppDb db, Guid[] nameIds, PublisherGroup? group, CancellationToken ct)
    {
        var ids = nameIds.Distinct().ToList();
        var names = await db.PublisherNames.Where(n => ids.Contains(n.Id)).ToListAsync(ct);
        var linked = names.Where(n => n.PublisherId is not null).Select(n => n.PublisherId!.Value).ToList();
        var publishers = await db.Publishers.Where(p => linked.Contains(p.Id)).ToListAsync(ct);
        // 還沒對應的名稱要先有出版社；移出集團時不需要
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
    }
}
