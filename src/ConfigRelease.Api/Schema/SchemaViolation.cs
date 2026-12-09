namespace ConfigRelease.Api.Schema;

/// <summary>
/// Нарушение при проверке схемы или снимка: код, поле и правило, как в ErrorBody.
/// Например: schema_invalid, поле requestTimeoutSeconds, правило max.
/// </summary>
public sealed record SchemaViolation(string Code, string? Field, string? Rule)
{
    public const string kSchemaInvalid = "schema_invalid";
    public const string kSchemaDefinitionInvalid = "schema_definition_invalid";

    public override string ToString()
    {
        return $"{Code} (поле: {Field ?? "-"}, правило: {Rule ?? "-"})";
    }
}
