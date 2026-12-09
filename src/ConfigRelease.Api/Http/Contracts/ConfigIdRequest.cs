namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса списка апруверов конфигурации (O7).</summary>
public sealed record ConfigIdRequest(string ConfigId) : IRequestBody
{
    public string? InvalidField()
    {
        return RequestRules.IsConfigId(ConfigId) ? null : "configId";
    }
}
