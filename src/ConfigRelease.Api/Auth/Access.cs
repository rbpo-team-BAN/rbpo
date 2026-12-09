using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Auth;

/// <summary>
/// Правила доступа из D-04 (таблица «Операция → что проверяет сервер»).
/// Каждое правило записано в комментарии к методу, который его проверяет.
/// Все методы заново читают назначения из базы: между запросами ничего не запоминается,
/// поэтому удаление из списка апруверов действует сразу (T-09).
/// Пара и объект ищутся одним запросом вместе с правом доступа: нельзя проверить права
/// для одной пары, а загрузить данные другой (T-02, D-04-P1).
/// Человек это или сервисный клиент, проверяет <see cref="SenderKindFilter"/>.
/// </summary>
public sealed class Access(AppDbContext db)
{
    /// <summary>
    /// Пары, которые пользователь может читать (O1–O3).
    /// dev: пользователь в editors этой конфигурации.
    /// prod: пользователь в editors или в prod_approvers этой конфигурации.
    /// </summary>
    public IQueryable<ConfigEnv> ReadablePairs(long userId) =>
        db.ConfigEnvs.Where(p =>
            db.Editors.Any(e => e.ConfigId == p.ConfigId && e.UserId == userId) ||
            (p.Env == Env.Prod && db.ProdApprovers.Any(a => a.ConfigId == p.ConfigId && a.UserId == userId)));

    /// <summary>
    /// Пары, в которых пользователь может одобрять и отклонять (O5, O6).
    /// dev: пользователь в editors этой конфигурации.
    /// prod: пользователь в prod_approvers этой конфигурации.
    /// Запрет одобрять своё предложение в prod проверяет сама операция O5.
    /// </summary>
    public IQueryable<ConfigEnv> DecidablePairs(long userId) =>
        db.ConfigEnvs.Where(p =>
            (p.Env == Env.Dev && db.Editors.Any(e => e.ConfigId == p.ConfigId && e.UserId == userId)) ||
            (p.Env == Env.Prod && db.ProdApprovers.Any(a => a.ConfigId == p.ConfigId && a.UserId == userId)));

    /// <summary>
    /// Пары, в которые пользователь может отправлять предложения (O4) и отзывать свои (O11).
    /// Правило: пользователь в editors этой конфигурации, окружение не важно.
    /// То, что отзывает именно автор, проверяет сама операция O11.
    /// </summary>
    public IQueryable<ConfigEnv> EditablePairs(long userId) =>
        db.ConfigEnvs.Where(p => db.Editors.Any(e => e.ConfigId == p.ConfigId && e.UserId == userId));

    /// <summary>Пара для чтения или null. Несуществующая и чужая пара неразличимы (ответ 403).</summary>
    public Task<ConfigEnv?> FindReadablePairAsync(long userId, string configId, Env env, CancellationToken ct) =>
        ReadablePairs(userId).AsNoTracking()
            .SingleOrDefaultAsync(p => p.ConfigId == configId && p.Env == env, ct);

    /// <summary>Предложение в доступной для чтения паре или null. Чужое и отсутствующее неразличимы (ответ 404).</summary>
    public Task<Proposal?> FindReadableProposalAsync(long userId, long proposalId, CancellationToken ct)
    {
        var readable = ReadablePairs(userId);
        return db.Proposals.AsNoTracking()
            .Where(x => x.Id == proposalId && readable.Any(p => p.Id == x.EnvId))
            .SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// Администратор ли пользователь (users.is_admin).
    /// Нужен для O7 (полный список пользователей), O8 и O9. Доступа к настройкам сам по себе не даёт.
    /// </summary>
    public Task<bool> IsAdminAsync(long userId, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Id == userId && u.IsAdmin, ct);

    /// <summary>
    /// Может ли пользователь видеть список апруверов prod конфигурации (O7).
    /// Правило: администратор, редактор или апрувер prod этой конфигурации.
    /// Для несуществующей конфигурации - нет, ответ как при отсутствии прав.
    /// </summary>
    public async Task<bool> CanViewApproversAsync(long userId, string configId, CancellationToken ct)
    {
        if (!await db.Configs.AnyAsync(c => c.Id == configId, ct))
            return false;
        return await IsAdminAsync(userId, ct)
               || await db.Editors.AnyAsync(e => e.ConfigId == configId && e.UserId == userId, ct)
               || await db.ProdApprovers.AnyAsync(a => a.ConfigId == configId && a.UserId == userId, ct);
    }

    /// <summary>
    /// Пара, доступная сервисному клиенту (O10), или null.
    /// Правило: пара есть в client_access для этого клиента.
    /// </summary>
    public Task<ConfigEnv?> FindClientPairAsync(long clientId, string configId, Env env, CancellationToken ct) =>
        db.ConfigEnvs.AsNoTracking()
            .Where(p => p.ConfigId == configId && p.Env == env &&
                        db.ClientAccess.Any(a => a.EnvId == p.Id && a.ServiceClientId == clientId))
            .SingleOrDefaultAsync(ct);
}

/// <summary>
/// O1–O9 и O11 разрешены только людям, O10 - только сервисным клиентам (D-04, SR-08 п. 2–3).
/// Неверный вид отправителя - 403 до чтения тела запроса.
/// </summary>
public sealed class SenderKindFilter(SenderKind required) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var sender = context.HttpContext.User.GetSender();
        return sender.Kind == required
            ? next(context)
            : ValueTask.FromResult<object?>(Http.ApiErrors.Forbidden());
    }
}

public static class SenderKindFilterExtensions
{
    public static TBuilder ForUsers<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(new SenderKindFilter(SenderKind.User));

    public static TBuilder ForServiceClients<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(new SenderKindFilter(SenderKind.ServiceClient));
}
