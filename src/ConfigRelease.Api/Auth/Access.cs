using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Auth;

/// <summary>
/// Проверки прав по таблице D-04. Назначения читаются из базы при каждом вызове.
/// </summary>
public static class Access
{
    /// <summary>Пара по адресу. Если окружение не dev и не prod, возвращает null.</summary>
    public static Task<Pair?> FindPairAsync(AppDbContext db, string configId, string env, CancellationToken ct)
    {
        Env? parsed = env switch { "dev" => Env.Dev, "prod" => Env.Prod, _ => null };
        if (parsed is null)
            return Task.FromResult<Pair?>(null);
        return db.Pairs.AsNoTracking().SingleOrDefaultAsync(p => p.ConfigId == configId && p.Env == parsed, ct);
    }

    public static Task<bool> IsEditorAsync(AppDbContext db, int userId, string configId, CancellationToken ct) =>
        db.Editors.AnyAsync(e => e.UserId == userId && e.ConfigId == configId, ct);

    public static Task<bool> IsProdApproverAsync(AppDbContext db, int userId, string configId, CancellationToken ct) =>
        db.ProdApprovers.AnyAsync(a => a.UserId == userId && a.ConfigId == configId, ct);

    public static Task<bool> IsAdminAsync(AppDbContext db, int userId, CancellationToken ct) =>
        db.Admins.AnyAsync(a => a.UserId == userId, ct);

    /// <summary>O1–O3: dev читает редактор, prod - редактор или апрувер prod.</summary>
    public static async Task<bool> CanReadPairAsync(AppDbContext db, Sender sender, Pair pair, CancellationToken ct)
    {
        if (sender.Kind != SenderKind.User)
            return false;
        if (await IsEditorAsync(db, sender.Id, pair.ConfigId, ct))
            return true;
        return pair.Env == Env.Prod && await IsProdApproverAsync(db, sender.Id, pair.ConfigId, ct);
    }

    /// <summary>O10: сервисный клиент получает только свою пару.</summary>
    public static Task<bool> IsClientOfPairAsync(AppDbContext db, Sender sender, Pair pair, CancellationToken ct) =>
        sender.Kind == SenderKind.ServiceClient
            ? db.ClientPairs.AnyAsync(c => c.ServiceClientId == sender.Id && c.PairId == pair.Id, ct)
            : Task.FromResult(false);
}
