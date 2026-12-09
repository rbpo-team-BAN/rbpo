namespace ConfigRelease.Api.Storage;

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
