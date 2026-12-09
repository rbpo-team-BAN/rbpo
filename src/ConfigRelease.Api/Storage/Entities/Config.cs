namespace ConfigRelease.Api.Storage;

/// <summary>configs: стабильный ключ конфигурации, например payments.</summary>
public sealed class Config
{
    public required string Id { get; init; }
}
