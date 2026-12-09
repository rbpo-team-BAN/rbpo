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

    /// <summary>Общая часть O1–O3 по паре: тело, затем пара с правом чтения.</summary>
    private static async Task<(ConfigEnv? Pair, JsonBody? Body, IResult? Error)> ReadPairAsync(
        HttpRequest request, Access access, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync(request, ct);
        if (body is null)
        {
            return (null, null, error);
        }

        if (!PairKey.TryRead(body, out var key, out error))
        {
            return (null, null, error);
        }

        var pair = await access.FindReadablePairAsync(request.HttpContext.GetSender().Id, key.ConfigId, key.Env, ct);
        return pair is null ? (null, null, ApiErrors.Forbidden()) : (pair, body, null);
    }

    private static async Task<IResult> ListVersions(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (pair, _, error) = await ReadPairAsync(request, access, ct);
        if (pair is null)
        {
            return error!;
        }

        var current = await CurrentNumberAsync(db, pair.Id, ct);
        var versions = await db.Versions
            .Where(v => v.EnvId == pair.Id)
            .OrderBy(v => v.Number)
            .Select(v => new { v.Number, v.PublishedAt, v.PublishedBy })
            .ToListAsync(ct);
        return Results.Json(
            versions.Select(v => new VersionDto(v.Number, v.PublishedAt, v.PublishedBy, v.Number == current)),
            ApiJson.Options);
    }

    private static async Task<IResult> GetVersion(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (pair, body, error) = await ReadPairAsync(request, access, ct);
        if (pair is null)
        {
            return error!;
        }

        if (!body!.TryGetVersionNumber("number", out var number, out error))
        {
            return error!;
        }

        // Версия ищется по номеру только внутри уже проверенной пары.
        var version = await db.Versions.AsNoTracking()
            .SingleOrDefaultAsync(v => v.EnvId == pair.Id && v.Number == number, ct);
        if (version is null)
        {
            return ApiErrors.NotFound();
        }

        var current = await CurrentNumberAsync(db, pair.Id, ct);
        return Results.Json(new VersionDetailDto(
            version.Number, version.PublishedAt, version.PublishedBy, version.Number == current,
            Mapping.ParseJson(version.SchemaJson), Mapping.ParseJson(version.ValuesJson)), ApiJson.Options);
    }

    private static async Task<IResult> ListProposals(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (pair, _, error) = await ReadPairAsync(request, access, ct);
        if (pair is null)
        {
            return error!;
        }

        var proposals = await db.Proposals.AsNoTracking()
            .Where(p => p.EnvId == pair.Id)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        return Results.Json(proposals.Select(p => p.ToDto()), ApiJson.Options);
    }

    private static async Task<IResult> GetProposal(
        HttpRequest request, Access access, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync(request, ct);
        if (body is null)
        {
            return error!;
        }

        if (!body.TryGetId("proposalId", out var proposalId, out error))
        {
            return error!;
        }

        // Драфт ищется по ID только среди доступных пар: чужой и отсутствующий дают одинаковый 404.
        var proposal = await access.FindReadableProposalAsync(request.HttpContext.GetSender().Id, proposalId, ct);
        return proposal is null ? ApiErrors.NotFound() : Results.Json(proposal.ToDto(), ApiJson.Options);
    }

    private static async Task<IResult> ListHistory(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (pair, _, error) = await ReadPairAsync(request, access, ct);
        if (pair is null)
        {
            return error!;
        }

        // История пары - только события с её env_id; изменения списков апруверов сюда не входят (O9).
        var events = await db.History.AsNoTracking()
            .Where(h => h.EnvId == pair.Id)
            .OrderBy(h => h.Id)
            .ToListAsync(ct);
        return Results.Json(events.Select(h => h.ToDto(pair.Env)), ApiJson.Options);
    }

    private static Task<int> CurrentNumberAsync(AppDbContext db, long envId, CancellationToken ct) =>
        db.CurrentPublications
            .Where(c => c.EnvId == envId)
            .Select(c => c.VersionNumber)
            .SingleAsync(ct);
}
