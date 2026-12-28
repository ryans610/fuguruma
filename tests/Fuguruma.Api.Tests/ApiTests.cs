using System.Net;
using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Fuguruma.Api.Tests;

public sealed class ApiTests(ApiFixture api)
{
    private static int _nextIsbn = Random.Shared.Next(100_000_000, 900_000_000);

    /// <summary>作者、出版社是全體共用的，名稱加上尾碼，測試之間才不會互相影響。</summary>
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private static string NewIsbn()
    {
        var body = "978" + Interlocked.Increment(ref _nextIsbn);
        return Enumerable.Range(0, 10).Select(d => body + d).First(s => Isbn.TryNormalize(s, out _));
    }

    private object Book(string title, string? isbn = null, string kind = "paper", string author = "筆名甲", string publisher = "青空", string? series = null,
        decimal? no = null, string? status = null) =>
        new { isbn, title, authors = new[] { new { name = author + _tag, role = "著" }, new { name = "譯者" + _tag, role = "譯" } }, publisher = publisher + _tag, series, seriesNo = no, kind, status };

    private static Guid Id(JsonElement e, string name) => e.GetProperty(name).GetGuid();
    private static string[] Titles(JsonElement books) => [.. books.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("title").GetString()!)];
    private static JsonElement Named(JsonElement list, string name) => list.EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);

    // ── 隔離 ──

    public static TheoryData<string, string> Protected => new()
    {
        { "GET", "/api/me" }, { "GET", "/api/books" }, { "POST", "/api/books" }, { "DELETE", $"/api/books/{Guid.Empty}" }, { "POST", $"/api/books/{Guid.Empty}/split" },
        { "GET", "/api/series" }, { "GET", "/api/translators" }, { "POST", "/api/translators" }, { "GET", "/api/lookup/9780306406157" }, { "GET", "/api/similar/9780306406157" }, { "PUT", $"/api/works/{Guid.Empty}/status" }, { "POST", "/api/works/link" },
        { "GET", "/api/works/suggestions" }, { "POST", "/api/import/readmoo" }, { "GET", "/api/authors" }, { "POST", "/api/authors/link" },
        { "GET", $"/api/works/{Guid.Empty}" }, { "POST", "/api/series/group" }, { "PUT", $"/api/series/{Guid.Empty}" },
        { "PUT", $"/api/books/{Guid.Empty}" }, { "POST", "/api/series/merge" }, { "PUT", $"/api/works/{Guid.Empty}/tags" }, { "GET", "/api/tags" }, { "POST", "/api/tags/rename" },
        { "PUT", $"/api/authors/{Guid.Empty}" }, { "PUT", $"/api/publishers/{Guid.Empty}" }, { "PUT", $"/api/publishers/groups/{Guid.Empty}" },
        { "DELETE", $"/api/series/{Guid.Empty}" }, { "GET", "/api/publishers" }, { "POST", "/api/publishers/link" }, { "POST", "/api/publishers/group" },
        { "GET", "/api/sharing" }, { "PUT", "/api/sharing" }, { "PUT", "/api/sharing/name" }, { "PUT", $"/api/works/{Guid.Empty}/share" }, { "PUT", "/api/authors/share" }, { "PUT", $"/api/works/{Guid.Empty}/aliases" },
        { "PUT", "/api/publishers/share" }, { "POST", $"/api/works/{Guid.Empty}/title" }, { "GET", $"/api/covers/{Guid.Empty}" }, { "PUT", $"/api/books/{Guid.Empty}/cover" }, { "PUT", $"/api/books/{Guid.Empty}/main-cover" }, { "PUT", $"/api/copies/{Guid.Empty}/cover" }, { "DELETE", $"/api/copies/{Guid.Empty}/cover" }, { "PUT", $"/api/copies/{Guid.Empty}/main-cover" }, { "DELETE", $"/api/books/{Guid.Empty}/cover" },
    };

    [Theory, MemberData(nameof(Protected))]
    public async Task 沒登入一律401(string method, string url)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), url);
        using var res = await api.App.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal("hash.123", Assert.Single(res.Headers.GetValues("X-Version")));   // 前端登入前就要知道 API 是不是新版
    }

    [Fact]
    public async Task 兩個使用者互相看不到也改不到()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        var isbn = NewIsbn();
        var one = await a.Post("/api/books", Book("甲的書", isbn, series: "甲的系列", status: "finished"));
        var two = await a.Post("/api/books", Book("甲的書：二版"));
        Assert.Single(one.GetProperty("similar").EnumerateArray().Concat(two.GetProperty("similar").EnumerateArray()));
        Assert.Single((await a.Get("/api/works/suggestions")).EnumerateArray());
        await a.Post("/api/import/readmoo", new { items = new[] { new { externalId = "a1", title = "甲匯入的書" } } });

        // 讀取
        Assert.Equal(0, (await b.Get("/api/books")).GetProperty("total").GetInt64());
        Assert.Empty((await b.Get("/api/series")).EnumerateArray());
        Assert.Empty((await b.Get("/api/works/suggestions")).EnumerateArray());
        Assert.Empty((await b.Get("/api/authors")).GetProperty("names").EnumerateArray());
        Assert.Empty((await b.Get("/api/publishers")).GetProperty("names").EnumerateArray());
        var lookup = await b.Get($"/api/lookup/{isbn}");
        Assert.Equal(JsonValueKind.Null, lookup.GetProperty("owned").ValueKind);
        Assert.Empty(lookup.GetProperty("ownedKinds").EnumerateArray());

        // 寫入
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Get, $"/api/works/{Id(one, "workId")}"));
        var hers = Id(Named(await a.Get("/api/series"), "甲的系列"), "id");
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Put, $"/api/series/{hers}", new { name = "乙改的" }));
        await b.Post("/api/series/group", new { ids = new[] { hers }, mainName = "" });
        Assert.Equal(HttpStatusCode.BadRequest, await b.Status(HttpMethod.Post, "/api/series/group", new { ids = new[] { hers }, mainName = "乙的主系列" }));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Put, $"/api/works/{Id(one, "workId")}/status", new { status = "unread" }));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Delete, $"/api/books/{Id(one, "id")}"));
        await b.Post("/api/works/link", new { workIds = new[] { Id(one, "workId"), Id(two, "workId") } });
        await b.Post($"/api/books/{Id(one, "id")}/split", new { });

        Assert.Equal(HttpStatusCode.NoContent, await a.Status(HttpMethod.Put, $"/api/works/{Id(one, "workId")}/tags", new { tags = new[] { "甲的標籤" } }));
        Assert.Empty((await b.Get("/api/tags")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Put, $"/api/works/{Id(one, "workId")}/tags", new { tags = new[] { "乙貼的" } }));
        await b.Post("/api/tags/rename", new { name = "甲的標籤", newName = "" });
        Assert.Equal(HttpStatusCode.BadRequest, await b.Status(HttpMethod.Post, "/api/series/merge", new { ids = new[] { hers, Guid.NewGuid() }, name = "乙合併的" }));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Put, $"/api/books/{Id(one, "id")}", new { title = "乙改的", copies = new[] { new { kind = "paper" } } }));
        Assert.Equal("甲的標籤", Assert.Single((await a.Get("/api/tags")).EnumerateArray()).GetProperty("name").GetString());

        // 同一個 ISBN、系列、讀墨編號，在乙這邊都是新的
        Assert.True((await b.Post("/api/books", Book("乙的書", isbn, series: "甲的系列"))).GetProperty("isNew").GetBoolean());
        var imported = await b.Post("/api/import/readmoo", new { items = new[] { new { externalId = "a1", title = "乙匯入的書" } } });
        Assert.Equal(1, imported.GetProperty("added").GetInt32());

        var mine = await a.Get("/api/books");
        Assert.Equal(["甲匯入的書", "甲的書", "甲的書：二版"], Titles(mine).Order(StringComparer.Ordinal));
        Assert.Equal("finished", mine.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("title").GetString() == "甲的書").GetProperty("status").GetString());
        Assert.Equal(["乙匯入的書", "乙的書"], Titles(await b.Get("/api/books")).Order(StringComparer.Ordinal));
    }

    // ── 群組開放 ──

    private async Task Group(params TestUser[] members)
    {
        var id = Guid.NewGuid();
        await api.ExecuteAsync($"insert into user_group (id, name) values ('{id}', '群組{id:N}')");
        foreach (var m in members) await api.ExecuteAsync($"insert into user_group_member values ('{id}', '{m.Id}')");
    }
    private static async Task Ok(TestUser u, string url, object body, HttpMethod? method = null) =>
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(method ?? HttpMethod.Put, url, body));
    private static async Task<string[]> Peer(TestUser viewer, TestUser owner) => [.. Titles(await viewer.Get($"/api/books?owner={owner.Id}")).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task 一個人可以在很多個群組而且只看得到共同群組的人()
    {
        var (a, b, c, d) = (await api.UserAsync(), await api.UserAsync(), await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        await Group(b, c);
        foreach (var (u, title) in new[] { (a, "甲"), (b, "乙"), (c, "丙"), (d, "丁") })
        {
            await Ok(u, "/api/sharing", new { share = "open" });
            await u.Post("/api/books", Book(title + "的書"));
        }
        static async Task<Guid[]> Peers(TestUser u) => [.. (await u.Get("/api/sharing")).GetProperty("peers").EnumerateArray().Select(p => Id(p, "id")).Order()];
        Assert.Equal([b.Id], await Peers(a));
        Assert.Equal(new[] { a.Id, c.Id }.Order(), await Peers(b));
        Assert.Empty(await Peers(d));

        async Task<string[]> All(TestUser u) => [.. Titles(await u.Get("/api/books?owner=all")).Order(StringComparer.Ordinal)];
        Assert.Equal(new[] { "甲的書", "乙的書" }.Order(StringComparer.Ordinal), await All(a));
        Assert.Equal(new[] { "甲的書", "乙的書", "丙的書" }.Order(StringComparer.Ordinal), await All(b));
        Assert.Equal(["丁的書"], await All(d));
        Assert.Empty(await Peer(a, c));   // 朋友的朋友不算
        Assert.Equal(["甲的書"], Titles(await a.Get("/api/books")));   // 沒有指定時和以前一樣只有自己的
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Get, "/api/books?owner=x"));

        // 移出群組就馬上看不到
        await api.ExecuteAsync($"delete from user_group_member where user_id = '{b.Id}'");
        Assert.Equal(["甲的書"], await All(a));
    }

    [Fact]
    public async Task 顯示名稱可以自己改而且只改到自己()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        async Task<string?> Seen() => (await b.Get("/api/sharing")).GetProperty("peers").EnumerateArray().Single().GetProperty("name").GetString();
        Assert.Equal("群組成員", await Seen());
        await Ok(a, "/api/sharing/name", new { name = " 小明 " });
        Assert.Equal("小明", (await a.Get("/api/sharing")).GetProperty("name").GetString());
        Assert.Equal("小明", await Seen());
        Assert.Equal("", (await b.Get("/api/sharing")).GetProperty("name").GetString());
        foreach (var bad in new[] { null, " ", "a@example.com", new string('字', 21) })
            Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Put, "/api/sharing/name", new { name = bad }));
        Assert.Equal("小明", await Seen());
    }

    [Fact]
    public async Task 可以只找沒有放在任何系列的書()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        await Ok(b, "/api/sharing", new { share = "open" });
        await b.Post("/api/books", Book("別人的單行本"));
        await a.Post("/api/books", Book("單行本", status: "finished"));
        await a.Post("/api/books", Book("單行本二"));
        await a.Post("/api/books", Book("系列書", series: "某系列"));
        // 同一本書只要有一個版本在系列裡就不算
        var (one, two) = (await a.Post("/api/books", Book("兩個版本")), await a.Post("/api/books", Book("兩個版本：新版", series: "某系列")));
        await a.Post("/api/works/link", new { workIds = new[] { Id(one, "workId"), Id(two, "workId") } });

        async Task<string[]> Found(string more = "") => [.. Titles(await a.Get("/api/books?series=none" + more)).Order(StringComparer.Ordinal)];
        Assert.Equal(["單行本", "單行本二"], await Found());
        Assert.Equal(["單行本"], await Found("&status=finished"));
        Assert.Equal(["單行本", "單行本二"], await Found("&owner=all"));
        Assert.Equal(2, (await a.Get("/api/books?series=none&limit=1")).GetProperty("total").GetInt64());
        Assert.Equal(4, (await a.Get("/api/books?direct=true")).GetProperty("total").GetInt64());   // 沒有指定系列時，direct 沒有作用
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Get, "/api/books?series=x"));
    }

    [Fact]
    public async Task 可以用實際上有沒有開放來篩選()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        await Ok(b, "/api/sharing", new { share = "open" });
        await b.Post("/api/books", Book("別人的書"));
        await a.Post("/api/books", Book("照預設"));
        await a.Post("/api/books", Book("照作者", author: "開放的作者", status: "finished"));
        var one = await a.Post("/api/books", Book("單獨關掉", author: "開放的作者"));
        await Ok(a, $"/api/works/{Id(one, "workId")}/share", new { share = "closed" });
        var author = Named((await a.Get("/api/authors")).GetProperty("names"), "開放的作者" + _tag);
        await Ok(a, "/api/authors/share", new { nameIds = new[] { Id(author, "id") }, share = "open" });

        async Task<string[]> Found(string query) => [.. Titles(await a.Get("/api/books?" + query)).Order(StringComparer.Ordinal)];
        Assert.Equal(["照作者"], await Found("share=open"));
        Assert.Equal(new[] { "單獨關掉", "照預設" }.Order(StringComparer.Ordinal), await Found("share=closed"));
        Assert.Equal(3, (await Found("share=")).Length);
        Assert.Empty(await Found("share=closed&status=finished"));
        Assert.Equal(2, (await a.Get("/api/books?share=closed&limit=1")).GetProperty("total").GetInt64());
        // 看得到的別人的書都是開放的
        Assert.Equal(new[] { "別人的書", "照作者" }.Order(StringComparer.Ordinal), await Found("share=open&owner=all"));
        Assert.Equal(2, (await Found("share=closed&owner=all")).Length);
        Assert.Empty(await Found($"share=closed&owner={b.Id}"));
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Get, "/api/books?share=default"));

        await Ok(a, "/api/sharing", new { share = "open" });   // 改預設，沒有另外設定的跟著變
        Assert.Equal(["單獨關掉"], await Found("share=closed"));
    }

    [Fact]
    public async Task 用ISBN查得到自己和群組開放的書()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        var (both, closed) = (NewIsbn(), NewIsbn());
        await a.Post("/api/books", Book("我的書", both));
        var open = await b.Post("/api/books", Book("同一個 ISBN", both));
        await b.Post("/api/books", Book("沒開放", closed));
        await Ok(b, $"/api/works/{Id(open, "workId")}/share", new { share = "open" });

        var items = (await a.Get($"/api/books?q={both}&owner=all")).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(["我的書", "同一個 ISBN"], items.Select(i => i.GetProperty("title").GetString()));   // 自己的在前面
        Assert.Equal([JsonValueKind.Null, JsonValueKind.Object], items.Select(i => i.GetProperty("owner").ValueKind));
        Assert.All(items, i => Assert.Equal(both, i.GetProperty("editions")[0].GetProperty("isbn").GetString()));   // 前端用這個核對
        Assert.Empty(Titles(await a.Get($"/api/books?q={closed}&owner=all")));
    }

    [Fact]
    public async Task 用國圖的書名找其他版本()
    {
        await using var app = api.CreateApp();
        app.Web.GoogleBooks = _ => throw new InvalidOperationException("國圖有收錄就不該查外部網站");
        var (a, b) = (await api.UserAsync(app: app), await api.UserAsync(app: app));
        await Group(a, b);
        await Ok(b, "/api/sharing", new { share = "open" });
        async Task<(string? Title, (string?, bool)[] Items)> Similar(long isbn)
        {
            var r = await a.Get($"/api/similar/{isbn}");
            return (r.GetProperty("title").GetString(), [.. r.GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("title").GetString(), i.GetProperty("owner").ValueKind == JsonValueKind.Null))]);
        }
        Assert.Empty((await Similar(ApiFixture.VolumeIsbn)).Items);

        await b.Post("/api/books", Book("飛龍騎士（07）（小說）", NewIsbn()));
        await b.Post("/api/books", Book("飛龍騎士 (6)(小說)"));
        var closed = await b.Post("/api/books", Book("飛龍騎士（7）【典藏版】"));
        await Ok(b, $"/api/works/{Id(closed, "workId")}/share", new { share = "closed" });
        await a.Post("/api/books", Book("飛龍騎士(8)", kind: "ebook"));
        await a.Post("/api/books", Book("飛龍騎士", no: 7, kind: "ebook"));
        var (title, items) = await Similar(ApiFixture.VolumeIsbn);
        Assert.Equal("飛龍騎士= Dragon knight (第7冊)", title);
        Assert.Equal([("飛龍騎士", true), ("飛龍騎士（07）（小說）", false)], items);   // 自己的在前面，沒開放的不列

        // 書名的別名也算
        var other = await a.Post("/api/books", Book("National Library"));
        await Ok(a, $"/api/works/{Id(other, "workId")}/aliases", new { aliases = new[] { "國圖的書" } });
        Assert.Equal([("National Library", true)], (await Similar(ApiFixture.NclIsbn)).Items);

        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Get, "/api/similar/123"));
        Assert.Equal(0, app.Web.OpenLibraryCalls);
    }

    [Fact]
    public async Task 國圖沒有收錄時用外部來源的書名找其他版本()
    {
        await using var app = api.CreateApp(googleBooksKey: "k");
        var a = await api.UserAsync(app: app);
        foreach (var no in new[] { 10, 2 }) await a.Post("/api/books", Book("風之谷物語", no: no, kind: "ebook"));
        await a.Post("/api/books", Book("風之谷物語外傳(3)", kind: "ebook"));
        var calls = 0;
        void Answer(long isbn, string title) => app.Web.GoogleBooks = _ => { calls++; return JsonSerializer.Serialize(new { items = new[] { new { volumeInfo = new { title, authors = new[] { "甲" }, publisher = "乙", industryIdentifiers = new[] { new { identifier = $"{isbn}" } } } } } }); };
        async Task<(string? Title, string?[] Items, int[] Volumes)> Similar(long isbn)
        {
            var r = await a.Get($"/api/similar/{isbn}");
            return (r.GetProperty("title").GetString(), Titles(r), [.. r.GetProperty("volumes").EnumerateArray().Select(v => v.GetInt32())]);
        }

        var known = long.Parse(NewIsbn());
        Answer(known, "風之谷物語 2");
        Assert.Equivalent(("風之谷物語 2", new[] { "風之谷物語" }, Array.Empty<int>()), await Similar(known), strict: true);
        var once = calls;
        await Similar(known);
        Assert.Equal(once, calls);   // 第二次用快取

        // 書名沒有寫集數時分不出是哪一集，只列出已經有的集數
        var unclear = long.Parse(NewIsbn());
        Answer(unclear, "風之谷物語");
        var r = await Similar(unclear);
        Assert.Empty(r.Items);
        Assert.Equal([2, 10], r.Volumes);

        // 都查不到、來源故障
        app.Web.GoogleBooks = _ => "{}";
        Assert.Null((await Similar(long.Parse(NewIsbn()))).Title);
        app.Web.GoogleBooks = _ => null;
        Assert.Null((await Similar(long.Parse(NewIsbn()))).Title);
    }

    [Fact]
    public async Task 沒有整理過的作者和出版社只顯示自己的開放設定()
    {
        var u = await api.UserAsync();
        foreach (var x in new[] { "關", "開", "沒設定" }) await u.Post("/api/books", Book(x, author: "作者" + x, publisher: "出版社" + x));
        foreach (var (url, name) in new[] { ("authors", "作者"), ("publishers", "出版社") })
        {
            async Task<JsonElement> Row(string x) => Named((await u.Get("/api/" + url)).GetProperty("names"), name + x + _tag);
            await Ok(u, $"/api/{url}/share", new { nameIds = new[] { Id(await Row("關"), "id") }, share = "closed" });
            await Ok(u, $"/api/{url}/share", new { nameIds = new[] { Id(await Row("開"), "id") }, share = "open" });
            Assert.Equal(0, (await Row("關")).GetProperty("shared").GetInt32());
            Assert.Equal(1, (await Row("開")).GetProperty("shared").GetInt32());
            Assert.Equal(JsonValueKind.Null, (await Row("沒設定")).GetProperty("shared").ValueKind);
        }
    }

    [Fact]
    public async Task 開放順序是書再來系列和作者最後是預設()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        await a.Post("/api/books", Book("普通"));
        var inSeries = await a.Post("/api/books", Book("系列內", series: "開放系列"));
        await a.Post("/api/books", Book("作者的", author: "藏起來"));
        await a.Post("/api/books", new { title = "新增時開放", kind = "paper", share = "open" });
        Assert.Equal(["新增時開放"], await Peer(b, a));   // 預設不開放

        var series = Id(Named(await a.Get("/api/series"), "開放系列"), "id");
        await Ok(a, $"/api/series/{series}", new { name = "開放系列", add = Array.Empty<Guid>(), remove = Array.Empty<Guid>(), share = "open" });
        await a.Post("/api/books", Book("之後加的", series: "開放系列"));
        Assert.Equal(new[] { "之後加的", "新增時開放", "系列內" }.Order(StringComparer.Ordinal), await Peer(b, a));
        Assert.True(Named(await a.Get("/api/series"), "開放系列").GetProperty("shared").GetBoolean());

        // 舊的前端沒有送 share，不能把設定清掉
        await Ok(a, $"/api/series/{series}", new { name = "開放系列", add = Array.Empty<Guid>(), remove = Array.Empty<Guid>() });
        Assert.True(Named(await a.Get("/api/series"), "開放系列").GetProperty("shared").GetBoolean());

        Assert.Empty(Titles(await b.Get($"/api/books?owner={a.Id}&series={series}")));   // 系列是各人自己的，不能拿來篩別人的書

        // 作者不開放：預設打開也不開放，和系列衝突時也以不開放為準
        await Ok(a, "/api/sharing", new { share = "open" });
        var names = (await a.Get("/api/authors")).GetProperty("names");
        await Ok(a, "/api/authors/share", new { nameIds = new[] { Id(Named(names, "藏起來" + _tag), "id") }, share = "closed" });
        Assert.Equal(0, Named((await a.Get("/api/authors")).GetProperty("names"), "藏起來" + _tag).GetProperty("shared").GetInt32());
        await a.Post("/api/books", Book("衝突", author: "藏起來", series: "開放系列"));
        var now = await Peer(b, a);
        Assert.Contains("普通", now);
        Assert.DoesNotContain("作者的", now);
        Assert.DoesNotContain("衝突", now);

        // 個別書籍蓋過全部，也能改回沒設定
        await Ok(a, $"/api/works/{Id(inSeries, "workId")}/share", new { share = "closed" });
        Assert.DoesNotContain("系列內", await Peer(b, a));
        var share = (await a.Get($"/api/works/{Id(inSeries, "workId")}")).GetProperty("share");
        Assert.False(share.GetProperty("shared").GetBoolean());
        Assert.Equal("book", share.GetProperty("source").GetString());
        await Ok(a, $"/api/works/{Id(inSeries, "workId")}/share", new { share = "default" });
        Assert.Contains("系列內", await Peer(b, a));

        await Ok(a, "/api/authors/share", new { nameIds = new[] { Id(Named(names, "藏起來" + _tag), "id") }, share = "default" });
        Assert.Contains("作者的", await Peer(b, a));
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Put, "/api/sharing", new { share = "default" }));
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Put, $"/api/works/{Id(inSeries, "workId")}/share", new { share = "x" }));
    }

    [Fact]
    public async Task 出版社的開放設定和系列作者同一層()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        await a.Post("/api/books", Book("舊名的書", publisher: "舊社"));
        await a.Post("/api/books", Book("新名的書", publisher: "新社"));
        await a.Post("/api/books", Book("別家的書", publisher: "別家"));
        var names = (await a.Get("/api/publishers")).GetProperty("names");
        var (old, now) = (Id(Named(names, "舊社" + _tag), "id"), Id(Named(names, "新社" + _tag), "id"));
        await Ok(a, "/api/publishers/link", new { nameIds = new[] { old, now }, newName = "新社" + _tag }, HttpMethod.Post);

        await Ok(a, "/api/publishers/share", new { nameIds = new[] { old }, share = "open" });
        Assert.Equal(new[] { "新名的書", "舊名的書" }.Order(StringComparer.Ordinal), await Peer(b, a));   // 同一家的每個名稱都算
        Assert.Equal(1, Named((await a.Get("/api/publishers")).GetProperty("names"), "新社" + _tag).GetProperty("shared").GetInt32());
        await a.Post("/api/books", Book("之後加的", publisher: "新社"));
        Assert.Contains("之後加的", await Peer(b, a));

        // 作者不開放、出版社開放：以不開放為準
        var author = Id(Named((await a.Get("/api/authors")).GetProperty("names"), "筆名甲" + _tag), "id");
        await Ok(a, "/api/authors/share", new { nameIds = new[] { author }, share = "closed" });
        Assert.Empty(await Peer(b, a));
        await Ok(a, "/api/authors/share", new { nameIds = new[] { author }, share = "default" });

        // 出版社不開放蓋過使用者預設
        await Ok(a, "/api/sharing", new { share = "open" });
        await Ok(a, "/api/publishers/share", new { nameIds = new[] { now }, share = "closed" });
        Assert.Equal(["別家的書"], await Peer(b, a));
        await Ok(a, "/api/publishers/share", new { nameIds = new[] { now }, share = "default" });
        Assert.Equal(4, (await Peer(b, a)).Length);
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Put, "/api/publishers/share", new { nameIds = new[] { now }, share = "x" }));
    }

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3], Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9];

    [Fact]
    public async Task 自己上傳封面()
    {
        var (a, b, c) = (await api.UserAsync(), await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        var added = await a.Post("/api/books", new { title = "有封面", kind = "paper", coverUrl = "https://img.example/1.jpg" });
        var (book, work) = (Id(added, "id"), Id(added, "workId"));
        async Task<HttpResponseMessage> Put(TestUser u, byte[] image) => await u.Http.PutAsync($"/api/books/{book}/cover", new ByteArrayContent(image));
        async Task<string?> Cover() => (await a.Get("/api/books")).GetProperty("items")[0].GetProperty("coverUrl").GetString();

        Assert.Equal(HttpStatusCode.OK, (await Put(a, Jpeg)).StatusCode);
        var first = await Cover();
        Assert.StartsWith($"/api/covers/{book}?v=", first);
        Assert.Equal(HttpStatusCode.OK, (await Put(a, Png)).StatusCode);
        var second = await Cover();
        Assert.NotEqual(first, second);   // 換圖後網址不同，瀏覽器才不會拿舊的

        using (var res = await a.Http.GetAsync(second))
        {
            Assert.Equal("image/png", res.Content.Headers.ContentType!.MediaType);
            Assert.Equal(Png, await res.Content.ReadAsByteArrayAsync());
            Assert.True(res.Headers.CacheControl!.Private);
            Assert.Equal("nosniff", Assert.Single(res.Headers.GetValues("X-Content-Type-Options")));
        }

        // 沒開放時誰都看不到，開放後只有同群組看得到，而且都改不了
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Get, second!));
        await Ok(a, $"/api/works/{work}/share", new { share = "open" });
        Assert.Equal(HttpStatusCode.OK, await b.Status(HttpMethod.Get, second!));
        Assert.Equal(HttpStatusCode.NotFound, await c.Status(HttpMethod.Get, second!));
        Assert.Equal(HttpStatusCode.NotFound, (await Put(b, Jpeg)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Delete, $"/api/books/{book}/cover"));

        // 不是圖片、夾帶程式的 SVG、太大
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a, "<svg onload='x'/>"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a, [])).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put(a, [.. Jpeg, .. new byte[1024 * 1024]])).StatusCode);
        Assert.Equal(second, await Cover());

        await Ok(a, $"/api/books/{book}/cover", new { }, HttpMethod.Delete);
        Assert.Equal("https://img.example/1.jpg", await Cover());   // 換回原本的
        Assert.Equal(HttpStatusCode.NotFound, await a.Status(HttpMethod.Get, second!));

        // 封面跟著版本，幫另一個版本換封面不會動到清單上的，除非指定；刪書時一起刪掉
        var two = await a.Post("/api/books", new { title = "有封面：二版", kind = "ebook" });
        Assert.Equal(HttpStatusCode.OK, (await a.Http.PutAsync($"/api/books/{Id(two, "id")}/cover", new ByteArrayContent(Jpeg))).StatusCode);
        await Ok(a, "/api/works/link", new { workIds = new[] { work, Id(two, "workId") } }, HttpMethod.Post);
        Assert.Equal("https://img.example/1.jpg", await Cover());
        var uploaded = $"/api/covers/{Id(two, "id")}";
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Put, $"/api/books/{Id(two, "id")}/main-cover"));
        await Ok(a, $"/api/books/{Id(two, "id")}/main-cover", new { });
        Assert.StartsWith(uploaded, await Cover());
        Assert.Equal(await Cover(), (await a.Get($"/api/works/{work}")).GetProperty("coverUrl").GetString());
        await Ok(a, $"/api/works/{work}/share", new { share = "open" });   // 連在一起時有一邊沒開放就不開放
        Assert.StartsWith(uploaded, (await b.Get("/api/books?owner=all")).GetProperty("items")[0].GetProperty("coverUrl").GetString());   // 群組看到的也一樣
        await Ok(a, $"/api/books/{book}/main-cover", new { });
        Assert.Equal("https://img.example/1.jpg", await Cover());   // 換一個指定，原本的就取消
        await Ok(a, $"/api/books/{Id(two, "id")}/main-cover", new { });
        await Ok(a, $"/api/books/{Id(two, "id")}", new { }, HttpMethod.Delete);
        Assert.Equal("https://img.example/1.jpg", await Cover());
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Put, $"/api/books/{Id(await a.Post("/api/books", Book("沒有封面")), "id")}/main-cover"));
        Assert.Equal(0L, await api.ScalarAsync($"select count(*) from book_cover where owner_id = '{a.Id}'"));
    }

    [Fact]
    public async Task 同一個ISBN的兩本各有封面()
    {
        var (a, b, c) = (await api.UserAsync(), await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        var isbn = NewIsbn();
        object Input(string note) => new { isbn, title = "首部曲", kind = "paper", coverUrl = "https://img.example/1.jpg", copyNote = note };
        var (plain, special) = (await a.Post("/api/books", Input("")), await a.Post("/api/books", Input("紀念精裝版")));
        Assert.Equal(Id(plain, "id"), Id(special, "id"));   // 還是同一筆書
        var (work, copy) = (Id(special, "workId"), Id(special, "copyId"));
        async Task<HttpResponseMessage> Put(TestUser u, byte[] image) => await u.Http.PutAsync($"/api/copies/{copy}/cover", new ByteArrayContent(image));
        async Task<(string? List, string? Book, string?[] Copies)> Covers()
        {
            var d = await a.Get($"/api/works/{work}");
            var list = (await a.Get("/api/books")).GetProperty("items")[0].GetProperty("coverUrl").GetString();
            Assert.Equal(list, d.GetProperty("coverUrl").GetString());
            var e = d.GetProperty("editions")[0];
            return (list, e.GetProperty("coverUrl").GetString(), [.. e.GetProperty("copies").EnumerateArray().Select(x => x.GetProperty("coverUrl").GetString())]);
        }

        Assert.Equal(HttpStatusCode.OK, (await Put(a, Jpeg)).StatusCode);
        var (list, shared, copies) = await Covers();
        Assert.Equal(("https://img.example/1.jpg", "https://img.example/1.jpg"), (list, shared));   // 另一本和清單都不受影響
        Assert.Null(copies[0]);
        Assert.StartsWith($"/api/covers/{copy}?v=", copies[1]);

        // 群組看得到的範圍和書一樣，別人改不了
        var url = copies[1]!;
        Assert.Equal(HttpStatusCode.OK, await a.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Get, url));
        await Ok(a, $"/api/works/{work}/share", new { share = "open" });
        Assert.Equal(HttpStatusCode.OK, await b.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.NotFound, await c.Status(HttpMethod.Get, url));
        Assert.Equal(url, (await b.Get($"/api/works/{work}")).GetProperty("editions")[0].GetProperty("copies")[1].GetProperty("coverUrl").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Put(b, Png)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Delete, $"/api/copies/{copy}/cover"));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Put, $"/api/copies/{copy}/main-cover"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a, "<svg/>"u8.ToArray())).StatusCode);

        // 清單可以改用某一本的，再改回共用的
        await Ok(a, $"/api/copies/{copy}/main-cover", new { });
        Assert.Equal(url, (await Covers()).List);
        await Ok(a, $"/api/books/{Id(plain, "id")}/main-cover", new { });
        Assert.Equal("https://img.example/1.jpg", (await Covers()).List);
        Assert.Equal(HttpStatusCode.BadRequest, await a.Status(HttpMethod.Put, $"/api/copies/{Id(plain, "copyId")}/main-cover"));   // 這本沒有自己的

        // 編輯書不會弄丟；移除後回到共用的；刪掉那本時圖片也刪掉
        var ids = (await a.Get($"/api/works/{work}")).GetProperty("editions")[0].GetProperty("copies").EnumerateArray().Select(x => new { id = Id(x, "id"), kind = "paper", note = "改過" }).ToArray();
        await Ok(a, $"/api/books/{Id(plain, "id")}", new { title = "首部曲", isbn, copies = ids });
        Assert.Equal(url, (await Covers()).Copies[1]);
        await Ok(a, $"/api/copies/{copy}/main-cover", new { });
        await Ok(a, $"/api/copies/{copy}/cover", new { }, HttpMethod.Delete);
        Assert.Equal("https://img.example/1.jpg", (await Covers()).List);
        Assert.Equal(HttpStatusCode.NotFound, await a.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.OK, (await Put(a, Png)).StatusCode);
        await Ok(a, $"/api/books/{Id(plain, "id")}", new { title = "首部曲", isbn, copies = ids[..1] });
        Assert.Equal(0L, await api.ScalarAsync($"select count(*) from copy_cover where owner_id = '{a.Id}'"));
    }

    [Fact]
    public async Task 書名和別名交換()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        var one = await a.Post("/api/books", Book("魔戒", series: "中土"));
        var two = await a.Post("/api/books", new { title = "魔戒", kind = "ebook", publisher = "別家" + _tag });
        var three = await a.Post("/api/books", new { title = "魔戒（插圖版）", kind = "paper" });
        await Ok(a, "/api/works/link", new { workIds = new[] { Id(one, "workId"), Id(two, "workId"), Id(three, "workId") } }, HttpMethod.Post);
        var work = Id((await a.Get("/api/books")).GetProperty("items")[0], "workId");
        await Ok(a, $"/api/works/{work}/aliases", new { aliases = new[] { "指環王", "The Lord of the Rings" } });
        await Ok(a, $"/api/works/{work}/share", new { share = "open" });

        await Ok(a, $"/api/works/{work}/title", new { alias = "指環王" }, HttpMethod.Post);
        var detail = await a.Get($"/api/works/{work}");
        Assert.Equal(["指環王", "指環王", "魔戒（插圖版）"], detail.GetProperty("editions").EnumerateArray().Select(e => e.GetProperty("title").GetString()!));
        Assert.Equal(new[] { "The Lord of the Rings", "魔戒" }.Order(StringComparer.Ordinal), detail.GetProperty("aliases").EnumerateArray().Select(x => x.GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal(["指環王"], Titles(await a.Get("/api/books?q=魔戒")));

        await Ok(a, $"/api/works/{work}/title", new { alias = "魔戒" }, HttpMethod.Post);   // 換得回來
        Assert.Equal(["魔戒"], Titles(await a.Get("/api/books")));
        Assert.Equal(HttpStatusCode.NotFound, await a.Status(HttpMethod.Post, $"/api/works/{work}/title", new { alias = "沒有的" }));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Post, $"/api/works/{work}/title", new { alias = "指環王" }));
    }

    [Fact]
    public async Task 看得到群組成員開放的書但是改不了()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        var isbn = NewIsbn();
        var open = await a.Post("/api/books", new { isbn, title = "開放的書", kind = "paper", location = "客廳", copyNote = "簽名書", tags = new[] { "科幻" }, series = "甲的系列", status = "finished", share = "open" });
        var closed = await a.Post("/api/books", Book("不開放的書"));
        var (work, book) = (Id(open, "workId"), Id(open, "id"));

        var detail = await b.Get($"/api/works/{work}");
        Assert.Equal(a.Id, Id(detail.GetProperty("owner"), "id"));
        Assert.False(detail.TryGetProperty("share", out _));
        Assert.Equal("科幻", detail.GetProperty("tags")[0].GetString());
        var copy = detail.GetProperty("editions")[0].GetProperty("copies")[0];
        Assert.Equal(("客廳", "簽名書"), (copy.GetProperty("location").GetString(), copy.GetProperty("note").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Get, $"/api/works/{Id(closed, "workId")}"));
        Assert.False((await a.Get($"/api/works/{work}")).TryGetProperty("owner", out _));   // 自己看自己的書不會標成別人的

        var row = Assert.Single((await b.Get("/api/books?owner=all&tag=科幻")).GetProperty("items").EnumerateArray());
        Assert.Equal(a.Id, Id(row.GetProperty("owner"), "id"));
        Assert.Single((await b.Get($"/api/lookup/{isbn}")).GetProperty("peers").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, (await b.Get($"/api/lookup/{isbn}")).GetProperty("owned").ValueKind);
        Assert.Empty((await a.Get($"/api/lookup/{isbn}")).GetProperty("peers").EnumerateArray());

        // 別人的標籤、系列、作者不會跑進自己的選單
        Assert.Empty((await b.Get("/api/tags")).EnumerateArray());
        Assert.Empty((await b.Get("/api/series")).EnumerateArray());
        Assert.Empty((await b.Get("/api/works/suggestions")).EnumerateArray());

        var before = (await a.Get($"/api/works/{work}")).GetRawText();
        var mine = await b.Post("/api/books", Book("乙的書"));
        foreach (var (method, url, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Put, $"/api/works/{work}/status", new { status = "unread" }), (HttpMethod.Put, $"/api/works/{work}/tags", new { tags = new[] { "改" } }),
            (HttpMethod.Put, $"/api/works/{work}/aliases", new { aliases = new[] { "改" } }), (HttpMethod.Put, $"/api/works/{work}/share", new { share = "closed" }),
            (HttpMethod.Put, $"/api/books/{book}", new { title = "改", authors = Array.Empty<object>(), copies = new[] { new { kind = "paper" } } }), (HttpMethod.Delete, $"/api/books/{book}", null),
        }) Assert.Equal(HttpStatusCode.NotFound, await b.Status(method, url, body));
        await b.Status(HttpMethod.Post, $"/api/books/{book}/split");
        await b.Status(HttpMethod.Post, "/api/works/link", new { workIds = new[] { work, Id(mine, "workId") } });
        Assert.Equal(before, (await a.Get($"/api/works/{work}")).GetRawText());
    }

    [Fact]
    public async Task 自己的書排完再接群組的書而且分頁不會漏也不會重複()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        for (var i = 0; i < 5; i++) await a.Post("/api/books", new { title = $"甲{i}", kind = "paper" });
        for (var i = 0; i < 4; i++) await b.Post("/api/books", new { title = $"乙{i}", kind = "paper", share = "open" });
        var seen = new List<string>();
        for (var offset = 0; offset < 12; offset += 3)
        {
            var page = await a.Get($"/api/books?owner=all&limit=3&offset={offset}");
            Assert.Equal(9, page.GetProperty("total").GetInt64());
            seen.AddRange(Titles(page));
        }
        Assert.Equal(9, seen.Distinct().Count());
        Assert.Equal(9, seen.Count);
        Assert.All(seen.Take(5), t => Assert.StartsWith("甲", t));
    }

    [Fact]
    public async Task 書名的別名()
    {
        var a = await api.UserAsync();
        var one = Id(await a.Post("/api/books", Book("魔戒")), "workId");
        var two = Id(await a.Post("/api/books", Book("魔戒首部曲")), "workId");
        await Ok(a, $"/api/works/{one}/aliases", new { aliases = new[] { " 指環王 ", "指環王", "" } });
        await Ok(a, $"/api/works/{two}/aliases", new { aliases = new[] { "The Lord of the Rings" } });
        Assert.Equal(["魔戒"], Titles(await a.Get("/api/books?q=指環王")));
        Assert.Equal(1, (await a.Get($"/api/works/{one}")).GetProperty("aliases").GetArrayLength());

        // 連在一起後兩邊的別名都留著
        await Ok(a, "/api/works/link", new { workIds = new[] { one, two } }, HttpMethod.Post);
        var kept = Id((await a.Get("/api/books?q=lord of")).GetProperty("items")[0], "workId");
        Assert.Equal(2, (await a.Get($"/api/works/{kept}")).GetProperty("aliases").GetArrayLength());
        await Ok(a, $"/api/works/{kept}/aliases", new { aliases = Array.Empty<string>() });
        Assert.Empty(Titles(await a.Get("/api/books?q=指環王")));
    }

    [Fact]
    public async Task 合併時不會多開放()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        await Group(a, b);
        var open = Id(await a.Post("/api/books", new { title = "開放版", kind = "paper", share = "open" }), "workId");
        var plain = Id(await a.Post("/api/books", new { title = "沒設定版", kind = "paper" }), "workId");
        await Ok(a, "/api/works/link", new { workIds = new[] { open, plain } }, HttpMethod.Post);
        Assert.Empty(await Peer(b, a));   // 沒設定的那本照預設是不開放

        await a.Post("/api/books", new { title = "一", kind = "paper", series = "系列一" });
        await a.Post("/api/books", new { title = "二", kind = "paper", series = "系列二" });
        var list = await a.Get("/api/series");
        var (s1, s2) = (Id(Named(list, "系列一"), "id"), Id(Named(list, "系列二"), "id"));
        await Ok(a, $"/api/series/{s1}", new { name = "系列一", add = Array.Empty<Guid>(), remove = Array.Empty<Guid>(), share = "open" });
        Assert.Equal(["一"], await Peer(b, a));
        await Ok(a, "/api/series/merge", new { ids = new[] { s1, s2 }, name = "系列一" }, HttpMethod.Post);
        Assert.Empty(await Peer(b, a));
    }

    [Fact]
    public async Task 連線重複使用時每次都換成目前的使用者()
    {
        // 連線池只有一條，兩個人一定輪流用到同一條連線
        await using var app = api.CreateApp(poolSize: 1);
        var (a, b) = (await api.UserAsync(app: app), await api.UserAsync(app: app));
        await a.Post("/api/books", Book("甲"));
        await b.Post("/api/books", Book("乙"));
        await Task.WhenAll(Enumerable.Range(0, 40).Select(async i =>
        {
            var (user, title) = i % 2 == 0 ? (a, "甲") : (b, "乙");
            Assert.Equal([title], Titles(await user.Get("/api/books")));
        }));

        // 關掉 EF 的過濾，只靠 RLS 也要擋得住；沒登入時什麼都看不到
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        Assert.Equal("fuguruma_app", (await db.Database.SqlQuery<string>($"select current_user::text as \"Value\"").ToListAsync()).Single());
        Assert.Empty(await db.Books.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await db.Works.IgnoreQueryFilters().ToListAsync());
    }

    // ── 藏書 ──

    [Fact]
    public async Task 藏書的每個篩選條件()
    {
        var (admin, u) = (await api.UserAsync(admin: true), await api.UserAsync());
        var isbn = NewIsbn();
        await u.Post("/api/books", Book("星海一", isbn, series: "星海", no: 1, status: "finished"));
        await u.Post("/api/books", Book("星海二", kind: "ebook", author: "筆名乙", series: "星海", no: 2.5m, status: "reading"));
        await u.Post("/api/books", Book("山徑", author: "別人", publisher: "綠野"));

        var names = (await u.Get("/api/authors")).GetProperty("names");
        await admin.Post("/api/authors/link", new { nameIds = new[] { Id(Named(names, "筆名甲" + _tag), "id"), Id(Named(names, "筆名乙" + _tag), "id") }, newName = "本名" + _tag });
        var pubs = (await u.Get("/api/publishers")).GetProperty("names");
        await admin.Post("/api/publishers/link", new { nameIds = new[] { Id(Named(pubs, "青空" + _tag), "id") }, newName = "青空社" + _tag });
        var person = Id(Named((await u.Get("/api/authors")).GetProperty("targets"), "本名" + _tag), "id");
        var publisher = Id(Named((await u.Get("/api/publishers")).GetProperty("targets"), "青空社" + _tag), "id");
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Post, "/api/publishers/group", new { nameIds = new[] { Id(Named(pubs, "青空" + _tag), "id") }, groupName = "集團" + _tag }));
        var group = Id(Named((await u.Get("/api/publishers")).GetProperty("groups"), "集團" + _tag), "id");
        var series = Id(Named(await u.Get("/api/series"), "星海"), "id");

        string[] both = ["星海一", "星海二"];
        var all = await u.Get("/api/books");
        Assert.Equal(["星海一", "星海二", "山徑"], Titles(all));
        Assert.Equal(3, all.GetProperty("total").GetInt64());
        Assert.Equal(both, Titles(await u.Get($"/api/books?person={person}")));
        Assert.Equal(both, Titles(await u.Get($"/api/books?publisher={publisher}")));
        Assert.Equal(both, Titles(await u.Get($"/api/books?group={group}")));
        Assert.Equal(both, Titles(await u.Get($"/api/books?series={series}")));
        Assert.Equal(["星海二"], Titles(await u.Get("/api/books?kind=ebook")));
        Assert.Equal(["星海一"], Titles(await u.Get("/api/books?status=finished")));
        Assert.Equal(["山徑"], Titles(await u.Get("/api/books?status=unread")));
        Assert.Equal(both, Titles(await u.Get($"/api/books?q={Uri.EscapeDataString("筆名甲" + _tag)}")));
        Assert.Equal(["星海一"], Titles(await u.Get($"/api/books?q={isbn}")));
        Assert.Equal(["星海二"], Titles(await u.Get($"/api/books?q={Uri.EscapeDataString("星海")}&person={person}&kind=ebook&status=reading")));

        var page = await u.Get("/api/books?limit=1&offset=1");
        Assert.Equal(["星海二"], Titles(page));
        Assert.Equal(3, page.GetProperty("total").GetInt64());

        var first = all.GetProperty("items")[0];
        Assert.Equal($"筆名甲{_tag}、譯者{_tag}（譯）", first.GetProperty("authors").GetString());
        Assert.Equal(DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"), first.GetProperty("finishedOn").GetString());
        var edition = Assert.Single(first.GetProperty("editions").EnumerateArray());
        Assert.Equal(isbn, edition.GetProperty("isbn").GetString());
        Assert.Equal("青空社" + _tag, edition.GetProperty("publisherCanonical").GetString());
        Assert.Equal("集團" + _tag, edition.GetProperty("groupName").GetString());
    }

    [Fact]
    public async Task 同一個ISBN新增兩次只有一本書兩個版本()
    {
        var u = await api.UserAsync();
        var isbn = NewIsbn();
        var first = await u.Post("/api/books", Book("書", isbn));
        var second = await u.Post("/api/books", Book("改過的書名", isbn, kind: "ebook"));
        Assert.True(first.GetProperty("isNew").GetBoolean());
        Assert.False(second.GetProperty("isNew").GetBoolean());
        Assert.Equal(Id(first, "id"), Id(second, "id"));

        var book = Assert.Single((await u.Get("/api/books")).GetProperty("items").EnumerateArray());
        Assert.Equal("書", book.GetProperty("title").GetString());
        Assert.Equal("ebook,paper", book.GetProperty("kinds").GetString());
        Assert.Equal(2, Assert.Single(book.GetProperty("editions").EnumerateArray()).GetProperty("copies").GetArrayLength());

        var lookup = await u.Get($"/api/lookup/{isbn}");
        Assert.Equal("書", lookup.GetProperty("owned").GetProperty("title").GetString());
        Assert.Equal(2, lookup.GetProperty("ownedKinds").GetArrayLength());
    }

    [Fact]
    public async Task 系列的本數以作品計算()
    {
        var (u, other) = (await api.UserAsync(), await api.UserAsync());
        var paper = await u.Post("/api/books", Book("星海", series: "星海", no: 1));
        var ebook = await u.Post("/api/books", Book("星海：電子版", kind: "ebook", series: "星海", no: 1));
        await u.Post("/api/books", Book("星海二", series: "星海", no: 2));
        var single = await u.Post("/api/books", Book("山徑", series: "山"));
        await u.Post("/api/books", Book("沒有系列"));
        await other.Post("/api/books", Book("別人的星海", series: "星海"));
        await u.Post("/api/works/link", new { workIds = new[] { Id(paper, "workId"), Id(ebook, "workId") } });
        await u.Status(HttpMethod.Delete, $"/api/books/{Id(single, "id")}");

        var series = await u.Get("/api/series");
        Assert.Equal(2, series.GetArrayLength());
        Assert.Equal(2, Named(series, "星海").GetProperty("count").GetInt32());
        Assert.Equal(0, Named(series, "山").GetProperty("count").GetInt32());
        Assert.Equal(2, (await u.Get($"/api/books?series={Id(Named(series, "星海"), "id")}")).GetProperty("total").GetInt64());
    }

    [Fact]
    public async Task 系列可以有很多層()
    {
        var u = await api.UserAsync();
        foreach (var name in new[] { "本傳", "外傳", "短篇", "無關" }) await u.Post("/api/books", Book(name + "一", series: name));
        async Task<JsonElement?> Find(string name, bool main) => (await u.Get("/api/series")).EnumerateArray()
            .Where(s => s.GetProperty("name").GetString() == name && s.GetProperty("isMain").GetBoolean() == main).Select(s => (JsonElement?)s).SingleOrDefault();
        async Task<Guid> S(string name) => Id((await Find(name, false))!.Value, "id");
        async Task<Guid> M(string name) => Id((await Find(name, true))!.Value, "id");
        async Task<Guid?> Parent(string name, bool main = false) => (await Find(name, main))!.Value.GetProperty("parentId") is { ValueKind: JsonValueKind.String } p ? p.GetGuid() : null;
        async Task<string[]> Books(string query) => [.. Titles(await u.Get("/api/books?" + query)).Order(StringComparer.Ordinal)];
        Task<HttpStatusCode> Group(string? main, params Guid[] ids) => u.Status(HttpMethod.Post, "/api/series/group", new { ids, mainName = main });

        // 選其中一個當名稱，和自行輸入一樣：另外建立主系列，勾選的都放在底下。再一起放進新建立的「宇宙」
        Assert.Equal(HttpStatusCode.NoContent, await Group("本傳", await S("本傳"), await S("外傳")));
        Assert.Equal(HttpStatusCode.NoContent, await Group("宇宙", await M("本傳"), await S("短篇")));
        Assert.Equal((await M("本傳"), await M("本傳")), (await Parent("外傳"), await Parent("本傳")));
        Assert.Equal(await M("宇宙"), await Parent("本傳", main: true));
        var top = Named(await u.Get("/api/series"), "宇宙");
        Assert.Equal((3, 0), (top.GetProperty("count").GetInt32(), top.GetProperty("own").GetInt32()));
        Assert.Equal(["外傳一", "本傳一", "短篇一"], await Books($"series={await M("宇宙")}"));
        Assert.Equal(["外傳一", "本傳一"], await Books($"series={await M("本傳")}"));
        Assert.Equal(["本傳一"], await Books($"series={await S("本傳")}&direct=true"));
        Assert.Equal(["外傳一", "本傳一", "短篇一"], await Books($"q={Uri.EscapeDataString("宇宙")}"));

        // 改用底下的名稱：上下對調，不會繞成一圈
        Assert.Equal(HttpStatusCode.NoContent, await Group("外傳", await M("本傳"), await S("外傳")));
        Assert.Equal((await M("外傳"), await M("外傳")), (await Parent("外傳"), await Parent("本傳", main: true)));
        Assert.Equal((await M("本傳"), await M("宇宙")), (await Parent("本傳"), await Parent("外傳", main: true)));

        // 編輯
        async Task<HttpStatusCode> Edit(Guid id, object body) => await u.Status(HttpMethod.Put, $"/api/series/{id}", body);
        Assert.Equal(HttpStatusCode.BadRequest, await Edit(await M("宇宙"), new { name = "宇宙", parentId = await S("本傳") }));
        Assert.Equal(HttpStatusCode.BadRequest, await Edit(await S("本傳"), new { name = "本傳", parentId = await M("外傳"), add = new[] { await M("宇宙") } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Edit(await S("無關"), new { name = "無關", parentId = await S("無關") }));
        Assert.Equal(HttpStatusCode.BadRequest, await Edit(await S("本傳"), new { name = "本傳", parentId = Guid.NewGuid() }));
        Assert.Equal(HttpStatusCode.Conflict, await Edit(await S("本傳"), new { name = "外傳", parentId = await M("本傳") }));
        Assert.Equal(await M("宇宙"), await Parent("外傳", main: true));
        Assert.Equal(HttpStatusCode.NoContent, await Edit(await M("宇宙"), new { name = "大宇宙", add = new[] { await S("無關") }, remove = new[] { await S("短篇") } }));
        Assert.Equal(["外傳一", "本傳一", "無關一"], await Books($"series={await M("大宇宙")}"));
        Assert.Null(await Parent("短篇"));

        // 主系列改名，不影響同名的系列；同名的也能移出。底下沒有系列的主系列就不留著
        Assert.Equal(HttpStatusCode.NoContent, await Edit(await M("本傳"), new { name = "新名稱", parentId = await M("外傳") }));
        Assert.Equal(await M("新名稱"), await Parent("本傳"));
        Assert.Equal(HttpStatusCode.NoContent, await Edit(await M("外傳"), new { name = "外傳", parentId = await M("大宇宙"), remove = new[] { await S("外傳") } }));
        Assert.Equal((null, await M("大宇宙")), (await Parent("外傳"), await Parent("外傳", main: true)));
        Assert.Equal(HttpStatusCode.NoContent, await Group("", await S("本傳")));
        Assert.Null(await Parent("本傳"));
        Assert.Equal((null, null), (await Find("新名稱", true), await Find("外傳", true)));

        // 在有書的系列底下加入別的，或選它當上層，也會另外建立同名的主系列
        Assert.Equal(HttpStatusCode.NoContent, await Edit(await S("短篇"), new { name = "短篇", add = new[] { await S("外傳") } }));
        Assert.Equal((await M("短篇"), await M("短篇")), (await Parent("短篇"), await Parent("外傳")));
        Assert.Equal(HttpStatusCode.NoContent, await Edit(await M("短篇"), new { name = "短篇", parentId = await S("本傳") }));
        Assert.Equal((await M("本傳"), await M("本傳")), (await Parent("短篇", main: true), await Parent("本傳")));

        // 書寫的是主系列的名稱：另外建立同名的系列，放在主系列底下
        await u.Post("/api/books", Book("大宇宙一", series: "大宇宙"));
        Assert.Equal(await M("大宇宙"), await Parent("大宇宙"));

        await u.Post("/api/books", Book("單獨一", series: "單獨"));
        Assert.Equal(HttpStatusCode.BadRequest, await Group("單獨", await S("單獨")));
    }

    [Fact]
    public async Task 合併系列()
    {
        var u = await api.UserAsync();
        foreach (var name in new[] { "星海", "星海系列", "外傳" }) await u.Post("/api/books", Book(name + "一", series: name));
        async Task<JsonElement> Row(string name, bool main = false) => (await u.Get("/api/series")).EnumerateArray()
            .Single(s => s.GetProperty("name").GetString() == name && s.GetProperty("isMain").GetBoolean() == main);
        async Task<Guid> S(string name) => Id(await Row(name), "id");
        Task<HttpStatusCode> Merge(string name, params Guid[] ids) => u.Status(HttpMethod.Post, "/api/series/merge", new { ids, name });
        await u.Post("/api/series/group", new { ids = new[] { await S("外傳") }, mainName = "星海系列" });

        Assert.Equal(HttpStatusCode.BadRequest, await Merge("星海", await S("星海")));
        Assert.Equal(HttpStatusCode.BadRequest, await Merge("沒有的", await S("星海")));
        Assert.Equal(HttpStatusCode.BadRequest, await Merge(" ", await S("星海"), await S("星海系列")));
        Assert.Equal(HttpStatusCode.NoContent, await Merge("星海", await S("星海"), await S("星海系列")));
        var merged = await Row("星海");
        Assert.Equal(2, merged.GetProperty("own").GetInt32());
        Assert.Equal(["星海系列"], merged.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()!));
        Assert.Equal(1, (await Row("星海系列", main: true)).GetProperty("count").GetInt32());   // 同名的主系列不受影響，底下還有外傳

        // 舊名稱會歸到合併後的系列，直到使用者拿掉
        await u.Post("/api/books", Book("星海二", series: "星海系列"));
        Assert.Equal(3, (await Row("星海")).GetProperty("own").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Put, $"/api/series/{Id(merged, "id")}", new { name = "星海", removeAliases = new[] { "星海系列" } }));
        await u.Post("/api/books", Book("另一套", series: "星海系列"));
        Assert.Equal(1, (await Row("星海系列")).GetProperty("own").GetInt32());

        // 只選一個，併到沒勾選的現有系列也可以
        Assert.Equal(HttpStatusCode.NoContent, await Merge("星海", await S("星海系列")));
        Assert.Equal(4, (await Row("星海")).GetProperty("own").GetInt32());

        // 選到主系列，底下的跟著過來
        Assert.Equal(HttpStatusCode.NoContent, await Merge("星海", await S("星海"), Id(await Row("星海系列", main: true), "id")));
        Assert.Equal((5, 0), ((await Row("星海", main: true)).GetProperty("count").GetInt32(), (await Row("星海", main: true)).GetProperty("own").GetInt32()));
        Assert.Equal(3, (await u.Get("/api/series")).GetArrayLength());
    }

    [Fact]
    public async Task 沒有書的系列不會占住名稱()
    {
        var u = await api.UserAsync();
        async Task<JsonElement[]> All() => [.. (await u.Get("/api/series")).EnumerateArray()];
        async Task<string[]> Names() => [.. (await All()).Select(s => s.GetProperty("name").GetString()!).Order(StringComparer.Ordinal)];
        async Task<JsonElement> Row(string name) => (await All()).Single(s => s.GetProperty("name").GetString() == name && !s.GetProperty("isMain").GetBoolean());
        async Task<Guid> S(string name) => Id(await Row(name), "id");
        async Task<HttpStatusCode> Edit(string name, object body) => await u.Status(HttpMethod.Put, $"/api/series/{await S(name)}", body);
        async Task Empty(string name) => await u.Status(HttpMethod.Delete, $"/api/books/{Id(await u.Post("/api/books", Book(name + "的書", series: name)), "id")}");
        await u.Post("/api/books", Book("甲", series: "三部曲"));
        await u.Post("/api/books", Book("乙", series: "別套"));
        await Empty("迷霧");
        Assert.Equal(HttpStatusCode.NoContent, await Edit("迷霧", new { name = "迷霧", addAliases = new[] { "迷霧舊名" } }));

        // 改成有書的系列還是不行；改成沒有書的就接收它的名稱和別名
        Assert.Equal(HttpStatusCode.Conflict, await Edit("三部曲", new { name = "別套" }));
        Assert.Equal(HttpStatusCode.NoContent, await Edit("三部曲", new { name = "迷霧" }));
        Assert.Equal(["別套", "迷霧"], await Names());
        Assert.Equal(1, (await Row("迷霧")).GetProperty("count").GetInt32());
        Assert.Equal(["迷霧舊名"], (await Row("迷霧")).GetProperty("aliases").EnumerateArray().Select(a => a.GetString()!));

        // 主系列底下只剩沒有書的系列，被接收之後主系列也不留著
        await Empty("空的");
        await u.Post("/api/series/group", new { ids = new[] { await S("空的") }, mainName = "主" });
        Assert.Equal(HttpStatusCode.NoContent, await Edit("別套", new { name = "空的" }));
        Assert.Equal(["空的", "迷霧"], await Names());

        // 刪除：只能刪沒有書的
        await Empty("多的");
        Assert.Equal(HttpStatusCode.Conflict, await u.Status(HttpMethod.Delete, $"/api/series/{await S("迷霧")}"));
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Delete, $"/api/series/{await S("多的")}"));
        Assert.Equal(["空的", "迷霧"], await Names());
        Assert.Equal(HttpStatusCode.NotFound, await (await api.UserAsync()).Status(HttpMethod.Delete, $"/api/series/{await S("空的")}"));
    }

    [Fact]
    public async Task 系列可以加別名()
    {
        var u = await api.UserAsync();
        async Task<JsonElement> Row(string name, bool main = false) => (await u.Get("/api/series")).EnumerateArray().Single(s => s.GetProperty("name").GetString() == name && s.GetProperty("isMain").GetBoolean() == main);
        async Task<string[]> Aliases(string name) => [.. (await Row(name)).GetProperty("aliases").EnumerateArray().Select(a => a.GetString()!)];
        async Task<HttpStatusCode> Edit(string name, object body, bool main = false) => await u.Status(HttpMethod.Put, $"/api/series/{Id(await Row(name, main), "id")}", body);
        await u.Post("/api/books", Book("甲", series: "迷霧之子"));
        await u.Post("/api/books", Book("乙", series: "別套"));

        // 空白、重複、和自己同名的不算；重送一次也不會出錯
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.NoContent, await Edit("迷霧之子", new { name = "迷霧之子", addAliases = new[] { " Mistborn ", "Mistborn", "", "迷霧之子" } }));
        Assert.Equal(["Mistborn"], await Aliases("迷霧之子"));
        Assert.Equal(["甲"], Titles(await u.Get("/api/books?q=mistborn")));
        await u.Post("/api/books", Book("甲二", series: "Mistborn"));
        Assert.Equal(2, (await Row("迷霧之子")).GetProperty("own").GetInt32());

        // 已經是別的系列的名稱或別名
        Assert.Equal(HttpStatusCode.Conflict, await Edit("迷霧之子", new { name = "迷霧之子", addAliases = new[] { "別套" } }));
        Assert.Equal(HttpStatusCode.Conflict, await Edit("別套", new { name = "別套", addAliases = new[] { "Mistborn" } }));

        // 改名時順便把舊名稱留成別名；拿掉別名
        Assert.Equal(HttpStatusCode.NoContent, await Edit("迷霧之子", new { name = "迷霧之子三部曲", addAliases = new[] { "迷霧之子" }, removeAliases = new[] { "Mistborn" } }));
        Assert.Equal(["迷霧之子"], await Aliases("迷霧之子三部曲"));

        // 主系列也可以；把底下全部移出時主系列會消失，別名就不用存
        await u.Post("/api/series/group", new { ids = new[] { Id(await Row("別套"), "id") }, mainName = "宇宙" });
        Assert.Equal(HttpStatusCode.NoContent, await Edit("宇宙", new { name = "宇宙", addAliases = new[] { "Cosmere" } }, main: true));
        Assert.Equal(["乙"], Titles(await u.Get("/api/books?q=cosmere")));
        Assert.Equal(HttpStatusCode.NoContent, await Edit("宇宙", new { name = "宇宙", addAliases = new[] { "另一個" }, remove = new[] { Id(await Row("別套"), "id") } }, main: true));
        Assert.Equal(2, (await u.Get("/api/series")).GetArrayLength());
    }

    [Fact]
    public async Task 新增書時一起加標籤和推薦人()
    {
        var u = await api.UserAsync();
        object New(string? isbn, params string[] tags) => new { isbn, title = "新書", kind = "paper", tags, authors = new[] { new { name = "甲" + _tag, role = "著" }, new { name = "乙" + _tag, role = "推薦人" } } };
        var isbn = NewIsbn();
        var book = await u.Post("/api/books", New(isbn, " 錯印版 ", "#錯印版", ""));
        var work = await u.Get($"/api/works/{Id(book, "workId")}");
        Assert.Equal("錯印版", Assert.Single(work.GetProperty("tags").EnumerateArray()).GetString());
        Assert.Equal(["著", "推薦人"], work.GetProperty("editions")[0].GetProperty("authors").EnumerateArray().Select(a => a.GetProperty("role").GetString()!));

        // 已經有這本：只多一個版本，標籤不變
        Assert.False((await u.Post("/api/books", New(isbn, "別的"))).GetProperty("isNew").GetBoolean());
        Assert.Equal(1, (await u.Get("/api/tags")).GetArrayLength());

        // 標籤太長就整本都不存
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Post, "/api/books", New(NewIsbn(), new string('長', 51))));
        Assert.Equal(1, (await u.Get("/api/books")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task 新增書時一起加書名的別名()
    {
        var u = await api.UserAsync();
        var isbn = NewIsbn();
        object New(params string[] aliases) => new { isbn, title = "魔戒", kind = "paper", aliases, authors = new[] { new { name = "甲" + _tag, role = "審訂" } } };
        var book = await u.Post("/api/books", New(" 指環王 ", "指環王", "", "魔戒"));
        var work = await u.Get($"/api/works/{Id(book, "workId")}");
        Assert.Equal("指環王", Assert.Single(work.GetProperty("aliases").EnumerateArray()).GetString());   // 和書名相同的不算
        Assert.Equal("審訂", work.GetProperty("editions")[0].GetProperty("authors")[0].GetProperty("role").GetString());
        Assert.Equal(1, (await u.Get("/api/books?q=" + Uri.EscapeDataString("指環王"))).GetProperty("total").GetInt32());

        // 已經有這本：只多一個版本，別名不變
        Assert.False((await u.Post("/api/books", New("別的"))).GetProperty("isNew").GetBoolean());
        Assert.Equal(1, (await u.Get($"/api/works/{Id(book, "workId")}")).GetProperty("aliases").GetArrayLength());
    }

    [Fact]
    public async Task 每一本有自己的說明()
    {
        var u = await api.UserAsync();
        var isbn = NewIsbn();
        object New(string? note) => new { isbn, title = "指南", kind = "paper", location = "書房", copyNote = note };
        var book = await u.Post("/api/books", New(" 錯印版：HANDDOOK "));
        await u.Post("/api/books", New(null));   // 同一個 ISBN 的更正版
        async Task<JsonElement[]> Copies() => [.. (await u.Get($"/api/works/{Id(book, "workId")}")).GetProperty("editions")[0].GetProperty("copies").EnumerateArray()];
        async Task<string[]> Notes() => [.. (await Copies()).Select(c => c.GetProperty("note").GetString()!)];
        Assert.Equal(["錯印版：HANDDOOK", ""], await Notes());

        var found = Assert.Single((await u.Get("/api/books?q=handdook")).GetProperty("items").EnumerateArray());
        Assert.Equal("錯印版：HANDDOOK", found.GetProperty("editions")[0].GetProperty("copies")[0].GetProperty("note").GetString());

        var ids = (await Copies()).Select(c => Id(c, "id")).ToArray();
        Task<HttpStatusCode> Edit(object first, object second) => u.Status(HttpMethod.Put, $"/api/books/{Id(book, "id")}", new { isbn, title = "指南", copies = new[] { first, second } });
        // 還沒更新的前端不會送說明，要保留原本的
        Assert.Equal(HttpStatusCode.NoContent, await Edit(new { id = ids[0], kind = "paper" }, new { id = ids[1], kind = "paper", note = "更正版" }));
        Assert.Equal(["錯印版：HANDDOOK", "更正版"], await Notes());
        Assert.Equal(HttpStatusCode.NoContent, await Edit(new { id = ids[0], kind = "paper", note = "" }, new { id = ids[1], kind = "paper" }));
        Assert.Equal(["", "更正版"], await Notes());
    }

    [Fact]
    public async Task 自訂標籤()
    {
        var u = await api.UserAsync();
        var one = await u.Post("/api/books", Book("星海"));
        var two = await u.Post("/api/books", Book("山徑"));
        Task<HttpStatusCode> Tag(JsonElement book, params string[] tags) => u.Status(HttpMethod.Put, $"/api/works/{Id(book, "workId")}/tags", new { tags });
        async Task<string> Tags() => string.Join(' ', (await u.Get("/api/tags")).EnumerateArray().Select(t => $"{t.GetProperty("name").GetString()}{t.GetProperty("count").GetInt32()}"));

        Assert.Equal(HttpStatusCode.NoContent, await Tag(one, " 科幻 ", "#科幻", "", "想重看"));
        Assert.Equal(HttpStatusCode.NoContent, await Tag(two, "科幻", "散文"));
        Assert.Equal("科幻2 想重看1 散文1", string.Join(' ', (await Tags()).Split(' ').OrderByDescending(t => t[^1]).ThenBy(t => t, StringComparer.Ordinal)));
        Assert.Equal(["星海"], Titles(await u.Get($"/api/books?tag={Uri.EscapeDataString("想重看")}")));
        Assert.Equal(["山徑", "星海"], Titles(await u.Get($"/api/books?q={Uri.EscapeDataString("科幻")}")).Order(StringComparer.Ordinal));
        var row = Assert.Single((await u.Get($"/api/books?tag={Uri.EscapeDataString("散文")}")).GetProperty("items").EnumerateArray());
        Assert.Equal(2, row.GetProperty("tags").GetArrayLength());
        Assert.Equal(2, (await u.Get($"/api/works/{Id(one, "workId")}")).GetProperty("tags").GetArrayLength());

        // 改成已經有的名稱：合併，同一本書不會重複
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Post, "/api/tags/rename", new { name = "散文", newName = "科幻" }));
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Post, "/api/tags/rename", new { name = "想重看", newName = "重讀" }));
        Assert.Equal("科幻2 重讀1", await Tags());
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Post, "/api/tags/rename", new { name = "科幻", newName = "" }));
        Assert.Equal("重讀1", await Tags());

        Assert.Equal(HttpStatusCode.BadRequest, await Tag(one, new string('長', 51)));
        Assert.Equal(HttpStatusCode.NoContent, await Tag(one));
        Assert.Equal("", await Tags());
    }

    [Fact]
    public async Task 編輯書()
    {
        var u = await api.UserAsync();
        var (isbn, taken) = (NewIsbn(), NewIsbn());
        await u.Post("/api/books", Book("別本", taken));
        await u.Post("/api/import/readmoo", new { items = new[] { new { externalId = "e1", title = "打錯的書名", authors = new[] { new { name = "甲" + _tag, role = "著" }, new { name = "乙" + _tag, role = "譯" } }, series = "舊系列" } } });
        var work = (await u.Get("/api/books?q=" + Uri.EscapeDataString("打錯"))).GetProperty("items")[0];
        async Task<JsonElement> Edition() => (await u.Get($"/api/works/{Id(work, "workId")}")).GetProperty("editions")[0];
        var before = await Edition();
        var (url, copy) = ($"/api/books/{Id(before, "id")}", Id(before.GetProperty("copies")[0], "id"));

        // 作者對調順序並換掉職責，加一個紙本
        object Edit(string title = "正確的書名", string? number = null, object[]? copies = null) => new
        {
            title, isbn = number, authors = new[] { new { name = "乙" + _tag, role = "譯" }, new { name = "甲" + _tag, role = "編" } }, publisher = "新社" + _tag, series = "新系列", seriesNo = 3, pubDate = "2025-01", note = "簽名本",
            copies = copies ?? [new { id = copy, kind = "ebook", platform = "讀墨" }, new { kind = "paper", location = "書房" }],
        };
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Put, url, Edit(number: isbn)));
        var after = await Edition();
        Assert.Equal(("正確的書名", isbn, "新社" + _tag, "2025-01", "簽名本"), (after.GetProperty("title").GetString(), after.GetProperty("isbn").GetString(), after.GetProperty("publisher").GetString(), after.GetProperty("pubDate").GetString(), after.GetProperty("note").GetString()));
        Assert.Equal(["乙" + _tag + "譯", "甲" + _tag + "編"], after.GetProperty("authors").EnumerateArray().Select(a => a.GetProperty("name").GetString() + a.GetProperty("role").GetString()));
        Assert.Equal(["新系列"], after.GetProperty("series").EnumerateArray().Select(s => s.GetString()!));
        Assert.Equal(2, after.GetProperty("copies").GetArrayLength());

        // 再匯入一次還認得出是同一本
        var again = await u.Post("/api/import/readmoo", new { items = new[] { new { externalId = "e1", title = "打錯的書名" } } });
        Assert.Equal(1, again.GetProperty("unchanged").GetInt32());

        Assert.Equal(HttpStatusCode.Conflict, await u.Status(HttpMethod.Put, url, Edit(number: taken)));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Put, url, Edit(title: " ")));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Put, url, Edit(number: "123")));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Put, url, Edit(copies: [])));
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Put, url, Edit(copies: [new { id = copy, kind = "ebook" }])));
        after = await Edition();
        Assert.Equal(copy, Id(Assert.Single(after.GetProperty("copies").EnumerateArray()), "id"));
        Assert.Equal(JsonValueKind.Null, after.GetProperty("isbn").ValueKind);

        // 完讀日可以自己填
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Put, $"/api/works/{Id(work, "workId")}/status", new { status = "finished", finishedOn = "2020-02-29" }));
        Assert.Equal("2020-02-29", (await u.Get($"/api/works/{Id(work, "workId")}")).GetProperty("finishedOn").GetString());
    }

    [Fact]
    public async Task 詳細資料()
    {
        var (admin, u) = (await api.UserAsync(admin: true), await api.UserAsync());
        var book = await u.Post("/api/books", Book("星海", series: "本傳", no: 1.5m, status: "finished"));
        await u.Post("/api/series/group", new { ids = new[] { Id(Named(await u.Get("/api/series"), "本傳"), "id") }, mainName = "宇宙" });
        await admin.Post("/api/authors/link", new { nameIds = new[] { Id(Named((await u.Get("/api/authors")).GetProperty("names"), "筆名甲" + _tag), "id") }, newName = "本名" + _tag });

        var work = await u.Get($"/api/works/{Id(book, "workId")}");
        Assert.Equal("finished", work.GetProperty("status").GetString());
        Assert.Equal(DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd"), work.GetProperty("finishedOn").GetString());
        var edition = Assert.Single(work.GetProperty("editions").EnumerateArray());
        Assert.Equal(["宇宙", "本傳"], edition.GetProperty("series").EnumerateArray().Select(s => s.GetString()!));
        Assert.Equal(1.5m, edition.GetProperty("seriesNo").GetDecimal());
        Assert.Equal("青空" + _tag, edition.GetProperty("publisher").GetString());
        var authors = edition.GetProperty("authors");
        Assert.Equal(("筆名甲" + _tag, "著", "本名" + _tag), (authors[0].GetProperty("name").GetString(), authors[0].GetProperty("role").GetString(), authors[0].GetProperty("canonical").GetString()));
        Assert.Equal("譯", authors[1].GetProperty("role").GetString());
        Assert.Equal(1, edition.GetProperty("copies").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, await u.Status(HttpMethod.Get, $"/api/works/{Guid.NewGuid()}"));
    }

    [Fact]
    public async Task 刪除書會清掉作品和持有版本()
    {
        var u = await api.UserAsync();
        var book = await u.Post("/api/books", Book("要刪的書"));
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Delete, $"/api/books/{Id(book, "id")}"));
        Assert.Equal(HttpStatusCode.NotFound, await u.Status(HttpMethod.Delete, $"/api/books/{Id(book, "id")}"));
        foreach (var table in new[] { "book", "work", "copy", "book_author" })
            Assert.Equal(0L, await api.ScalarAsync($"select count(*) from {table} where owner_id = '{u.Id}'"));
    }

    [Fact]
    public async Task 不正確的輸入回400()
    {
        var u = await api.UserAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Post, "/api/books", Book("書", kind: "audio")));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Post, "/api/books", Book("書", status: "dropped")));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Post, "/api/books", Book(" ")));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Post, "/api/books", Book("書", isbn: "9780306406158")));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Get, "/api/lookup/4710000000000"));
        Assert.Equal(HttpStatusCode.BadRequest, await u.Status(HttpMethod.Post, "/api/works/link", new { workIds = new[] { Guid.NewGuid() } }));
        Assert.Equal(0, (await u.Get("/api/books")).GetProperty("total").GetInt64());
    }

    // ── 版本與狀態 ──

    [Fact]
    public async Task 連結取最前面的進度拆開後各自保留()
    {
        var u = await api.UserAsync();
        var paper = await u.Post("/api/books", Book("河"));
        var ebook = await u.Post("/api/books", Book("河：增訂版", kind: "ebook"));
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Put, $"/api/works/{Id(ebook, "workId")}/status", new { status = "finished" }));
        var suggestion = Assert.Single(ebook.GetProperty("similar").EnumerateArray());

        await u.Post("/api/works/link", new { workIds = new[] { Id(suggestion, "workA"), Id(suggestion, "workB") } });
        var linked = Assert.Single((await u.Get("/api/books")).GetProperty("items").EnumerateArray());
        Assert.Equal("finished", linked.GetProperty("status").GetString());
        Assert.Equal(2, linked.GetProperty("editions").GetArrayLength());
        Assert.Empty((await u.Get("/api/works/suggestions")).EnumerateArray());

        await u.Post($"/api/books/{Id(ebook, "id")}/split", new { });
        var apart = (await u.Get("/api/books")).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, apart.Count);
        Assert.All(apart, b => Assert.Equal("finished", b.GetProperty("status").GetString()));

        // 拆開後改其中一本，不影響另一本；改回未讀會清掉完讀日
        Assert.Equal(HttpStatusCode.NoContent, await u.Status(HttpMethod.Put, $"/api/works/{Id(paper, "workId")}/status", new { status = "unread" }));
        var unread = Assert.Single((await u.Get("/api/books?status=unread")).GetProperty("items").EnumerateArray());
        Assert.Equal("河", unread.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, unread.GetProperty("finishedOn").ValueKind);
        Assert.Equal(["河：增訂版"], Titles(await u.Get("/api/books?status=finished")));
    }

    [Fact]
    public async Task 重複匯入不會重複而且狀態不倒退()
    {
        var u = await api.UserAsync();
        var isbn = NewIsbn();
        await u.Post("/api/books", Book("已經有的書", isbn));
        object Items(string status, string? done) => new
        {
            items = new object[]
            {
                new { externalId = "1", title = "新書", authors = new[] { new { name = "作者" + _tag, role = "" } }, publisher = "社" + _tag, series = "套書", status, finishedOn = done, coverUrl = "http://example.com/x.jpg" },
                new { externalId = "2", title = "別的書名", isbn, status = "unread" },
                new { externalId = "2", title = "重複的編號" },
                new { externalId = "3", title = " " },
            },
        };
        async Task<string> Import(string status, string? done = null)
        {
            var r = await u.Post("/api/import/readmoo", Items(status, done));
            return string.Join('/', new[] { "added", "attached", "updated", "unchanged" }.Select(k => r.GetProperty(k).GetInt32()));
        }

        Assert.Equal("1/1/0/0", await Import("reading"));
        Assert.Equal("0/0/1/1", await Import("finished", "2026-05-01"));
        Assert.Equal("0/0/0/2", await Import("unread"));
        var books = (await u.Get("/api/books")).GetProperty("items").EnumerateArray().ToDictionary(b => b.GetProperty("title").GetString()!);
        Assert.Equal(2, books.Count);
        Assert.Equal("2026-05-01", books["新書"].GetProperty("finishedOn").GetString());
        Assert.Equal(JsonValueKind.Null, books["新書"].GetProperty("coverUrl").ValueKind);   // 只收 https
        Assert.Equal("ebook,paper", books["已經有的書"].GetProperty("kinds").GetString());
    }

    [Fact]
    public async Task 各個電子書平台分開記()
    {
        var u = await api.UserAsync();
        object Items(object? no = null) => new { items = new[] { new { externalId = "B000000001", title = "同一個編號", series = "套書", seriesNo = no } } };
        foreach (var source in new[] { "kobo", "kindle-us", "kindle-jp" })
        {
            Assert.Equal(1, (await u.Post($"/api/import/{source}", Items(1.5))).GetProperty("added").GetInt32());
            Assert.Equal(1, (await u.Post($"/api/import/{source}", Items(9))).GetProperty("unchanged").GetInt32());   // 重複匯入
        }
        var books = (await u.Get("/api/books")).GetProperty("items").EnumerateArray().ToArray();
        Assert.All(books, b => Assert.Equal(1.5m, b.GetProperty("seriesNo").GetDecimal()));
        var platforms = books.SelectMany(b => b.GetProperty("editions").EnumerateArray()).SelectMany(e => e.GetProperty("copies").EnumerateArray()).Select(c => c.GetProperty("platform").GetString()!);
        Assert.Equal(new[] { "Kindle 日本", "Kindle 美國", "Kobo" }.Order(StringComparer.Ordinal), platforms.Order(StringComparer.Ordinal));

        await u.Post("/api/import/kobo", new { items = new[] { new { externalId = "x", title = "集數不合理", series = "套書", seriesNo = -1 } } });
        Assert.Contains((await u.Get("/api/books")).GetProperty("items").EnumerateArray(), b => b.GetProperty("title").GetString() == "集數不合理" && b.GetProperty("seriesNo").ValueKind == JsonValueKind.Null);
        Assert.Equal(HttpStatusCode.NotFound, await u.Status(HttpMethod.Post, "/api/import/unknown", Items()));
    }

    // ── 別名 ──

    [Theory, InlineData("authors", "筆名甲", "personId"), InlineData("publishers", "青空", "publisherId")]
    public async Task 管理員的別名影響所有人一般使用者只影響自己(string kind, string printed, string targetKey)
    {
        var (admin, a, b) = (await api.UserAsync(admin: true), await api.UserAsync(), await api.UserAsync());
        await a.Post("/api/books", Book("甲"));
        await b.Post("/api/books", Book("乙"));
        async Task<JsonElement> Name(TestUser u) => Named((await u.Get($"/api/{kind}")).GetProperty("names"), printed + _tag);
        async Task<Guid> Target(string name) => Id(Named((await a.Get($"/api/{kind}")).GetProperty("targets"), name + _tag), "id");
        var ids = new[] { Id(await Name(a), "id") };

        await admin.Post($"/api/{kind}/link", new { nameIds = ids, newName = "預設" + _tag });
        var shared = await Target("預設");
        Assert.Equal(shared, Id(await Name(a), targetKey));
        Assert.Equal(shared, Id(await Name(b), targetKey));

        // 連設兩次，確認會取代舊的覆寫
        await b.Post($"/api/{kind}/link", new { nameIds = ids, newName = "暫時" + _tag });
        await b.Post($"/api/{kind}/link", new { nameIds = ids, newName = "乙的" + _tag });
        var own = await Name(b);
        Assert.Equal(await Target("乙的"), Id(own, targetKey));
        Assert.True(own.GetProperty("isOverride").GetBoolean());
        Assert.Equal(shared, Id(await Name(a), targetKey));

        // 用「乙的」搜尋：只有乙找得到
        Assert.Equal(["乙"], Titles(await b.Get($"/api/books?q={Uri.EscapeDataString("乙的" + _tag)}")));
        Assert.Empty(Titles(await a.Get($"/api/books?q={Uri.EscapeDataString("乙的" + _tag)}")));

        // 取消：一般使用者回到共用預設值，管理員則清掉預設值。書上印的名稱始終不變
        await b.Post($"/api/{kind}/link", new { nameIds = ids });
        Assert.Equal(shared, Id(await Name(b), targetKey));
        await admin.Post($"/api/{kind}/link", new { nameIds = ids });
        Assert.Equal(JsonValueKind.Null, (await Name(a)).GetProperty(targetKey).ValueKind);
    }

    [Theory, InlineData("authors", "personId"), InlineData("publishers", "publisherId")]
    public async Task 編輯現有的對應(string kind, string targetKey)
    {
        var (admin, a, b) = (await api.UserAsync(admin: true), await api.UserAsync(), await api.UserAsync());
        foreach (var n in new[] { "一", "二", "三" }) await a.Post("/api/books", Book("甲" + n, author: n, publisher: n));
        await b.Post("/api/books", Book("乙", author: "一", publisher: "一"));
        async Task<JsonElement> Name(TestUser u, string n) => Named((await u.Get($"/api/{kind}")).GetProperty("names"), n + _tag);
        async Task<string?> Target(TestUser u, string n) => (await Name(u, n)).GetProperty(targetKey) is { ValueKind: JsonValueKind.String } id
            ? (await u.Get($"/api/{kind}")).GetProperty("targets").EnumerateArray().Single(t => Id(t, "id") == id.GetGuid()).GetProperty("name").GetString()!.Replace(_tag, "") : null;
        Guid[] ids = [Id(await Name(a, "一"), "id"), Id(await Name(a, "二"), "id"), Id(await Name(a, "三"), "id")];
        await admin.Post($"/api/{kind}/link", new { nameIds = ids[..2], newName = "代表" + _tag });
        var target = Id(await Name(a, "一"), targetKey);
        Task<HttpStatusCode> Edit(TestUser u, Guid id, string name, Guid[]? add = null, Guid[]? remove = null) =>
            u.Status(HttpMethod.Put, $"/api/{kind}/{id}", new { name = name == "" ? "" : name + _tag, add, remove });

        // 管理員：改名、移出、加入，對所有人生效，而且還是同一個對象
        Assert.Equal(HttpStatusCode.NoContent, await Edit(admin, target, "新代表", add: [ids[2]], remove: [ids[1]]));
        Assert.Equal(("新代表", null, "新代表"), (await Target(a, "一"), await Target(a, "二"), await Target(a, "三")));
        Assert.Equal(target, Id(await Name(b, "一"), targetKey));

        // 一般使用者改名：只影響自己，沒列出來的名稱也一起跟著
        Assert.Equal(HttpStatusCode.NoContent, await Edit(a, target, "甲的叫法", add: [ids[1]]));
        Assert.Equal(("甲的叫法", "甲的叫法", "甲的叫法"), (await Target(a, "一"), await Target(a, "二"), await Target(a, "三")));
        Assert.Equal("新代表", await Target(b, "一"));

        // 移出：回到共用預設值。連共用預設值都要拿掉時，變成只代表自己
        var own = Id(await Name(a, "一"), targetKey);
        Assert.Equal(HttpStatusCode.NoContent, await Edit(a, own, "甲的叫法", remove: [ids[0], ids[1]]));
        Assert.Equal(("新代表", null, "甲的叫法"), (await Target(a, "一"), await Target(a, "二"), await Target(a, "三")));
        Assert.Equal(HttpStatusCode.NoContent, await Edit(a, target, "新代表", remove: [ids[0]]));
        Assert.Equal("一", await Target(a, "一"));
        Assert.Equal("新代表", await Target(b, "一"));

        // 改成別人已經在用的名稱：併過去
        await admin.Post($"/api/{kind}/link", new { nameIds = new[] { ids[1] }, newName = "另一個" + _tag });
        Assert.Equal(HttpStatusCode.NoContent, await Edit(admin, target, "另一個"));
        Assert.Equal(("另一個", "另一個"), (await Target(b, "一"), await Target(a, "二")));

        Assert.Equal(HttpStatusCode.BadRequest, await Edit(admin, target, ""));
        Assert.Equal(HttpStatusCode.NotFound, await Edit(admin, Guid.NewGuid(), "沒有"));
    }

    [Theory, InlineData("authors", "personId"), InlineData("publishers", "publisherId")]
    public async Task 可以加書上沒有的別名(string kind, string targetKey)
    {
        var (admin, a, b) = (await api.UserAsync(admin: true), await api.UserAsync(), await api.UserAsync());
        foreach (var u in new[] { a, b }) await u.Post("/api/books", Book("書", author: "印的", publisher: "印的"));
        async Task<string[]> Names(TestUser u) => [.. (await u.Get($"/api/{kind}")).GetProperty("names").EnumerateArray()
            .Where(n => n.GetProperty("name").GetString()!.EndsWith(_tag)).Where(n => !n.GetProperty("name").GetString()!.StartsWith("譯者"))
            .Select(n => n.GetProperty("name").GetString()!.Replace(_tag, "") + (n.GetProperty("inBooks").GetBoolean() ? "" : "*")).Order(StringComparer.Ordinal)];
        async Task<JsonElement> Name(TestUser u, string n) => Named((await u.Get($"/api/{kind}")).GetProperty("names"), n + _tag);
        async Task<string[]> Find(TestUser u, string q) => Titles(await u.Get($"/api/books?q={Uri.EscapeDataString(q + _tag)}"));
        var printed = Id(await Name(a, "印的"), "id");

        // 一般使用者：只有自己找得到。空白和重複的不算
        await a.Post($"/api/{kind}/link", new { nameIds = new[] { printed }, newName = "本名" + _tag, aliases = new[] { $" 小名{_tag} ", "小名" + _tag, " " } });
        Assert.Equal(["印的", "小名*"], await Names(a));
        Assert.Equal(["印的"], await Names(b));
        Assert.Equal(["書"], await Find(a, "小名"));
        Assert.Empty(await Find(b, "小名"));

        // 編輯時再加一個、拿掉一個
        var target = Id(await Name(a, "印的"), targetKey);
        Assert.Equal(HttpStatusCode.NoContent, await a.Status(HttpMethod.Put, $"/api/{kind}/{target}", new { name = "本名" + _tag, remove = new[] { Id(await Name(a, "小名"), "id") }, aliases = new[] { "英文名" + _tag } }));
        Assert.Equal(["印的", "英文名*"], await Names(a));
        Assert.Empty(await Find(a, "小名"));
        Assert.Equal(["書"], await Find(a, "英文名"));

        // 管理員加的所有人都有，拿掉對應之後就不再列出
        await admin.Post($"/api/{kind}/link", new { nameIds = new[] { printed }, newName = "共用" + _tag, aliases = new[] { "小名" + _tag } });
        Assert.Equal(["印的", "小名*"], await Names(b));
        Assert.Equal(["書"], await Find(b, "小名"));
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Put, $"/api/{kind}/{Id(await Name(b, "印的"), targetKey)}", new { name = "共用" + _tag, remove = new[] { Id(await Name(b, "小名"), "id") } }));
        Assert.Equal(["印的"], await Names(b));
        Assert.Equal(["印的", "英文名*"], await Names(a));
    }

    [Fact]
    public async Task 編輯集團和改名時保留集團()
    {
        var (admin, u) = (await api.UserAsync(admin: true), await api.UserAsync());
        foreach (var n in new[] { "青空", "綠野", "山海" }) await u.Post("/api/books", Book(n + "的書", publisher: n));
        async Task<JsonElement> List(string kind) => (await u.Get("/api/publishers")).GetProperty(kind);
        async Task<Guid> NameId(string n) => Id(Named(await List("names"), n + _tag), "id");
        await admin.Status(HttpMethod.Post, "/api/publishers/group", new { nameIds = new[] { await NameId("青空"), await NameId("綠野") }, groupName = "集團" + _tag });
        var group = Id(Named(await List("groups"), "集團" + _tag), "id");
        async Task<string[]> Books(Guid g) => [.. Titles(await u.Get($"/api/books?group={g}")).Order(StringComparer.Ordinal)];

        var edit = new { name = "新集團" + _tag, add = new[] { await NameId("山海") }, remove = new[] { await NameId("綠野") } };
        Assert.Equal(HttpStatusCode.Forbidden, await u.Status(HttpMethod.Put, $"/api/publishers/groups/{group}", edit));
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Put, $"/api/publishers/groups/{group}", edit));
        Assert.Equal(group, Id(Named(await List("groups"), "新集團" + _tag), "id"));
        Assert.Equal(["山海的書", "青空的書"], await Books(group));

        // 出版社改名，或併到沒有集團的同名出版社，都還在集團裡
        await admin.Post("/api/publishers/link", new { nameIds = new[] { await NameId("綠野") }, newName = "空的" + _tag });
        await admin.Post("/api/publishers/link", new { nameIds = new[] { await NameId("綠野") } });
        var sky = Id(Named(await List("targets"), "青空" + _tag), "id");
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Put, $"/api/publishers/{sky}", new { name = "空的" + _tag }));
        Assert.Equal(["山海的書", "青空的書"], await Books(group));

        // 改成另一個集團的名稱：併過去
        await admin.Status(HttpMethod.Post, "/api/publishers/group", new { nameIds = new[] { await NameId("綠野") }, groupName = "另一個" + _tag });
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Put, $"/api/publishers/groups/{group}", new { name = "另一個" + _tag }));
        Assert.Equal(["山海的書", "綠野的書", "青空的書"], await Books(Id(Named(await List("groups"), "另一個" + _tag), "id")));
        Assert.DoesNotContain((await List("groups")).EnumerateArray(), g => Id(g, "id") == group);
    }

    [Fact]
    public async Task 只有管理員能設定集團()
    {
        var (admin, u) = (await api.UserAsync(admin: true), await api.UserAsync());
        await u.Post("/api/books", Book("書一"));
        await u.Post("/api/books", Book("書二", publisher: "綠野"));
        await u.Post("/api/books", Book("書三", publisher: "無關"));
        async Task<JsonElement> List(string kind) => (await u.Get("/api/publishers")).GetProperty(kind);
        async Task<Guid> NameId(string name) => Id(Named(await List("names"), name + _tag), "id");
        async Task<JsonElement> Publisher(string name) => Named(await List("targets"), name + _tag);
        Guid[] ids = [await NameId("青空"), await NameId("綠野")];
        const string url = "/api/publishers/group";
        var set = new { nameIds = ids, groupName = "集團" + _tag };
        // 青空已經對應到別的名稱，綠野還沒對應過
        await admin.Post("/api/publishers/link", new { nameIds = new[] { ids[0] }, newName = "青空社" + _tag });

        Assert.Equal(HttpStatusCode.Forbidden, await u.Status(HttpMethod.Post, url, set));
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Post, url, set));
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Post, url, set));   // 重複設定不會多建出版社或集團
        var group = Id(Named(await List("groups"), "集團" + _tag), "id");
        Assert.Equal(group, Id(await Publisher("青空社"), "groupId"));
        Assert.Equal(group, Id(await Publisher("綠野"), "groupId"));
        Assert.Equal(["書一", "書二"], Titles(await u.Get($"/api/books?group={group}")));
        Assert.Equal(JsonValueKind.Null, Named(await List("names"), "無關" + _tag).GetProperty("publisherId").ValueKind);

        // 取消對應後再設一次，會用回原本同名的出版社
        await admin.Post("/api/publishers/link", new { nameIds = new[] { ids[1] } });
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Post, url, set));
        Assert.Equal(Id(await Publisher("綠野"), "id"), Id(Named(await List("names"), "綠野" + _tag), "publisherId"));

        // 移出集團不影響「同一家」的對應，也不會替沒對應的名稱建立出版社
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Post, url, new { nameIds = new[] { ids[0], await NameId("無關") }, groupName = "" }));
        Assert.Equal(JsonValueKind.Null, (await Publisher("青空社")).GetProperty("groupId").ValueKind);
        Assert.Equal(Id(await Publisher("青空社"), "id"), Id(Named(await List("names"), "青空" + _tag), "publisherId"));
        Assert.Equal(JsonValueKind.Null, Named(await List("names"), "無關" + _tag).GetProperty("publisherId").ValueKind);
        Assert.Equal(["書二"], Titles(await u.Get($"/api/books?group={group}")));
    }

    // ── 查書與登入 ──

    [Fact]
    public async Task 查ISBN用國圖資料並快取()
    {
        var u = await api.UserAsync();
        await using var app = api.CreateApp();
        u = u with { Http = Clone(u, app) };
        foreach (var _ in new[] { 1, 2 })
        {
            var info = (await u.Get($"/api/lookup/{ApiFixture.NclIsbn}")).GetProperty("info");
            Assert.Equal("國圖的書", info.GetProperty("title").GetString());
            Assert.Equal(["某作者", "某譯者"], info.GetProperty("authors").EnumerateArray().Select(a => a.GetProperty("name").GetString()!));
        }
        Assert.Equal(1, app.Web.OpenLibraryCalls);   // 第二次走快取
        Assert.Equal([("書系甲", null), ("書系乙", 8m)], Hints((await u.Get($"/api/lookup/{ApiFixture.NclIsbn}")).GetProperty("info")));

        Assert.Equal(JsonValueKind.Null, (await u.Get($"/api/lookup/{NewIsbn()}")).GetProperty("info").ValueKind);
    }

    private static (string, decimal?)[] Hints(JsonElement info) =>
        [.. info.GetProperty("series").EnumerateArray().Select(s => (s.GetProperty("name").GetString()!, s.GetProperty("no").ValueKind == JsonValueKind.Null ? (decimal?)null : s.GetProperty("no").GetDecimal()))];

    [Fact]
    public async Task 圖書館編目的書以Google的書名和國圖的出版社為主()
    {
        await using var app = api.CreateApp(googleBooksKey: "fake");
        app.Web.GoogleBooks = _ => $$"""{"items":[{"volumeInfo":{"title":"編目的書 (3)","authors":["甲"],"publisher":"Guo tu","industryIdentifiers":[{"identifier":"{{ApiFixture.CatalogIsbn}}"}]} }]}""";
        var u = await api.UserAsync();
        var info = (await (u with { Http = Clone(u, app) }).Get($"/api/lookup/{ApiFixture.CatalogIsbn}")).GetProperty("info");
        Assert.Equal(["編目的書 (3)", "國圖出版社", "2020"], new[] { "title", "publisher", "pubDate" }.Select(p => info.GetProperty(p).GetString()));
        Assert.Equal([("編目的書", 3m), ("書系丙", null)], Hints(info));
        Assert.Equal([("甲", "著"), ("某譯者", "譯")], Credits(info));   // Google 不分職責，譯者用國圖的補
        Assert.False(info.TryGetProperty("fromCatalog", out _));
    }

    private static (string, string)[] Credits(JsonElement info) =>
        [.. info.GetProperty("authors").EnumerateArray().Select(a => (a.GetProperty("name").GetString()!, a.GetProperty("role").GetString()!))];

    private Task Catalog(long isbn, string title, string authors, string category = "", bool restricted = false) => api.ExecuteAsync(
        $"insert into catalog_book values ({isbn}, '{title}', '{authors}', '尖端出版', '浮文字', '2020-05', 'Original', '{category}', {restricted})");

    [Fact]
    public async Task 出版社目錄補上譯者和原文書名()
    {
        var isbn = long.Parse(NewIsbn());
        await Catalog(isbn, "目錄的書(03)", """[{"name":"某甲","role":"著"},{"name":"某乙","role":"譯"}]""", "輕小說", true);
        await using var app = api.CreateApp(googleBooksKey: "fake");
        app.Web.GoogleBooks = _ => $$"""{"items":[{"volumeInfo":{"title":"Mu lu","authors":["Mou Jia"],"publisher":"Jian duan","imageLinks":{"thumbnail":"http://example.com/a.jpg"},"industryIdentifiers":[{"identifier":"{{isbn}}"}]} }]}""";
        var u = await api.UserAsync();
        u = u with { Http = Clone(u, app) };
        foreach (var _ in new[] { 1, 2 })   // 第二次是快取，欄位要一樣
        {
            var info = (await u.Get($"/api/lookup/{isbn}")).GetProperty("info");
            Assert.Equal(["目錄的書(03)", "尖端出版", "2020-05", "Original", "輕小說", "https://example.com/a.jpg", "城邦、Google Books"],
                new[] { "title", "publisher", "pubDate", "originalTitle", "category", "coverUrl", "source" }.Select(p => info.GetProperty(p).GetString()));
            Assert.Equal([("某甲", "著"), ("某乙", "譯")], Credits(info));
            Assert.Equal([("目錄的書", 3m), ("浮文字", null)], Hints(info));
            Assert.True(info.GetProperty("restricted").GetBoolean());
        }
    }

    [Fact]
    public async Task 國圖和出版社目錄都有時以國圖為主()
    {
        await Catalog(ApiFixture.ExtraIsbn, "目錄的書名", """[{"name":"某作者","role":"著"},{"name":"某丙","role":"繪"}]""", "輕小說");
        var u = await api.UserAsync();
        var info = (await u.Get($"/api/lookup/{ApiFixture.ExtraIsbn}")).GetProperty("info");
        Assert.Equal(["有其他欄位的書", "國圖出版社", "Original", "輕小說", "平裝首刷限定版"],
            new[] { "title", "publisher", "originalTitle", "category", "binding" }.Select(p => info.GetProperty(p).GetString()));
        Assert.Equal([("某作者", "著"), ("某丙", "繪")], Credits(info));
        Assert.True(info.GetProperty("restricted").GetBoolean());
        Assert.False(info.GetProperty("ebook").GetBoolean());
    }

    [Fact]
    public async Task 檢查重複也查出版社目錄()
    {
        var u = await api.UserAsync();
        await u.Post("/api/books", new { title = "蒼天騎士(5)", kind = "paper" });
        var isbn = long.Parse(NewIsbn());
        await Catalog(isbn, "蒼天騎士(05)", "[]");
        var r = await u.Get($"/api/similar/{isbn}");
        Assert.Equal("蒼天騎士(05)", r.GetProperty("title").GetString());
        Assert.Equal("蒼天騎士(5)", Assert.Single(r.GetProperty("items").EnumerateArray()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task 照同系列的前一集找譯者()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        object Volume(string title, string series, decimal? no, params string[] translators) => new
        {
            title, series, seriesNo = no, kind = "paper",
            authors = translators.Select(t => new { name = t + _tag, role = "譯" }).Prepend(new { name = "某甲" + _tag, role = "著" }),
        };
        await a.Post("/api/books", Volume("測試 1", "測試系列", 1, "譯一"));
        await a.Post("/api/books", Volume("測試 3", "測試系列", 3, "譯三", "譯四"));
        await a.Post("/api/books", Volume("測試 4", "測試系列", 4));   // 沒有譯者
        await a.Post("/api/books", Volume("測試外傳", "測試外傳系列", null, "譯五"));
        await b.Post("/api/books", Volume("乙的書", "乙的系列", 1, "譯六"));
        async Task<string> Find(TestUser u, string name, string no = "")
        {
            var r = await u.Get($"/api/series/translators?name={Uri.EscapeDataString(name)}{(no == "" ? "" : "&no=" + no)}");
            return string.Join("、", r.GetProperty("names").EnumerateArray().Select(n => n.GetString()!.Replace(_tag, ""))) + "|" + r.GetProperty("title").GetString();
        }
        Assert.Equal("譯三、譯四|測試 3", await Find(a, "測試系列", "5"));
        Assert.Equal("譯一|測試 1", await Find(a, "測試系列", "2"));
        Assert.Equal("譯三、譯四|測試 3", await Find(a, "測試系列", "3"));
        Assert.Equal("譯一|測試 1", await Find(a, "測試系列", "0.5"));
        Assert.Equal("譯三、譯四|測試 3", await Find(a, " 測試系列 "));
        Assert.Equal("譯五|測試外傳", await Find(a, "測試外傳系列", "2"));
        Assert.Equal("|", await Find(a, "沒有這個系列", "2"));
        Assert.Equal("|", await Find(a, "乙的系列", "2"));   // 別人的系列不算
        await api.ExecuteAsync($"insert into series_alias (owner_id, name, series_id) select owner_id, '測試別名', id from series where name = '測試系列' and owner_id = '{a.Id}'");
        Assert.Equal("譯一|測試 1", await Find(a, "測試別名", "2"));
    }

    [Fact]
    public async Task 替缺譯者的書找譯者()
    {
        var (a, b) = (await api.UserAsync(), await api.UserAsync());
        object Volume(string title, decimal? no, string? isbn, params (string Name, string Role)[] authors) => new
        {
            title = title + _tag + "書", series = "補" + _tag + "系列", seriesNo = no, kind = "paper", isbn, publisher = "尖端出版", authors = authors.Select(x => new { name = x.Name + _tag, role = x.Role }),
        };
        var isbn = NewIsbn();
        await Catalog(long.Parse(isbn), "目錄" + _tag + "書", $$"""[{"name":"某甲{{_tag}}","role":"著"},{"name":"目錄譯者{{_tag}}","role":"譯"}]""");
        var one = Id(await a.Post("/api/books", Volume("補一" + _tag, 1, isbn, ("某甲", "著"), ("目錄譯者", "著"))), "id");
        var two = Id(await a.Post("/api/books", Volume("補二" + _tag, 2, null, ("某甲", "著"))), "id");
        var has = Id(await a.Post("/api/books", Volume("補三" + _tag, 3, null, ("某甲", "著"), ("某譯", "譯"))), "id");
        var single = Id(await a.Post("/api/books", new { title = "無關" + _tag + "書", kind = "paper" }), "id");
        var theirs = Id(await b.Post("/api/books", Volume("補四" + _tag, 4, null, ("某甲", "著"))), "id");

        var found = await a.Get("/api/translators");
        Assert.Equal(3, found.GetProperty("missing").GetInt32());
        string? Row(Guid id) => found.GetProperty("items").EnumerateArray().Where(i => Id(i, "bookId") == id)
            .Select(i => $"{i.GetProperty("kind").GetString()}|{string.Join("、", i.GetProperty("names").EnumerateArray().Select(n => n.GetString()))}|{i.GetProperty("source").GetString()}".Replace(_tag, "")).SingleOrDefault();
        Assert.Equal("isbn|目錄譯者|城邦", Row(one));
        Assert.Equal("guess|目錄譯者|城邦", Row(two));   // ISBN 對到的前一集比後面那一集優先
        Assert.Null(Row(has));
        Assert.Null(Row(single));
        Assert.Null(Row(theirs));
        Assert.Equal(0, (await b.Get("/api/translators")).GetProperty("items").GetArrayLength());   // 別人的書不當成依據

        var fill = new { items = new object[] { new { bookId = one, names = new[] { "目錄譯者" + _tag } }, new { bookId = two, names = new[] { " 新譯者" + _tag, "新譯者" + _tag, "" } }, new { bookId = single, names = new[] { "新譯者" + _tag } },
            new { bookId = has, names = new[] { "不該寫入" } }, new { bookId = theirs, names = new[] { "不該寫入" } }, new { bookId = Guid.NewGuid(), names = new[] { "不該寫入" } } } };
        Assert.Equal(3, (await a.Post("/api/translators", fill)).GetProperty("updated").GetInt32());
        async Task<string> Authors(Guid id) => (string)(await api.ScalarAsync($"select coalesce(string_agg(n.name || a.role, '、' order by a.position), '') from book_author a join author_name n on n.id = a.author_name_id where a.book_id = '{id}'"))!;
        Assert.Equal($"某甲{_tag}著、目錄譯者{_tag}譯", await Authors(one));   // 原本被列成作者
        Assert.Equal($"某甲{_tag}著、新譯者{_tag}譯", await Authors(two));
        Assert.Equal($"新譯者{_tag}譯", await Authors(single));
        Assert.Equal($"某甲{_tag}著、某譯{_tag}譯", await Authors(has));
        Assert.Equal($"某甲{_tag}著", await Authors(theirs));
        Assert.Equal(0, (await a.Post("/api/translators", fill)).GetProperty("updated").GetInt32());
        Assert.Equal(0, (await a.Post("/api/translators", new { })).GetProperty("updated").GetInt32());
        Assert.Equal(0, (await a.Get("/api/translators")).GetProperty("missing").GetInt32());
    }

    [Fact]
    public async Task 舊格式的查書快取會重新查()
    {
        var isbn = long.Parse(NewIsbn());
        await Catalog(isbn, "新查到的", """[{"name":"某甲","role":"著"}]""");
        await api.ExecuteAsync($$"""insert into lookup_cache values ({{isbn}}, '{"Title":"以前查到的","Authors":[{"Name":"某甲","Role":"著"}],"Publisher":"某社","PubDate":"","CoverUrl":null,"Source":"Google Books","Series":[]}', now())""");
        var u = await api.UserAsync();
        Assert.Equal("新查到的", (await u.Get($"/api/lookup/{isbn}")).GetProperty("info").GetProperty("title").GetString());
    }

    /// <summary>API 比國圖書目先更新時，映像檔裡的書目還是舊的</summary>
    [Fact]
    public async Task 舊的國圖書目沒有新欄位也能查()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ncl-old-{Guid.NewGuid():N}.db");
        await using (var old = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await old.OpenAsync();
            await using var cmd = old.CreateCommand();
            cmd.CommandText = "create table book (isbn integer primary key, title text, author text, publisher text, pub_date text, series text, rank integer); insert into book values (1, '舊的', '甲甲著', '社', '2024', '', 0), (2, '編譯館的書', '某某編譯', '社', '2024', '', 0)";
            await cmd.ExecuteNonQueryAsync();
        }
        var info = await new Fuguruma.Api.Lookup.NclIndex(new ConfigurationBuilder().AddInMemoryCollection([new("Ncl:Path", path)]).Build()).FindAsync(1, TestContext.Current.CancellationToken);
        Assert.Equal(("舊的", "", "", false), (info!.Title, info.Category, info.Binding, info.Restricted));
        Assert.Empty(await new Fuguruma.Api.Lookup.NclIndex(new ConfigurationBuilder().AddInMemoryCollection([new("Ncl:Path", path)]).Build()).TranslatedAsync((_, _) => true, TestContext.Current.CancellationToken));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    /// <summary>圖書館提供的舊書：ISBN 搜尋不到或欄位不齊，要靠 Dynamic Links 的編號取得完整資料。</summary>
    [Theory]
    [InlineData(null, "da shi guo ji wen hua you xian gong si", "")]   // 搜尋不到，出版社是拼音
    [InlineData(null, "大石", "大石")]
    [InlineData("""{"title":"舊書","authors":["甲"]""", "大石", "大石")]    // 搜尋得到但沒有出版社
    [InlineData("""{"title":"舊書","authors":["甲"]""", null, "")]         // 補資料失敗，仍然保留搜尋結果
    public async Task Google搜尋不到或不齊時用編號再查(string? search, string? publisher, string expected)
    {
        var isbn = NewIsbn();
        var ids = $$""" ,"industryIdentifiers":[{"type":"ISBN_13","identifier":"{{isbn}}"}]""";
        await using var app = api.CreateApp(googleBooksKey: "fake");
        app.Web.GoogleBooks = url =>
            url.StartsWith("/books/v1/volumes?") ? search is null ? """{"totalItems":0}""" : $$"""{"items":[{"volumeInfo":{{search}}{{ids}} } }]}"""
            : url.StartsWith("/books?") ? $$"""var _GBSBookInfo = {"ISBN:{{isbn}}":{"info_url":"https://books.google.com/books?id=ab-C_1\u0026source=gbs_ViewAPI"} };"""
            : url.StartsWith("/books/v1/volumes/ab-C_1?") && publisher is not null ? $$"""{"volumeInfo":{"title":"舊書","authors":["甲"],"publisher":"{{publisher}}"{{ids}} } }"""
            : null;
        var u = await api.UserAsync();
        var info = (await (u with { Http = Clone(u, app) }).Get($"/api/lookup/{isbn}")).GetProperty("info");
        Assert.Equal("舊書", info.GetProperty("title").GetString());
        Assert.Equal(expected, info.GetProperty("publisher").GetString());
        Assert.False(info.TryGetProperty("isComplete", out _));
    }

    [Fact]
    public async Task 缺出版社的查詢結果隔天會再查()
    {
        var isbn = NewIsbn();
        await using var app = api.CreateApp(googleBooksKey: "fake");
        // 有封面、沒有出版社：以前不會再問 Open Library
        app.Web.GoogleBooks = url => url.StartsWith("/books/v1/volumes?")
            ? $$"""{"items":[{"volumeInfo":{"title":"書","authors":["甲"],"imageLinks":{"thumbnail":"http://example.com/a.jpg"},"industryIdentifiers":[{"identifier":"{{isbn}}"}]} }]}""" : "var _GBSBookInfo = {};";
        var u = await api.UserAsync();
        u = u with { Http = Clone(u, app) };
        async Task<string?> Publisher() => (await u.Get($"/api/lookup/{isbn}")).GetProperty("info").GetProperty("publisher").GetString();

        Assert.Equal("", await Publisher());
        app.Web.OpenLibraryBook = $$"""{"ISBN:{{isbn}}":{"title":"書","publishers":[{"name":"後來補上"}]} }""";
        Assert.Equal("", await Publisher());   // 當天走快取
        Assert.Equal(1, app.Web.OpenLibraryCalls);

        await api.ExecuteAsync($"update lookup_cache set fetched_at = now() - interval '2 days' where isbn = {isbn}");
        Assert.Equal("後來補上", await Publisher());
        await api.ExecuteAsync($"update lookup_cache set fetched_at = now() - interval '100 days' where isbn = {isbn}");
        Assert.Equal("後來補上", await Publisher());
        Assert.Equal(2, app.Web.OpenLibraryCalls);   // 資料齊了就留 180 天
    }

    private static HttpClient Clone(TestUser u, ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuth.Header, $"{u.Id};0");
        return client;
    }

    [Fact]
    public async Task Google登入只放行白名單而且重新啟動後不會登出()
    {
        await using var app = api.CreateApp();
        var email = $"{_tag}@example.com";
        await api.ExecuteAsync($"insert into app_user (email) values ('{email}')");

        // 沒驗證過的 email、不在白名單的人都不行
        app.Web.GoogleUser = $$"""{"sub":"{{_tag}}","email":"{{email}}","email_verified":false}""";
        Assert.Equal("/?signin=denied", (await SignIn(app)).Location);
        app.Web.GoogleUser = $$"""{"sub":"x{{_tag}}","email":"stranger{{_tag}}@example.com","email_verified":true}""";
        Assert.Equal("/?signin=denied", (await SignIn(app)).Location);

        app.Web.GoogleUser = $$"""{"sub":"{{_tag}}","email":"{{email.ToUpperInvariant()}}","email_verified":true,"name":"小明"}""";
        var (location, cookie) = await SignIn(app);
        Assert.Equal("/", location);

        // 綁定之後只認 Google 帳號 ID：換 email 還是同一人，同 email 換帳號則不行
        app.Web.GoogleUser = $$"""{"sub":"{{_tag}}","email":"new{{_tag}}@example.com","email_verified":true,"name":"Google 上改過的名稱"}""";
        Assert.Equal("/", (await SignIn(app)).Location);
        app.Web.GoogleUser = $$"""{"sub":"other{{_tag}}","email":"{{email}}","email_verified":true}""";
        Assert.Equal("/?signin=denied", (await SignIn(app)).Location);

        // 金鑰存在資料庫，另一個執行個體也認得同一個 cookie
        // 直接查資料表，因為沒設定儲存位置時，本機會退回使用者目錄，cookie 照樣有效
        Assert.NotEqual(0L, await api.ScalarAsync("select count(*) from data_protection_key"));
        await using var restarted = api.CreateApp();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/sharing");
        req.Headers.Add("Cookie", cookie);
        using var res = await restarted.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        // 名稱只在第一次登入時從 Google 帶入，之後登入不會蓋掉
        Assert.Equal("小明", JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("name").GetString());
    }

    private static async Task<(string Location, string Cookie)> SignIn(ApiFactory app)
    {
        var client = app.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri(ApiFixture.Origin) });
        using var login = await client.GetAsync("/api/auth/login");
        var query = System.Web.HttpUtility.ParseQueryString(login.Headers.Location!.Query);
        Assert.Equal(ApiFixture.Origin + "/api/auth/callback", query["redirect_uri"]);
        using var back = await client.GetAsync($"/api/auth/callback?code=fake&state={Uri.EscapeDataString(query["state"]!)}");
        var cookie = back.Headers.TryGetValues("Set-Cookie", out var all) ? all.FirstOrDefault(c => c.StartsWith("fuguruma=")) : null;
        return (back.Headers.Location!.ToString(), cookie?.Split(';')[0] ?? "");
    }
}
