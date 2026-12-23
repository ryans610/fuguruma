using System.Data.Common;
using Fuguruma.Api.Auth;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Fuguruma.Api.Data;

/// <summary>
/// 連線開啟時告訴 Postgres 目前是誰，RLS 才能生效。
/// 這是 session 設定，所以連線字串要用 Neon 的「直連」主機，不能用 -pooler 主機。
/// </summary>
public sealed class TenantInterceptor(ICurrentUser me) : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = Command(connection);
        cmd.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var cmd = Command(connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand Command(DbConnection connection)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = "select set_config('app.user_id', @uid, false)";
        var p = cmd.CreateParameter();
        p.ParameterName = "uid";
        p.Value = me.Id == Guid.Empty ? "" : me.Id.ToString();
        cmd.Parameters.Add(p);
        return cmd;
    }
}
