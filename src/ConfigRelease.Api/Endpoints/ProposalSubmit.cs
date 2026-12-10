using System.Text.Json;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Schema;
using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Endpoints;

/// <summary>
/// Отправка предложения (O4, RFC 0001). Автор - пользователь из токена (D-01).
/// Порядок ответов: 401 вход, 403 вид отправителя, 415/413/400 тело, 403 пара, 404 базовая версия,
/// 422 изменение не проходит базовую версию или схему (SR-07).
/// Права, базовая версия и запись читаются в одной транзакции BEGIN IMMEDIATE (D-02).
/// </summary>
public static class ProposalSubmit
{
    /// <summary>Код ответа, когда old не совпадает с базовой версией или new равен old.</summary>
    private const string kInvalidChange = "invalid_change";

    public static void MapProposalSubmit(this IEndpointRouteBuilder app)
    {
        app.MapPost("/proposals/create", Create).ForUsers()
            .JsonBody<SubmitRequest>().Produces<ProposalDto>(StatusCodes.Status201Created)
            .WithSummary("O4. Отправить предложение");
    }

    private static async Task<IResult> Create(
        HttpRequest request, AppDbContext db, Access access, TimeProvider time, CancellationToken ct)
    {
        var (body, error) = await JsonBody.ReadAsync<SubmitRequest>(request, ct);
        if (body is null)
        {
            return error ?? throw new InvalidOperationException("Missing request validation result.");
        }

        var actor = request.HttpContext.GetSender().Id;
        return await WriteTransaction.RunAsync(db, async token =>
        {
            var pair = await access.EditablePairs(actor)
                .SingleOrDefaultAsync(p => p.ConfigId == body.ConfigId && p.Env == body.Env, token);
            if (pair is null)
            {
                return CommandOutcome.Discard(ApiErrors.Forbidden());
            }

            var baseVersion = await db.Versions
                .SingleOrDefaultAsync(v => v.EnvId == pair.Id && v.Number == body.BaseVersion, token);
            if (baseVersion is null)
            {
                return CommandOutcome.Discard(ApiErrors.NotFound());
            }

            var invalid = CheckChanges(baseVersion, body.Changes);
            if (invalid is not null)
            {
                return CommandOutcome.Discard(
                    ApiErrors.Error(StatusCodes.Status422UnprocessableEntity, invalid.Code, invalid.Field, invalid.Rule));
            }

            var proposal = new Proposal
            {
                EnvId = pair.Id,
                AuthorId = actor,
                BaseVersion = body.BaseVersion,
                ChangesJson = body.Changes.GetRawText(),
                Status = ProposalStatus.InReview,
                CreatedAt = time.GetUtcNow().UtcDateTime,
            };
            db.Proposals.Add(proposal);
            // ID предложения нужен событию истории. Запись остаётся внутри той же транзакции.
            await db.SaveChangesAsync(token);
            HistoryLog.Add(db, time, pair.ConfigId, pair.Id, proposal.Id, actor, EventTypes.kProposalSubmitted,
                new { proposalId = proposal.Id, changes = body.Changes });
            return CommandOutcome.Save(Results.Json(proposal.ToDto(), ApiJson.Options, statusCode: StatusCodes.Status201Created));
        }, ct);
    }

    /// <summary>
    /// Проверка изменений по базовой версии (SR-07, пп. 7–9).
    /// Поле есть в схеме и в снимке, old равен значению в снимке, new отличается от old и проходит ограничения поля.
    /// Правила между полями и размер снимка проверяет апрув (O5) на будущем снимке.
    /// </summary>
    private static SchemaViolation? CheckChanges(ConfigVersion baseVersion, JsonElement changes)
    {
        var (schema, invalidSchema) = SchemaParser.Parse(Mapping.ParseJson(baseVersion.SchemaJson));
        if (schema is null)
        {
            throw new InvalidOperationException(invalidSchema?.ToString());
        }

        var snapshot = Mapping.ParseJson(baseVersion.ValuesJson);
        foreach (var change in changes.EnumerateObject())
        {
            var name = change.Name;
            if (!schema.Fields.TryGetValue(name, out var field) || !snapshot.TryGetProperty(name, out var current))
            {
                return new SchemaViolation(SchemaViolation.kSchemaInvalid, name, "unknown_field");
            }

            var oldValue = change.Value.GetProperty("old");
            var newValue = change.Value.GetProperty("new");
            if (!JsonElement.DeepEquals(oldValue, current))
            {
                return new SchemaViolation(kInvalidChange, name, "old");
            }

            if (JsonElement.DeepEquals(oldValue, newValue))
            {
                return new SchemaViolation(kInvalidChange, name, "unchanged");
            }

            if (newValue.ValueKind == JsonValueKind.Null)
            {
                if (!field.Nullable)
                {
                    return new SchemaViolation(SchemaViolation.kSchemaInvalid, name, "nullable");
                }

                continue;
            }

            var violation = SnapshotValidator.CheckValue(name, field, newValue);
            if (violation is not null)
            {
                return violation;
            }
        }

        return null;
    }
}
