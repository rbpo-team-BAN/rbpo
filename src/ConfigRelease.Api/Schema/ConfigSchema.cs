namespace ConfigRelease.Api.Schema;

/// <summary>Проверенная схема конфигурации: поля и правила сравнения.</summary>
public sealed record ConfigSchema(
    IReadOnlyDictionary<string, FieldSchema> Fields,
    IReadOnlyList<LessOrEqualRule> Rules);
