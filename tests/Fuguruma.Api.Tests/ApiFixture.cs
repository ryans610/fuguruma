using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Fuguruma.Api.Lookup;
using Fuguruma.Api.Tests;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace Fuguruma.Api.Tests;

/// <summary>每次執行都建一個全新的資料庫，結束後刪除。API 以 fuguruma_app 連線，RLS 才會真的生效。</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Origin = "https://fuguruma.example";
    public const long NclIsbn = 9789571234564, CatalogIsbn = 9789571234571, VolumeIsbn = 9789571234588, ExtraIsbn = 9789571234595;

    private static readonly string Admin = Environment.GetEnvironmentVariable("FUGURUMA_TEST_DB")
        ?? "Host=localhost;Username=postgres;Password=test;Database=postgres";

    private readonly string _database = "fuguruma_test_" + Guid.NewGuid().ToString("N");
    private readonly string _ncl = Path.Combine(Path.GetTempPath(), $"ncl-{Guid.NewGuid():N}.db");
    private NpgsqlDataSource _owner = null!;

    public ApiFactory App { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await using (var admin = NpgsqlDataSource.Create(Admin))
        {
            await using var create = admin.CreateCommand($"create database {_database}");
            await create.ExecuteNonQueryAsync();
        }
        _owner = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(Admin) { Database = _database });
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "db"), "*.sql").Order(StringComparer.Ordinal))
        {
            var sql = await File.ReadAllTextAsync(file);
            // 角色屬於整個伺服器，不屬於單一資料庫，第二次執行時已經存在
            if (sql.Contains("create role") && await ScalarAsync("select 1 from pg_roles where rolname = 'fuguruma_app'") is not null)
                sql = string.Join('\n', sql.Split('\n').Where(l => !l.StartsWith("create role")));
            await ExecuteAsync(sql);
        }

        await using (var ncl = new SqliteConnection($"Data Source={_ncl};Pooling=False"))
        {
            await ncl.OpenAsync();
            await using var cmd = ncl.CreateCommand();
            cmd.CommandText = $"""
                create table book (isbn integer primary key, title text not null, author text not null, publisher text not null, pub_date text not null,
                  series text not null default '', rank integer not null default 0,
                  category text not null default '', rating text not null default '', medium text not null default '', binding text not null default '');
                insert into book (isbn, title, author, publisher, pub_date, series, rank) values ({NclIsbn}, '國圖的書', '某作者著; 某譯者譯', '國圖出版社', '2025-01', '書系甲; 書系乙 ; 8', 0),
                  ({CatalogIsbn}, '編目的書', '某譯者譯', '國圖出版社', '2020', '書系丙', 1),
                  ({VolumeIsbn}, '飛龍騎士= Dragon knight (第7冊)', '某作者作', '國圖出版社', '2026-01', '', 0),
                  ({ExtraIsbn}, '有其他欄位的書', '某作者作', '國圖出版社', '2026-01', '', 0);
                update book set category = '小說', rating = '限制級', binding = '平裝首刷限定版' where isbn = {ExtraIsbn};
                """;
            await cmd.ExecuteNonQueryAsync();
        }
        App = CreateApp();
    }

    public ApiFactory CreateApp(int poolSize = 5, string googleBooksKey = "") => new(new Dictionary<string, string?>
    {
        ["ConnectionStrings:Db"] = new NpgsqlConnectionStringBuilder(Admin)
            { Database = _database, Username = "fuguruma_app", Password = "CHANGE_ME", MaxPoolSize = poolSize }.ConnectionString,
        ["PublicOrigin"] = Origin,
        ["APP_VERSION"] = "hash.123",
        ["Ncl:Path"] = _ncl,
        ["GoogleBooks:ApiKey"] = googleBooksKey,
        ["Logging:LogLevel:Microsoft.Hosting.Lifetime"] = "Warning",
    });

    public async Task<TestUser> UserAsync(bool admin = false, ApiFactory? app = null)
    {
        var id = Guid.NewGuid();
        await ExecuteAsync($"insert into app_user (id, email, is_admin) values ('{id}', '{id}@example.com', {admin})");
        var client = (app ?? App).CreateClient();
        client.DefaultRequestHeaders.Add(TestAuth.Header, $"{id};{(admin ? 1 : 0)}");
        return new TestUser(id, client);
    }

    /// <summary>以資料庫擁有者執行，不受 RLS 限制。只用來準備資料和核對結果。</summary>
    public async Task ExecuteAsync(string sql)
    {
        await using var cmd = _owner.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<object?> ScalarAsync(string sql)
    {
        await using var cmd = _owner.CreateCommand(sql);
        return await cmd.ExecuteScalarAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (App is not null) await App.DisposeAsync();
        if (_owner is not null) await _owner.DisposeAsync();
        await using var admin = NpgsqlDataSource.Create(Admin);
        await using var drop = admin.CreateCommand($"drop database if exists {_database} with (force)");
        await drop.ExecuteNonQueryAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_ncl);
    }
}

public sealed class ApiFactory(Dictionary<string, string?> settings) : WebApplicationFactory<Program>
{
    public FakeWeb Web { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // 不用 Development，cookie 金鑰才會和正式環境一樣存進 Postgres
        builder.UseEnvironment("Production");
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            // 有測試標頭就用測試身分，沒有就照正式的 cookie 驗證走。只換掉驗證，登入仍寫入正式的 cookie
            services.AddAuthentication(o => o.DefaultAuthenticateScheme = TestAuth.Scheme).AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, o =>
                o.ForwardDefaultSelector = c => c.Request.Headers.ContainsKey(TestAuth.Header) ? null : CookieAuthenticationDefaults.AuthenticationScheme);
            services.AddHttpClient<GoogleBooks>().ConfigurePrimaryHttpMessageHandler(() => Web);
            services.AddHttpClient<OpenLibrary>().ConfigurePrimaryHttpMessageHandler(() => Web);
            services.Configure<OAuthOptions>("Google", o => o.BackchannelHttpHandler = Web);
        });
    }
}

public sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public new const string Scheme = "Test";
    public const string Header = "X-Test-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var parts = Request.Headers[Header].ToString().Split(';');
        var identity = new ClaimsIdentity([new("uid", parts[0]), new("admin", parts[1])], Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
    }
}

/// <summary>取代 Open Library、Google Books 和 Google 的登入伺服器，測試不連外網。</summary>
public sealed class FakeWeb : HttpMessageHandler
{
    private int _openLibraryCalls;
    public int OpenLibraryCalls => _openLibraryCalls;
    public string GoogleUser { get; set; } = "{}";
    public string OpenLibraryBook { get; set; } = "{}";
    /// <summary>Google Books 的回應，依路徑和參數決定。null 代表伺服器錯誤。</summary>
    public Func<string, string?> GoogleBooks { get; set; } = _ => "{}";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string body;
        switch (request.RequestUri!.Host)
        {
            case "openlibrary.org": Interlocked.Increment(ref _openLibraryCalls); body = OpenLibraryBook; break;
            case "www.googleapis.com" or "books.google.com":
                if (GoogleBooks(request.RequestUri.PathAndQuery) is not { } answer) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError) { RequestMessage = request });
                body = answer; break;
            case "oauth2.googleapis.com": body = """{"access_token":"fake","token_type":"Bearer","expires_in":3600}"""; break;
            case "openidconnect.googleapis.com": body = GoogleUser; break;
            default: throw new InvalidOperationException($"測試不該連到 {request.RequestUri}");
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, null, "application/json"), RequestMessage = request });
    }

    // HttpClientFactory 和 OAuth 會各自釋放 handler，但測試期間要一直共用
    protected override void Dispose(bool disposing) { }
}

public sealed record TestUser(Guid Id, HttpClient Http)
{
    public async Task<JsonElement> Get(string url) => await Read(await Http.GetAsync(url));
    public async Task<JsonElement> Post(string url, object body) => await Read(await Http.PostAsJsonAsync(url, body));
    public async Task<HttpStatusCode> Status(HttpMethod method, string url, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        using var res = await Http.SendAsync(req);
        return res.StatusCode;
    }

    private static async Task<JsonElement> Read(HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"{res.RequestMessage?.Method} {res.RequestMessage?.RequestUri} → {(int)res.StatusCode} {text}");
        return text == "" ? default : JsonDocument.Parse(text).RootElement.Clone();
    }
}
