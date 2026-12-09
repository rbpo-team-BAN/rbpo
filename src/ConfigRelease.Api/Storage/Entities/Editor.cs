namespace ConfigRelease.Api.Storage;

/// <summary>editors: редактор конфигурации, действует в обоих окружениях.</summary>
public sealed class Editor
{
    public required string ConfigId { get; init; }
    public long UserId { get; init; }
}
