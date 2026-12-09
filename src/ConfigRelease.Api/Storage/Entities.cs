namespace ConfigRelease.Api.Storage;

// Сущности повторяют модель данных из RFC 0001, раздел 2.
// Навигационных свойств нет: связи и ограничения заданы в AppDbContext,
// а запросы явно соединяют таблицы. Так видно, какие данные читает каждая проверка прав.

public enum Env
{
    Dev,
    Prod,
}

public enum ProposalStatus
{
    InReview,
    Applied,
    Rejected,
}

/// <summary>Коды завершения предложения из контракта API (RFC 0001, тип Proposal).</summary>
public static class ReasonCodes
{
    public const string ManualRejection = "manual_rejection";
    public const string Withdrawn = "withdrawn";
    public const string FieldConflict = "field_conflict";
    public const string SchemaInvalid = "schema_invalid";

    public static readonly string[] All = [ManualRejection, Withdrawn, FieldConflict, SchemaInvalid];
}

/// <summary>Виды событий истории из контракта API (RFC 0001, тип EventData).</summary>
public static class EventTypes
{
    public const string ProposalSubmitted = "proposal_submitted";
    public const string ProposalApplied = "proposal_applied";
    public const string ProposalRejected = "proposal_rejected";
    public const string ProposalWithdrawn = "proposal_withdrawn";
    public const string ProposalConflict = "proposal_conflict";
    public const string ProposalSchemaInvalid = "proposal_schema_invalid";
    public const string ApproverAdded = "approver_added";
    public const string ApproverRemoved = "approver_removed";

    public static readonly string[] All =
    [
        ProposalSubmitted, ProposalApplied, ProposalRejected, ProposalWithdrawn,
        ProposalConflict, ProposalSchemaInvalid, ApproverAdded, ApproverRemoved,
    ];
}

/// <summary>configs: стабильный ключ конфигурации, например payments.</summary>
public sealed class Config
{
    public required string Id { get; init; }
}

/// <summary>config_envs: пара «конфигурация + окружение».</summary>
public sealed class ConfigEnv
{
    public long Id { get; init; }
    public required string ConfigId { get; init; }
    public Env Env { get; init; }
}

/// <summary>config_versions: неизменяемый снимок схемы и значений.</summary>
public sealed class ConfigVersion
{
    public long EnvId { get; init; }
    public int Number { get; init; }
    public required string SchemaJson { get; init; }
    public required string ValuesJson { get; init; }
    public DateTime PublishedAt { get; init; }
    public long? PublishedBy { get; init; }
}

/// <summary>current_publications: одна строка на пару, указывает текущую версию.</summary>
public sealed class CurrentPublication
{
    public long EnvId { get; init; }
    public int VersionNumber { get; set; }
}

/// <summary>proposals: предложение изменений. Содержимое после отправки не меняется.</summary>
public sealed class Proposal
{
    public long Id { get; init; }
    public long EnvId { get; init; }
    public long AuthorId { get; init; }
    public int BaseVersion { get; init; }
    public required string ChangesJson { get; init; }
    public ProposalStatus Status { get; set; }
    public DateTime CreatedAt { get; init; }
    public DateTime? DecidedAt { get; set; }
    public long? DecidedBy { get; set; }
    public string? ReasonCode { get; set; }
    public string? ReasonText { get; set; }
    public int? AppliedVersion { get; set; }
}

/// <summary>field_marks: номер последней публикации, в которой менялось поле.</summary>
public sealed class FieldMark
{
    public long EnvId { get; init; }
    public required string FieldName { get; init; }
    public int LastChangedVersion { get; set; }
}

/// <summary>history: запись о действии. Через API не меняется и не удаляется.</summary>
public sealed class HistoryEntry
{
    public long Id { get; init; }
    public required string ConfigId { get; init; }
    public long? EnvId { get; init; }
    public long? ProposalId { get; init; }
    public long ActorId { get; init; }
    public DateTime CreatedAt { get; init; }
    public required string EventType { get; init; }
    public required string DetailsJson { get; init; }
}

/// <summary>users: человек. is_admin даёт право управлять списками апруверов prod.</summary>
public sealed class User
{
    public long Id { get; init; }
    public required string Login { get; init; }
    public bool IsAdmin { get; init; }
}

/// <summary>service_clients: приложение-потребитель.</summary>
public sealed class ServiceClient
{
    public long Id { get; init; }
    public required string Name { get; init; }
}

/// <summary>
/// credentials: SHA-256 токена и владелец (D-01). Ровно одно из UserId и ServiceClientId задано.
/// Сам токен в базе не хранится.
/// </summary>
public sealed class Credential
{
    public long Id { get; init; }
    public required byte[] TokenHash { get; init; }
    public long? UserId { get; init; }
    public long? ServiceClientId { get; init; }
    public bool IsActive { get; set; }
}

/// <summary>editors: редактор конфигурации, действует в обоих окружениях.</summary>
public sealed class Editor
{
    public required string ConfigId { get; init; }
    public long UserId { get; init; }
}

/// <summary>prod_approvers: апрувер prod конфигурации. Список меняет администратор (O8).</summary>
public sealed class ProdApprover
{
    public required string ConfigId { get; init; }
    public long UserId { get; init; }
}

/// <summary>client_access: сервисный клиент может читать текущую публикацию пары.</summary>
public sealed class ClientAccess
{
    public long EnvId { get; init; }
    public long ServiceClientId { get; init; }
}
