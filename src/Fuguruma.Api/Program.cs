using Fuguruma.Api.Auth;
using Fuguruma.Api.Data;
using Fuguruma.Api.Endpoints;
using Fuguruma.Api.Lookup;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<IUserDirectory, DbUserDirectory>();
builder.Services.AddScoped<TenantInterceptor>();

builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(cfg.GetConnectionString("Db") ?? throw new InvalidOperationException("缺少 ConnectionStrings__Db")));
builder.Services.AddDbContext<AppDb>((sp, o) => o
    .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), n => n.EnableRetryOnFailure())   // Neon 喚醒時第一次連線可能失敗
    .AddInterceptors(sp.GetRequiredService<TenantInterceptor>()));

builder.Services.AddDataProtection().SetApplicationName("fuguruma");
builder.Services.AddOptions<KeyManagementOptions>().Configure<IServiceProvider>((o, sp) =>
{
    if (!builder.Environment.IsDevelopment()) o.XmlRepository = new PostgresKeyStore(sp.GetRequiredService<NpgsqlDataSource>());
});

builder.Services.AddGoogleSignIn(cfg);
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();

builder.Services.AddSingleton<NclIndex>();
builder.Services.AddHttpClient<GoogleBooks>(c => c.Timeout = TimeSpan.FromSeconds(6));
builder.Services.AddHttpClient<OpenLibrary>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(6);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("Fuguruma/0.1");
});
builder.Services.AddScoped<PublisherCatalog>();
builder.Services.AddScoped<LookupService>();

var app = builder.Build();

// 使用者看到的是 Cloudflare 的網址，但請求由 Worker（web/worker.ts）轉送過來。
// 這裡改回對外網址，Google 登入的 redirect_uri 和 cookie 才會正確。
if (cfg["PublicOrigin"] is { Length: > 0 } origin)
{
    var uri = new Uri(origin);
    app.Use((ctx, next) =>
    {
        ctx.Request.Scheme = uri.Scheme;
        ctx.Request.Host = uri.IsDefaultPort ? new HostString(uri.Host) : new HostString(uri.Host, uri.Port);
        return next();
    });
}

// 前端用這個判斷 API 換成新版了沒，見 web/src/version.ts
if (cfg["APP_VERSION"] is { Length: > 0 } version)
    app.Use((ctx, next) => { ctx.Response.Headers["X-Version"] = version; return next(); });

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

// 健康檢查不碰資料庫，否則 Neon 永遠不會休眠
app.MapGet("/api/health", () => Results.Ok(new { ok = true }));
app.MapGet("/api/auth/login", () => Results.Challenge(new AuthenticationProperties { RedirectUri = "/", IsPersistent = true }, [GoogleSignIn.Scheme]));
app.MapPost("/api/auth/logout", async (HttpContext c) => { await c.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); return Results.NoContent(); });

var api = app.MapGroup("/api").RequireAuthorization();
api.MapGet("/me", (ICurrentUser me) => Results.Ok(new { me.IsAdmin }));
api.MapBooks();
api.MapSeries();
api.MapTranslators();
api.MapWorks();
api.MapAliases();
api.MapSharing();
api.MapCovers();

app.Run();
