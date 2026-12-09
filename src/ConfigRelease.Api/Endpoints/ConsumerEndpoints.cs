using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Endpoints;

/// <summary>
/// O10. Текущая публикация пары для сервисного клиента (SR-08, T-08).
/// Только сервисным клиентам и только для пар из их client_access; чужая и несуществующая пара - 403.
/// По умолчанию - объект значений; с "includeSchema": true - номер, схема и значения.
/// Данных предложений, авторов и истории в ответе нет; номер версии в запросе не принимается.
/// </summary>
public static class ConsumerEndpoints
{
    public static void MapConsumerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/consumer/configs/current", GetCurrent).ForServiceClients()
            .JsonBody<ConsumerRequest>()
            .Produces<PublicationDto>()
            .WithSummary("O10. Текущая конфигурация пары");
    }

    private static async Task<IResult> GetCurrent(
        HttpRequest request, Access access, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync(request, ct);
        if (body is null)
        {
            return error!;
        }

        if (!PairKey.TryRead(body, out var key, out error) ||
            !body.TryGetOptionalBool("includeSchema", out var includeSchema, out error))
        {
            return error!;
        }

        var pair = await access.FindClientPairAsync(request.HttpContext.GetSender().Id, key.ConfigId, key.Env, ct);
        if (pair is null)
        {
            return ApiErrors.Forbidden();
        }

        var version = await db.CurrentPublications
            .Where(c => c.EnvId == pair.Id)
            .Join(db.Versions, c => new { c.EnvId, Number = c.VersionNumber }, v => new { v.EnvId, v.Number }, (c, v) => v)
            .AsNoTracking()
            .SingleAsync(ct);

        var values = Mapping.ParseJson(version.ValuesJson);
        return includeSchema
            ? Results.Json(new PublicationDto(version.Number, Mapping.ParseJson(version.SchemaJson), values), ApiJson.Options)
            : Results.Json(values, ApiJson.Options);
    }
}
