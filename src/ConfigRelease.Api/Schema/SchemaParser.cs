using System.Text.Json;

namespace ConfigRelease.Api.Schema;

/// <summary>
/// Разбор и проверка самой схемы конфигурации (формат схемы из контракта API).
/// Схема отклоняется при неизвестных ключах, неверных типах, min &gt; max,
/// неверных значениях allowed и правилах с неизвестными или неподходящими полями.
/// </summary>
public static class SchemaParser
{
    private static readonly HashSet<string> RootKeys = ["fields", "rules"];
    private static readonly HashSet<string> FieldKeys = ["type", "required", "nullable", "min", "max", "maxLength", "allowed"];

    public static (ConfigSchema? Schema, SchemaViolation? Violation) Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Fail(null, "root");
        }

        foreach (var property in root.EnumerateObject())
        {
            if (!RootKeys.Contains(property.Name))
            {
                return Fail(null, $"unknown_key:{property.Name}");
            }
        }

        if (!root.TryGetProperty("fields", out var fieldsElement) || fieldsElement.ValueKind != JsonValueKind.Object)
        {
            return Fail(null, "fields");
        }

        var fields = new Dictionary<string, FieldSchema>(StringComparer.Ordinal);
        foreach (var property in fieldsElement.EnumerateObject())
        {
            if (property.Name.Length == 0 || fields.ContainsKey(property.Name))
            {
                return Fail(property.Name, "name");
            }

            var (field, violation) = ParseField(property.Name, property.Value);
            if (field is null)
            {
                return (null, violation);
            }

            fields[property.Name] = field;
        }

        if (fields.Count == 0)
        {
            return Fail(null, "fields");
        }

        if (!root.TryGetProperty("rules", out var rulesElement) || rulesElement.ValueKind != JsonValueKind.Array)
        {
            return Fail(null, "rules");
        }

        var rules = new List<LessOrEqualRule>();
        foreach (var ruleElement in rulesElement.EnumerateArray())
        {
            var (rule, violation) = ParseRule(ruleElement, fields);
            if (rule is null)
            {
                return (null, violation);
            }

            rules.Add(rule);
        }

        return (new ConfigSchema(fields, rules), null);
    }

    private static (FieldSchema? Field, SchemaViolation? Violation) ParseField(string name, JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return FailField(name, "definition");
        }

        foreach (var property in element.EnumerateObject())
        {
            if (!FieldKeys.Contains(property.Name))
            {
                return FailField(name, $"unknown_key:{property.Name}");
            }
        }

        if (!element.TryGetProperty("type", out var typeElement) || ParseType(typeElement) is not { } type)
        {
            return FailField(name, "type");
        }

        if (!element.TryGetProperty("required", out var requiredElement) || !IsBool(requiredElement))
        {
            return FailField(name, "required");
        }

        var nullable = false;
        if (element.TryGetProperty("nullable", out var nullableElement))
        {
            if (!IsBool(nullableElement))
            {
                return FailField(name, "nullable");
            }

            nullable = nullableElement.GetBoolean();
        }

        var isNumeric = type is FieldType.Int or FieldType.Number;
        decimal? min = null;
        if (element.TryGetProperty("min", out var minElement))
        {
            if (!isNumeric || !TryReadNumber(type, minElement, out var value))
            {
                return FailField(name, "min");
            }

            min = value;
        }

        decimal? max = null;
        if (element.TryGetProperty("max", out var maxElement))
        {
            if (!isNumeric || !TryReadNumber(type, maxElement, out var value))
            {
                return FailField(name, "max");
            }

            max = value;
        }

        if (min > max)
        {
            return FailField(name, "min_greater_than_max");
        }

        int? maxLength = null;
        if (element.TryGetProperty("maxLength", out var maxLengthElement))
        {
            if (type != FieldType.String || maxLengthElement.ValueKind != JsonValueKind.Number ||
                !maxLengthElement.TryGetInt32(out var length) || length < 0)
            {
                return FailField(name, "maxLength");
            }

            maxLength = length;
        }

        var field = new FieldSchema(type, requiredElement.GetBoolean(), nullable, min, max, maxLength, null);

        if (element.TryGetProperty("allowed", out var allowedElement))
        {
            if (allowedElement.ValueKind != JsonValueKind.Array || allowedElement.GetArrayLength() == 0)
            {
                return FailField(name, "allowed");
            }

            var allowed = new List<JsonElement>();
            foreach (var value in allowedElement.EnumerateArray())
            {
                // Каждое допустимое значение само должно проходить тип и ограничения поля; null задаёт nullable.
                if (value.ValueKind == JsonValueKind.Null || SnapshotValidator.CheckValue(name, field, value) is not null)
                {
                    return FailField(name, "allowed");
                }

                allowed.Add(value.Clone());
            }

            field = field with { Allowed = allowed };
        }

        return (field, null);
    }

    private static (LessOrEqualRule? Rule, SchemaViolation? Violation) ParseRule(
        JsonElement element, IReadOnlyDictionary<string, FieldSchema> fields)
    {
        if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Count() != 1 ||
            !element.TryGetProperty("lessOrEqual", out var pair) || pair.ValueKind != JsonValueKind.Array ||
            pair.GetArrayLength() != 2 || pair[0].ValueKind != JsonValueKind.String || pair[1].ValueKind != JsonValueKind.String)
        {
            return (null, new SchemaViolation(SchemaViolation.kSchemaDefinitionInvalid, null, "rule"));
        }

        var rule = new LessOrEqualRule(pair[0].GetString()!, pair[1].GetString()!);

        // В правилах участвуют только существующие обязательные ненулевые числовые поля, и они разные.
        foreach (var name in new[] { rule.Left, rule.Right })
        {
            if (!fields.TryGetValue(name, out var field) || field.Type is not (FieldType.Int or FieldType.Number) ||
                !field.Required || field.Nullable)
            {
                return (null, new SchemaViolation(SchemaViolation.kSchemaDefinitionInvalid, name, rule.Name));
            }
        }

        if (rule.Left == rule.Right)
        {
            return (null, new SchemaViolation(SchemaViolation.kSchemaDefinitionInvalid, rule.Left, rule.Name));
        }

        return (rule, null);
    }

    private static FieldType? ParseType(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return element.GetString() switch
        {
            "int" => FieldType.Int,
            "number" => FieldType.Number,
            "string" => FieldType.String,
            "bool" => FieldType.Bool,
            _ => null,
        };
    }

    private static bool IsBool(JsonElement element)
    {
        return element.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    /// <summary>Граница min/max: для int - целое в диапазоне long, для number - точное decimal.</summary>
    private static bool TryReadNumber(FieldType type, JsonElement element, out decimal value)
    {
        value = 0;
        if (element.ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        if (type == FieldType.Int)
        {
            if (!element.TryGetInt64(out var integer))
            {
                return false;
            }

            value = integer;
            return true;
        }

        return element.TryGetDecimal(out value);
    }

    private static (ConfigSchema? Schema, SchemaViolation? Violation) Fail(string? field, string rule)
    {
        return (null, new SchemaViolation(SchemaViolation.kSchemaDefinitionInvalid, field, rule));
    }

    private static (FieldSchema? Field, SchemaViolation? Violation) FailField(string field, string rule)
    {
        return (null, new SchemaViolation(SchemaViolation.kSchemaDefinitionInvalid, field, rule));
    }
}
