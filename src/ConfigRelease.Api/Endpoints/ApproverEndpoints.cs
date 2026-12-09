using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Endpoints;

/// <summary>
/// Пользователи и апруверы prod: просмотр (O7), изменение (O8), история изменений (O9). SR-09, T-04.
/// Полный список пользователей, O8 и O9 - только администратору (users.is_admin).
/// Список апруверов конфигурации C - администратору, редактору C и апруверу prod C.
/// Назначать редакторов, доступ клиентов и администраторов через API нельзя - таких ручек нет.
/// </summary>
public static class ApproverEndpoints
{
    public static void MapApproverEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/users", ListUsers).ForUsers()
            .Produces<UserDto[]>().WithSummary("O7. Все пользователи");
        app.MapPost("/approvers/list", ListApprovers).ForUsers()
            .JsonBody<ConfigIdRequest>().Produces<UserDto[]>()
            .WithSummary("O7. Апруверы prod конфигурации");
        app.MapPost("/approvers/add", AddApprover).ForUsers()
            .JsonBody<ApproverChangeRequest>().Produces<UserDto[]>()
            .WithSummary("O8. Добавить апрувера prod");
        app.MapPost("/approvers/remove", RemoveApprover).ForUsers()
            .JsonBody<ApproverChangeRequest>().Produces<UserDto[]>()
            .WithSummary("O8. Удалить апрувера prod");
        app.MapGet("/approvers/history", ApproverHistory).ForUsers()
            .Produces<HistoryEventDto[]>().WithSummary("O9. История изменений списков апруверов");
    }

    private static async Task<IResult> ListUsers(HttpContext context, Access access, AppDbContext db, CancellationToken ct)
    {
        if (!await access.IsAdminAsync(context.GetSender().Id, ct))
        {
            return ApiErrors.Forbidden();
        }

        var users = await db.Users.OrderBy(u => u.Id)
            .Select(u => new UserDto(u.Id, u.Login)).ToListAsync(ct);
        return Results.Json(users, ApiJson.Options);
    }

    private static async Task<IResult> ListApprovers(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync(request, ct);
        if (body is null)
        {
            return error!;
        }

        if (!body.TryGetString("configId", out var configId, out error))
        {
            return error!;
        }

        if (!await access.CanViewApproversAsync(request.HttpContext.GetSender().Id, configId, ct))
        {
            return ApiErrors.Forbidden();
        }

        return Results.Json(await ApproversOfAsync(db, configId, ct), ApiJson.Options);
    }

    private static Task<IResult> AddApprover(
        HttpRequest request, Access access, AppDbContext db, TimeProvider time, CancellationToken ct)
    {
        return ChangeApprovers(request, access, db, time, add: true, ct);
    }

    private static Task<IResult> RemoveApprover(
        HttpRequest request, Access access, AppDbContext db, TimeProvider time, CancellationToken ct)
    {
        return ChangeApprovers(request, access, db, time, add: false, ct);
    }

    private static async Task<IResult> ChangeApprovers(
        HttpRequest request, Access access, AppDbContext db, TimeProvider time,
        bool add, CancellationToken ct)
    {
        var actorId = request.HttpContext.GetSender().Id;
        // Предварительная проверка: не администратор получает 403 до чтения тела.
        if (!await access.IsAdminAsync(actorId, ct))
        {
            return ApiErrors.Forbidden();
        }

        var (body, error) = await JsonBody.ReadAsync(request, ct);
        if (body is null)
        {
            return error!;
        }

        if (!body.TryGetString("configId", out var configId, out error) ||
            !body.TryGetId("userId", out var userId, out error))
        {
            return error!;
        }

        return await WriteTransaction.RunAsync(db, async token =>
        {
            // Окончательные проверки - внутри транзакции (D-02): права читаются заново.
            if (!await access.IsAdminAsync(actorId, token))
            {
                return CommandOutcome.Discard(ApiErrors.Forbidden());
            }
            // Несуществующая конфигурация - тот же ответ, что и нет прав (D-04).
            if (!await db.Configs.AnyAsync(c => c.Id == configId, token))
            {
                return CommandOutcome.Discard(ApiErrors.Forbidden());
            }

            if (!await db.Users.AnyAsync(u => u.Id == userId, token))
            {
                return CommandOutcome.Discard(ApiErrors.NotFound());
            }

            var existing = await db.ProdApprovers
                .SingleOrDefaultAsync(a => a.ConfigId == configId && a.UserId == userId, token);

            // Идемпотентно по результату: событие истории только при изменении списка.
            if (add && existing is null)
            {
                db.ProdApprovers.Add(new ProdApprover { ConfigId = configId, UserId = userId });
                HistoryLog.Add(db, time, configId, null, null, actorId, EventTypes.kApproverAdded, new { userId });
            }
            else if (!add && existing is not null)
            {
                db.ProdApprovers.Remove(existing);
                HistoryLog.Add(db, time, configId, null, null, actorId, EventTypes.kApproverRemoved, new { userId });
            }
            else
            {
                return CommandOutcome.Discard(Results.Json(await ApproversOfAsync(db, configId, token), ApiJson.Options));
            }

            await db.SaveChangesAsync(token);
            return CommandOutcome.Save(Results.Json(await ApproversOfAsync(db, configId, token), ApiJson.Options));
        }, ct);
    }

    private static async Task<IResult> ApproverHistory(HttpContext context, Access access, AppDbContext db, CancellationToken ct)
    {
        if (!await access.IsAdminAsync(context.GetSender().Id, ct))
        {
            return ApiErrors.Forbidden();
        }

        var events = await db.History.AsNoTracking()
            .Where(h => h.EventType == EventTypes.kApproverAdded || h.EventType == EventTypes.kApproverRemoved)
            .OrderBy(h => h.Id)
            .ToListAsync(ct);
        return Results.Json(events.Select(h => h.ToDto(null)), ApiJson.Options);
    }

    private static Task<List<UserDto>> ApproversOfAsync(AppDbContext db, string configId, CancellationToken ct) =>
        db.ProdApprovers
            .Where(a => a.ConfigId == configId)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => u)
            .OrderBy(u => u.Id)
            .Select(u => new UserDto(u.Id, u.Login))
            .ToListAsync(ct);
}
