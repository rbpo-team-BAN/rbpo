using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConfigRelease.Api.Schema;

/// <summary>Тип значения поля конфигурации. В JSON: string, int, number, bool.</summary>
public enum FieldType { String, Int, Number, Bool }

/// <summary>Правила одного поля. Min/Max - для чисел, MaxLength/Allowed - для строк.</summary>
public sealed record FieldSchema(
    FieldType Type,
    bool Required,
    bool Nullable = false,
    decimal? Min = null,
    decimal? Max = null,
    int? MaxLength = null,
    IReadOnlyList<string>? Allowed = null);

/// <summary>Связь полей: значение первого поля не больше значения второго.</summary>
public sealed record SchemaRule(IReadOnlyList<string> LessOrEqual);

/// <summary>
/// Схема конфигурации из начальных данных, общая для dev и prod.
/// Здесь только модель и чтение из JSON. Значения по схеме проверяет валидатор D-03.
/// </summary>
public sealed record ConfigSchema(
    IReadOnlyDictionary<string, FieldSchema> Fields,
    IReadOnlyList<SchemaRule> Rules)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Читает схему из JSON. Любая ошибка формата - <see cref="FormatException"/>.</summary>
    public static ConfigSchema Parse(string json)
    {
        ConfigSchema? schema;
        try
        {
            schema = JsonSerializer.Deserialize<ConfigSchema>(json, JsonOptions);
        }
        catch (JsonException e)
        {
            throw new FormatException("Invalid config schema JSON.", e);
        }

        if (schema?.Fields is null || schema.Rules is null)
            throw new FormatException("Schema must contain 'fields' and 'rules'.");
        if (schema.Fields.Values.Any(f => f is null))
            throw new FormatException("Field schema must not be null.");

        foreach (var rule in schema.Rules)
        {
            if (rule?.LessOrEqual is not { Count: 2 } pair)
                throw new FormatException("Rule 'lessOrEqual' must name exactly two fields.");
            if (pair.Any(name => !schema.Fields.ContainsKey(name)))
                throw new FormatException("Rule refers to an unknown field.");
        }

        return schema;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
