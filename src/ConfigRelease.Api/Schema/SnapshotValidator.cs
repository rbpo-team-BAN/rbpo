using System.Text;
using System.Text.Json;

namespace ConfigRelease.Api.Schema;

/// <summary>
/// Проверка полного снимка значений по схеме (D-03, шаг 4; SR-06). Порядок из контракта API:
/// сначала наличие ключа (отсутствует - проверяется required), затем null (проверяется nullable),
/// затем тип и ограничения. После полей проверяются правила сравнения и размер снимка.
/// Строка "60" не проходит числовое поле, 5.0 не проходит поле int: типы не приводятся.
/// </summary>
public static class SnapshotValidator
{
    /// <summary>Наибольший размер снимка в UTF-8 (паспорт, раздел 7).</summary>
    public const int kMaxSnapshotBytes = 16_384;

    public static SchemaViolation? Validate(ConfigSchema schema, JsonElement values)
    {
        if (values.ValueKind != JsonValueKind.Object)
        {
            return Violation(null, "object");
        }

        foreach (var property in values.EnumerateObject())
        {
            if (!schema.Fields.ContainsKey(property.Name))
            {
                return Violation(property.Name, "unknown_field");
            }
        }

        foreach (var (name, field) in schema.Fields)
        {
            if (!values.TryGetProperty(name, out var value))
            {
                if (field.Required)
                {
                    return Violation(name, "required");
                }

                continue;
            }

            if (value.ValueKind == JsonValueKind.Null)
            {
                if (!field.Nullable)
                {
                    return Violation(name, "nullable");
                }

                continue;
            }

            var violation = CheckValue(name, field, value);
            if (violation is not null)
            {
                return violation;
            }
        }

        foreach (var rule in schema.Rules)
        {
            // Поля правила обязательные и ненулевые, поэтому здесь они уже есть и прошли проверку типа.
            if (values.GetProperty(rule.Left).GetDecimal() > values.GetProperty(rule.Right).GetDecimal())
            {
                return Violation(null, rule.Name);
            }
        }

        if (Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(values)) > kMaxSnapshotBytes)
        {
            return Violation(null, "size");
        }

        return null;
    }

    /// <summary>Проверка одного значения, отличного от null: тип, min/max, maxLength, allowed.</summary>
    public static SchemaViolation? CheckValue(string name, FieldSchema field, JsonElement value)
    {
        switch (field.Type)
        {
            case FieldType.Int:
            {
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var integer))
                {
                    return Violation(name, "type");
                }

                var bounds = CheckBounds(name, field, integer);
                if (bounds is not null)
                {
                    return bounds;
                }

                break;
            }
            case FieldType.Number:
            {
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number))
                {
                    return Violation(name, "type");
                }

                var bounds = CheckBounds(name, field, number);
                if (bounds is not null)
                {
                    return bounds;
                }

                break;
            }
            case FieldType.String:
            {
                if (value.ValueKind != JsonValueKind.String)
                {
                    return Violation(name, "type");
                }

                // Длина считается в символах Unicode, а не в байтах или единицах UTF-16.
                if (field.MaxLength is { } maxLength && value.GetString()!.EnumerateRunes().Count() > maxLength)
                {
                    return Violation(name, "maxLength");
                }

                break;
            }
            case FieldType.Bool:
            {
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return Violation(name, "type");
                }

                break;
            }
        }

        if (field.Allowed is { } allowed && !allowed.Any(a => JsonElement.DeepEquals(a, value)))
        {
            return Violation(name, "allowed");
        }

        return null;
    }

    private static SchemaViolation? CheckBounds(string name, FieldSchema field, decimal value)
    {
        if (value < field.Min)
        {
            return Violation(name, "min");
        }

        if (value > field.Max)
        {
            return Violation(name, "max");
        }

        return null;
    }

    private static SchemaViolation Violation(string? field, string rule)
    {
        return new SchemaViolation(SchemaViolation.kSchemaInvalid, field, rule);
    }
}
