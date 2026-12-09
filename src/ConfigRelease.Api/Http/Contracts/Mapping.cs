using System.Text.Json;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Преобразование сущностей в ответы API. Поля в camelCase, даты ISO 8601 в UTC.
/// Схема, значения, изменения и детали событий хранятся как JSON и выдаются без преобразования:
/// число 60 остаётся числом, строка "60" - строкой (D-03, шаг 4; T-11).
/// </summary>
public static class Mapping
{
    public static string ToApi(this Env env) => env == Env.Prod ? "prod" : "dev";

    public static string ToApi(this ProposalStatus status) => status switch
    {
        ProposalStatus.Applied => "applied",
        ProposalStatus.Rejected => "rejected",
        _ => "in_review",
    };

    public static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static ProposalDto ToDto(this Proposal p) => new(
        p.Id, p.AuthorId, p.BaseVersion, ParseJson(p.ChangesJson), p.Status.ToApi(),
        p.CreatedAt, p.DecidedAt, p.DecidedBy, p.AppliedVersion, p.ReasonCode, p.ReasonText);

    public static HistoryEventDto ToDto(this HistoryEntry h, Env? env) => new(
        h.Id, h.ConfigId, env?.ToApi(), h.ActorId, h.CreatedAt, h.EventType, ParseJson(h.DetailsJson));
}
