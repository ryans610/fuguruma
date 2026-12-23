using System.Security.Claims;

namespace Fuguruma.Api.Auth;

public interface ICurrentUser { Guid Id { get; } bool IsAdmin { get; } string Name { get; } }

public sealed class HttpCurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private ClaimsPrincipal? User => http.HttpContext?.User;
    public Guid Id => Guid.TryParse(User?.FindFirstValue("uid"), out var id) ? id : Guid.Empty;
    public bool IsAdmin => User?.FindFirstValue("admin") == "1";
    public string Name => User?.FindFirstValue(ClaimTypes.Name) ?? "";
}
