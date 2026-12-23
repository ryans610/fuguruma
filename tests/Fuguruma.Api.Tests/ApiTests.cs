using System.Net;
using System.Text.Json;
using Fuguruma.Api.Data;
using Fuguruma.Core;
using Microsoft.EntityFrameworkCore;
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
        { "GET", "/api/series" }, { "GET", "/api/lookup/9780306406157" }, { "PUT", $"/api/works/{Guid.Empty}/status" }, { "POST", "/api/works/link" },
        { "GET", "/api/works/suggestions" }, { "POST", "/api/import/readmoo" }, { "GET", "/api/authors" }, { "POST", "/api/authors/link" },
        { "GET", "/api/publishers" }, { "POST", "/api/publishers/link" }, { "POST", "/api/publishers/group" },
    };

    [Theory, MemberData(nameof(Protected))]
    public async Task 沒登入一律401(string method, string url)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), url);
        using var res = await api.App.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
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
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Put, $"/api/works/{Id(one, "workId")}/status", new { status = "unread" }));
        Assert.Equal(HttpStatusCode.NotFound, await b.Status(HttpMethod.Delete, $"/api/books/{Id(one, "id")}"));
        await b.Post("/api/works/link", new { workIds = new[] { Id(one, "workId"), Id(two, "workId") } });
        await b.Post($"/api/books/{Id(one, "id")}/split", new { });

        // 同一個 ISBN、系列、讀墨編號，在乙這邊都是新的
        Assert.True((await b.Post("/api/books", Book("乙的書", isbn, series: "甲的系列"))).GetProperty("isNew").GetBoolean());
        var imported = await b.Post("/api/import/readmoo", new { items = new[] { new { externalId = "a1", title = "乙匯入的書" } } });
        Assert.Equal(1, imported.GetProperty("added").GetInt32());

        var mine = await a.Get("/api/books");
        Assert.Equal(["甲匯入的書", "甲的書", "甲的書：二版"], Titles(mine).Order(StringComparer.Ordinal));
        Assert.Equal("finished", mine.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("title").GetString() == "甲的書").GetProperty("status").GetString());
        Assert.Equal(["乙匯入的書", "乙的書"], Titles(await b.Get("/api/books")).Order(StringComparer.Ordinal));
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

        Assert.Equal(JsonValueKind.Null, (await u.Get($"/api/lookup/{NewIsbn()}")).GetProperty("info").ValueKind);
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
        app.Web.GoogleUser = $$"""{"sub":"{{_tag}}","email":"new{{_tag}}@example.com","email_verified":true,"name":"小明"}""";
        Assert.Equal("/", (await SignIn(app)).Location);
        app.Web.GoogleUser = $$"""{"sub":"other{{_tag}}","email":"{{email}}","email_verified":true}""";
        Assert.Equal("/?signin=denied", (await SignIn(app)).Location);

        // 金鑰存在資料庫，另一個執行個體也認得同一個 cookie
        // 直接查資料表，因為沒設定儲存位置時，本機會退回使用者目錄，cookie 照樣有效
        Assert.NotEqual(0L, await api.ScalarAsync("select count(*) from data_protection_key"));
        await using var restarted = api.CreateApp();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        req.Headers.Add("Cookie", cookie);
        using var res = await restarted.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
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
