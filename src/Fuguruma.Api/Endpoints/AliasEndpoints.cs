using Fuguruma.Api.Auth;
using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Endpoints;

/// <summary>TargetId：併到現有的人／出版社。NewName：建立新的。兩者都空：取消對應。Aliases 是自己輸入的別名，不用是書上出現過的。</summary>
public sealed record LinkInput(Guid[] NameIds, Guid? TargetId, string? NewName, string[]? Aliases);
/// <summary>GroupName 是空的：移出集團。</summary>
public sealed record GroupInput(Guid[] NameIds, string? GroupName);
/// <summary>修改現有的人、出版社或集團。只送有變動的名稱：清單只列自己藏書裡的，看不到的不能動到。</summary>
public sealed record EditInput(string? Name, Guid[]? Add, Guid[]? Remove, string[]? Aliases);

/// <summary>管理員改的是全體共用的預設值；其他人改的只影響自己（override）。</summary>
public static class AliasEndpoints
{
    public static void MapAliases(this RouteGroupBuilder api)
    {
        api.MapGet("/authors", async (AppDb db, CancellationToken ct) =>
        {
            // 只列自己藏書裡出現過的署名，和這些人的別名
            var printed = db.AuthorNamesEffective.Where(a => db.BookAuthors.Any(b => b.AuthorNameId == a.Id));
            var people = printed.Where(a => a.PersonId != null).Select(a => a.PersonId);
            // EF 比對時 null 等於 null，沒有整理過的名稱要排除，否則會互相沿用設定
            var shares = db.AuthorShares.Join(db.AuthorNamesEffective, s => s.AuthorNameId, a => a.Id, (s, a) => new { a.Id, a.PersonId, s.Shared });
            return Results.Ok(new
            {
                names = await db.AuthorNamesEffective.Where(a => printed.Any(x => x.Id == a.Id) || people.Contains(a.PersonId)).OrderBy(a => a.Name)
                    .Select(a => new { a.Id, a.Name, a.PersonId, a.IsOverride, InBooks = db.BookAuthors.Any(b => b.AuthorNameId == a.Id),
                        Shared = shares.Where(s => s.Id == a.Id || (a.PersonId != null && s.PersonId == a.PersonId)).Min(s => (int?)(s.Shared ? 1 : 0)) }).ToListAsync(ct),
                targets = await db.People.OrderBy(p => p.Name).ToListAsync(ct),
            });
        });

        api.MapPost("/authors/link", async (LinkInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            var ids = r.NameIds.Union(await AuthorAliasesAsync(db, r.Aliases, ct)).ToList();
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
            var (add, remove) = ((r.Add ?? []).Union(await AuthorAliasesAsync(db, r.Aliases, ct)).ToArray(), r.Remove ?? []);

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

        api.MapGet("/publishers", async (AppDb db, CancellationToken ct) =>
        {
            var printed = db.PublisherNamesEffective.Where(n => db.Books.Any(b => b.PublisherNameId == n.Id));
            var publishers = printed.Where(n => n.PublisherId != null).Select(n => n.PublisherId);
            var shares = db.PublisherShares.Join(db.PublisherNamesEffective, s => s.PublisherNameId, n => n.Id, (s, n) => new { n.Id, n.PublisherId, s.Shared });
            return Results.Ok(new
            {
                names = await db.PublisherNamesEffective.Where(n => printed.Any(x => x.Id == n.Id) || publishers.Contains(n.PublisherId)).OrderBy(n => n.Name)
                    .Select(n => new { n.Id, n.Name, n.PublisherId, n.IsOverride, InBooks = db.Books.Any(b => b.PublisherNameId == n.Id),
                        Shared = shares.Where(s => s.Id == n.Id || (n.PublisherId != null && s.PublisherId == n.PublisherId)).Min(s => (int?)(s.Shared ? 1 : 0)) }).ToListAsync(ct),
                targets = await db.Publishers.OrderBy(p => p.Name).ToListAsync(ct),
                groups = await db.PublisherGroups.OrderBy(g => g.Name).ToListAsync(ct),
            });
        });

        api.MapPost("/publishers/link", async (LinkInput r, AppDb db, ICurrentUser me, CancellationToken ct) =>
        {
            var ids = r.NameIds.Union(await PublisherAliasesAsync(db, r.Aliases, ct)).ToList();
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
            var (add, remove) = ((r.Add ?? []).Union(await PublisherAliasesAsync(db, r.Aliases, ct)).ToArray(), r.Remove ?? []);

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

    private static string[] Clean(string[]? names) => [.. (names ?? []).Select(n => n.Trim()).Where(n => n != "").Distinct()];

    /// <summary>別名和書上的署名放在同一張表，只是沒有書使用。已經有的就用原本那筆。</summary>
    private static async Task<List<Guid>> AuthorAliasesAsync(AppDb db, string[]? aliases, CancellationToken ct)
    {
        var names = Clean(aliases);
        if (names.Length == 0) return [];
        var rows = await db.AuthorNames.Where(a => names.Contains(a.Name)).ToListAsync(ct);
        var fresh = names.Except(rows.Select(a => a.Name)).Select(n => new AuthorName { Name = n }).ToList();
        db.AuthorNames.AddRange(fresh);
        await db.SaveChangesAsync(ct);   // 後面會從 view 讀，要先存
        return [.. rows.Concat(fresh).Select(a => a.Id)];
    }

    private static async Task<List<Guid>> PublisherAliasesAsync(AppDb db, string[]? aliases, CancellationToken ct)
    {
        var names = Clean(aliases);
        if (names.Length == 0) return [];
        var rows = await db.PublisherNames.Where(n => names.Contains(n.Name)).ToListAsync(ct);
        var fresh = names.Except(rows.Select(n => n.Name)).Select(n => new PublisherName { Name = n }).ToList();
        db.PublisherNames.AddRange(fresh);
        await db.SaveChangesAsync(ct);
        return [.. rows.Concat(fresh).Select(n => n.Id)];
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
