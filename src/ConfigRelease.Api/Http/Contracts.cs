using System.Text.Json;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Http;

// Формы ответов из RFC 0001, раздел 3. Поля в camelCase, даты ISO 8601 в UTC.
// Схема, значения, изменения и детали событий хранятся как JSON и выдаются без преобразования:
// число 60 остаётся числом, строка "60" - строкой (D-03, шаг 4; T-11).

public sealed record UserDto(long Id, string Login);

public sealed record VersionDto(int Number, DateTime PublishedAt, long? PublishedBy, bool IsCurrent);

public sealed record VersionDetailDto(
    int Number, DateTime PublishedAt, long? PublishedBy, bool IsCurrent, JsonElement Schema, JsonElement Values);

public sealed record PublicationDto(int Number, JsonElement Schema, JsonElement Values);

public sealed record ProposalDto(
    long Id, long AuthorId, int BaseVersion, JsonElement Changes, string Status,
    DateTime CreatedAt, DateTime? DecidedAt, long? DecidedBy, int? AppliedVersion,
    string? ReasonCode, string? ReasonText);

public sealed record HistoryEventDto(
    long Id, string ConfigId, string? Environment, long ActorId, DateTime CreatedAt, string Type, JsonElement Details);

public sealed record HealthDto(string Status, string Service);

// Тела запросов. Сервер читает их через JsonBody; записи нужны для описания OpenAPI.

public sealed record PairRequest(string ConfigId, string Environment);

public sealed record VersionRequest(string ConfigId, string Environment, int Number);

public sealed record ProposalIdRequest(long ProposalId);

public sealed record ConfigIdRequest(string ConfigId);

public sealed record ApproverChangeRequest(string ConfigId, long UserId);

public sealed record ConsumerRequest(string ConfigId, string Environment, bool? IncludeSchema = null);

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
