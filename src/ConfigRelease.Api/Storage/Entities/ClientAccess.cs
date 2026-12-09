namespace ConfigRelease.Api.Storage;

/// <summary>client_access: сервисный клиент может читать текущую публикацию пары.</summary>
public sealed class ClientAccess
{
    public long EnvId { get; init; }
    public long ServiceClientId { get; init; }
}
