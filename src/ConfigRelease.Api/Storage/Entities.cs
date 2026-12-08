namespace ConfigRelease.Api.Storage;

// Классы таблиц без логики. Проверки и смену статусов делают команды.

/// <summary>Вид отправителя запроса.</summary>
public enum SenderKind { User, ServiceClient }

/// <summary>Окружение пары. В адресах - dev и prod.</summary>
public enum Env { Dev, Prod }

public enum ProposalStatus { InReview, Applied, Rejected }

public class User
{
    public int Id { get; set; }
    public required string Login { get; set; }
}

public class ServiceClient
{
    public int Id { get; set; }
    public required string Name { get; set; }
}

/// <summary>Учётные данные: хранится только SHA-256 токена (D-01).</summary>
public class Credential
{
    public int Id { get; set; }
    public required byte[] TokenHash { get; set; }
    public SenderKind Kind { get; set; }
    public int? UserId { get; set; }
    public int? ServiceClientId { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Конфигурация. Id стоит в адресах на месте {c}. Схема общая для dev и prod.</summary>
public class Config
{
    public required string Id { get; set; }
    public required string SchemaJson { get; set; }
}

/// <summary>Пара (конфигурация, окружение) и номер её текущей публикации.</summary>
public class Pair
{
    public int Id { get; set; }
    public required string ConfigId { get; set; }
    public Env Env { get; set; }
    public int CurrentVersion { get; set; }
}

/// <summary>Опубликованная версия пары. После создания не меняется (SR-05).</summary>
public class ConfigVersion
{
    public int Id { get; set; }
    public int PairId { get; set; }
    public int Number { get; set; }
    public required string ValuesJson { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedBy { get; set; }
}

/// <summary>Номер версии, в которой поле последний раз меняло значение (D-02).</summary>
public class FieldMark
{
    public int PairId { get; set; }
    public required string Field { get; set; }
    public int LastChangedVersion { get; set; }
}

public class Proposal
{
    public int Id { get; set; }
    public int PairId { get; set; }
    public int AuthorId { get; set; }
    public int BaseVersion { get; set; }
    public required string ChangesJson { get; set; }
    public ProposalStatus Status { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    public int? DecidedBy { get; set; }
}

/// <summary>Запись истории (SR-10). Через API не меняется и не удаляется.</summary>
public class HistoryEntry
{
    public int Id { get; set; }
    public int? PairId { get; set; }
    public string? ConfigId { get; set; }
    public required string Action { get; set; }
    public int ActorId { get; set; }
    public DateTime At { get; set; }
    public required string DetailsJson { get; set; }
}

public class Editor
{
    public int UserId { get; set; }
    public required string ConfigId { get; set; }
}

public class ProdApprover
{
    public int UserId { get; set; }
    public required string ConfigId { get; set; }
}

public class Admin
{
    public int UserId { get; set; }
}

public class ClientPair
{
    public int ServiceClientId { get; set; }
    public int PairId { get; set; }
}
