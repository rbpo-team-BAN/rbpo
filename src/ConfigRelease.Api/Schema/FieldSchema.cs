using System.Text.Json;

namespace ConfigRelease.Api.Schema;

/// <summary>Описание одного поля схемы (FieldSchema в контракте API).</summary>
public sealed record FieldSchema(
    FieldType Type,
    bool Required,
    bool Nullable,
    decimal? Min,
    decimal? Max,
    int? MaxLength,
    IReadOnlyList<JsonElement>? Allowed);
