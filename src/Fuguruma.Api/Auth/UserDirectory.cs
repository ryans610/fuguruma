using Fuguruma.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Fuguruma.Api.Auth;

public sealed record SignedInUser(Guid Id, bool IsAdmin);

public interface IUserDirectory { Task<SignedInUser?> SignInAsync(string email, string googleSub, string name, CancellationToken ct); }

/// <summary>app_user 資料表就是白名單。第一次登入時綁定 Google 帳號 ID，之後只認這個 ID。</summary>
public sealed class DbUserDirectory(AppDb db) : IUserDirectory
{
    public async Task<SignedInUser?> SignInAsync(string email, string googleSub, string name, CancellationToken ct)
    {
        var mail = email.ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.GoogleSub == googleSub, ct)
                ?? await db.Users.FirstOrDefaultAsync(u => u.Email == mail && u.GoogleSub == null, ct);
        if (user is null) return null;
        user.GoogleSub = googleSub;
        if (user.DisplayName == "") user.DisplayName = name;   // 名稱可以自己改，之後登入不能用 Google 的蓋掉
        await db.SaveChangesAsync(ct);
        return new SignedInUser(user.Id, user.IsAdmin);
    }
}
