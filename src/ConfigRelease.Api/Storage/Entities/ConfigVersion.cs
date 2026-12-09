namespace ConfigRelease.Api.Storage;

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
