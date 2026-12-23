using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;

namespace Fuguruma.Api.Auth;

public static class GoogleSignIn
{
    public const string Scheme = "Google";

    public static void AddGoogleSignIn(this IServiceCollection services, IConfiguration cfg)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "fuguruma";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromDays(60);
                o.SlidingExpiration = true;
                // API 回狀態碼，不要轉址到登入頁
                o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
            })
            .AddOAuth(Scheme, o =>
            {
                o.ClientId = cfg["Google:ClientId"] is { Length: > 0 } id ? id : "not-configured";
                o.ClientSecret = cfg["Google:ClientSecret"] is { Length: > 0 } secret ? secret : "not-configured";
                o.CallbackPath = "/api/auth/callback";
                o.AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
                o.TokenEndpoint = "https://oauth2.googleapis.com/token";
                o.UserInformationEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";
                o.UsePkce = true;
                o.Scope.Clear();
                foreach (var s in new[] { "openid", "email", "profile" }) o.Scope.Add(s);
                o.Events.OnCreatingTicket = CheckWhitelistAsync;
                o.Events.OnRemoteFailure = c =>
                {
                    c.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SignIn").LogWarning("登入失敗：{Reason}", c.Failure?.Message);
                    c.Response.Redirect("/?signin=" + (c.Failure is NotInvitedException ? "denied" : "failed"));
                    c.HandleResponse();
                    return Task.CompletedTask;
                };
            });
    }

    private static async Task CheckWhitelistAsync(OAuthCreatingTicketContext c)
    {
        var ct = c.HttpContext.RequestAborted;
        using var req = new HttpRequestMessage(HttpMethod.Get, c.Options.UserInformationEndpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.AccessToken);
        using var res = await c.Backchannel.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var u = doc.RootElement;

        var verified = u.TryGetProperty("email_verified", out var v) && (v.ValueKind == JsonValueKind.True || v.ToString() == "true");
        var email = u.GetProperty("email").GetString()!;
        var name = u.TryGetProperty("name", out var n) ? n.GetString() ?? email : email;

        var user = verified
            ? await c.HttpContext.RequestServices.GetRequiredService<IUserDirectory>().SignInAsync(email, u.GetProperty("sub").GetString()!, name, ct)
            : null;
        if (user is null) throw new NotInvitedException();

        c.Identity!.AddClaim(new Claim("uid", user.Id.ToString()));
        c.Identity.AddClaim(new Claim("admin", user.IsAdmin ? "1" : "0"));
        c.Identity.AddClaim(new Claim(ClaimTypes.Name, user.Name));
        c.Properties.IsPersistent = true;
    }

    private sealed class NotInvitedException() : Exception("這個帳號不在白名單");
}
