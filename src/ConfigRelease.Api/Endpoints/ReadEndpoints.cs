using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Endpoints;

/// <summary>
/// Чтение пары: версии (O1), предложения (O2), история (O3). Только людям, по правилам D-04:
/// (C, dev) - редактору C, (C, prod) - редактору или апруверу prod C. Администратор как таковой доступа не имеет (SR-02).
/// Порядок ответов: 401 вход, 403 вид отправителя, 415/413/400 тело, 403 пара, 404 объект.
/// </summary>
public static class ReadEndpoints
{
    public static void MapReadEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/versions/list", ListVersions).ForUsers()
            .JsonBody<PairRequest>().Produces<VersionDto[]>()
            .WithSummary("O1. Версии пары");
        app.MapPost("/versions/get", GetVersion).ForUsers()
            .JsonBody<VersionRequest>().Produces<VersionDetailDto>()
            .WithSummary("O1. Версия пары по номеру");
        app.MapPost("/proposals/list", ListProposals).ForUsers()
            .JsonBody<PairRequest>().Produces<ProposalDto[]>()
            .WithSummary("O2. Предложения пары");
        app.MapPost("/proposals/get", GetProposal).ForUsers()
            .JsonBody<ProposalIdRequest>().Produces<ProposalDto>()
            .WithSummary("O2. Предложение по ID");
        app.MapPost("/history/list", ListHistory).ForUsers()
            .JsonBody<PairRequest>().Produces<HistoryEventDto[]>()
            .WithSummary("O3. История пары");
    }

    private static async Task<IResult> ListVersions(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync<PairRequest>(request, ct);
        if (body is null)
        {
            return error!;
        }

        var pair = await access.FindReadablePairAsync(request.HttpContext.GetSender().Id, body.ConfigId, body.Env, ct);
        if (pair is null)
        {
            return ApiErrors.Forbidden();
        }

        // Список и номер текущей публикации читаются одним SQL-запросом: SQLite выполняет его
        // на одном снимке базы, поэтому публикация, завершённая между чтениями, не даст
        // список с новой версией и признаком текущей у старой.
        var versions = await (
                from version in db.Versions
                join current in db.CurrentPublications on version.EnvId equals current.EnvId
                where version.EnvId == pair.Id
                orderby version.Number
                select new VersionDto(
                    version.Number, version.PublishedAt, version.PublishedBy, version.Number == current.VersionNumber))
            .ToListAsync(ct);
        return Results.Json(versions, ApiJson.Options);
    }

    private static async Task<IResult> GetVersion(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync<VersionRequest>(request, ct);
        if (body is null)
        {
            return error!;
        }

        var pair = await access.FindReadablePairAsync(request.HttpContext.GetSender().Id, body.ConfigId, body.Env, ct);
        if (pair is null)
        {
            return ApiErrors.Forbidden();
        }

        // Версия ищется по номеру только внутри уже проверенной пары; признак текущей - в том же запросе.
        var found = await (
                from version in db.Versions
                join current in db.CurrentPublications on version.EnvId equals current.EnvId
                where version.EnvId == pair.Id && version.Number == body.Number
                select new { Version = version, IsCurrent = version.Number == current.VersionNumber })
            .AsNoTracking()
            .SingleOrDefaultAsync(ct);
        if (found is null)
        {
            return ApiErrors.NotFound();
        }

        var v = found.Version;
        return Results.Json(new VersionDetailDto(
            v.Number, v.PublishedAt, v.PublishedBy, found.IsCurrent,
            Mapping.ParseJson(v.SchemaJson), Mapping.ParseJson(v.ValuesJson)), ApiJson.Options);
    }

    private static async Task<IResult> ListProposals(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync<PairRequest>(request, ct);
        if (body is null)
        {
            return error!;
        }

        var pair = await access.FindReadablePairAsync(request.HttpContext.GetSender().Id, body.ConfigId, body.Env, ct);
        if (pair is null)
        {
            return ApiErrors.Forbidden();
        }

        var proposals = await db.Proposals.AsNoTracking()
            .Where(p => p.EnvId == pair.Id)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        return Results.Json(proposals.Select(p => p.ToDto()), ApiJson.Options);
    }

    private static async Task<IResult> GetProposal(HttpRequest request, Access access, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync<ProposalIdRequest>(request, ct);
        if (body is null)
        {
            return error!;
        }

        // Драфт ищется по ID только среди доступных пар: чужой и отсутствующий дают одинаковый 404.
        var proposal = await access.FindReadableProposalAsync(request.HttpContext.GetSender().Id, body.ProposalId, ct);
        if (proposal is null)
        {
            return ApiErrors.NotFound();
        }

        return Results.Json(proposal.ToDto(), ApiJson.Options);
    }

    private static async Task<IResult> ListHistory(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync<PairRequest>(request, ct);
        if (body is null)
        {
            return error!;
        }

        var pair = await access.FindReadablePairAsync(request.HttpContext.GetSender().Id, body.ConfigId, body.Env, ct);
        if (pair is null)
        {
            return ApiErrors.Forbidden();
        }

        // История пары - только события с её env_id; изменения списков апруверов сюда не входят (O9).
        var events = await db.History.AsNoTracking()
            .Where(h => h.EnvId == pair.Id)
            .OrderBy(h => h.Id)
            .ToListAsync(ct);
        return Results.Json(events.Select(h => h.ToDto(pair.Env)), ApiJson.Options);
    }
}
