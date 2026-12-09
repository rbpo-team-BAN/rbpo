using System.Text.Json;
using ConfigRelease.Api.Schema;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Tests;

/// <summary>Проверка схемы (формат схемы из контракта API) и снимка значений по ней (D-03, шаг 4).</summary>
public sealed class SchemaTests
{
    private const string kPaymentsSchema = """
        {"fields":{"minPoolSize":{"type":"int","required":true,"min":0},"maxPoolSize":{"type":"int","required":true,"min":1},
        "connectTimeoutMs":{"type":"int","required":false,"min":100,"max":60000},"feePercent":{"type":"number","required":true,"min":0,"max":100},
        "mode":{"type":"string","required":false,"nullable":true,"maxLength":5,"allowed":["fast","safe"]},
        "enabled":{"type":"bool","required":false}},
        "rules":[{"lessOrEqual":["minPoolSize","maxPoolSize"]}]}
        """;

    private static ConfigSchema ParseValid(string json)
    {
        using var document = JsonDocument.Parse(json);
        var (schema, violation) = SchemaParser.Parse(document.RootElement);
        Assert.Null(violation);
        return schema!;
    }

    private static SchemaViolation? ParseInvalid(string json)
    {
        using var document = JsonDocument.Parse(json);
        var (schema, violation) = SchemaParser.Parse(document.RootElement);
        Assert.Null(schema);
        return violation;
    }

    private static SchemaViolation? Validate(string values)
    {
        using var document = JsonDocument.Parse(values);
        return SnapshotValidator.Validate(ParseValid(kPaymentsSchema), document.RootElement);
    }

    [Theory]
    [InlineData("checkout")]
    [InlineData("payments")]
    public void Seed_schemas_are_valid(string config)
    {
        ParseValid(SeedData.LoadSchemaJson(SeedData.DefaultDirectory, config));
    }

    // Схема отклоняется при загрузке: неизвестные поля в правилах, неверные типы, min > max и т. п.
    [Theory]
    [InlineData("""{"fields":{"a":{"type":"int","required":true}},"rules":[{"lessOrEqual":["a","b"]}]}""", "b", "lessOrEqual:a:b")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true,"min":5,"max":1}},"rules":[]}""", "a", "min_greater_than_max")]
    [InlineData("""{"fields":{"a":{"type":"long","required":true}},"rules":[]}""", "a", "type")]
    [InlineData("""{"fields":{"a":{"type":"int"}},"rules":[]}""", "a", "required")]
    [InlineData("""{"fields":{"a":{"type":"string","required":true,"minLength":1}},"rules":[]}""", "a", "unknown_key:minLength")]
    [InlineData("""{"fields":{"a":{"type":"string","required":true,"min":1}},"rules":[]}""", "a", "min")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true,"maxLength":3}},"rules":[]}""", "a", "maxLength")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true,"min":1.5}},"rules":[]}""", "a", "min")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true,"allowed":["1"]}},"rules":[]}""", "a", "allowed")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true,"max":3,"allowed":[1,5]}},"rules":[]}""", "a", "allowed")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true},"b":{"type":"int","required":false}},"rules":[{"lessOrEqual":["a","b"]}]}""", "b", "lessOrEqual:a:b")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true},"b":{"type":"string","required":true}},"rules":[{"lessOrEqual":["a","b"]}]}""", "b", "lessOrEqual:a:b")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true}},"rules":[{"greater":["a","a"]}]}""", null, "rule")]
    [InlineData("""{"fields":{},"rules":[]}""", null, "fields")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true}}}""", null, "rules")]
    [InlineData("""{"fields":{"a":{"type":"int","required":true}},"rules":[],"extra":1}""", null, "unknown_key:extra")]
    public void Invalid_schema_is_rejected(string json, string? field, string rule)
    {
        var violation = ParseInvalid(json);
        Assert.NotNull(violation);
        Assert.Equal(SchemaViolation.kSchemaDefinitionInvalid, violation.Code);
        Assert.Equal(field, violation.Field);
        Assert.Equal(rule, violation.Rule);
    }

    [Theory]
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":1.5}""")]                                   // необязательных полей нет
    [InlineData("""{"minPoolSize":10,"maxPoolSize":10,"feePercent":0,"connectTimeoutMs":100,"mode":null}""")]  // границы и явный null
    [InlineData("""{"minPoolSize":0,"maxPoolSize":1,"feePercent":100,"mode":"safe","enabled":false}""")]
    public void Valid_snapshot_passes(string values)
    {
        Assert.Null(Validate(values));
    }

    [Theory]
    [InlineData("""{"maxPoolSize":10,"feePercent":1}""", "minPoolSize", "required")]
    [InlineData("""{"minPoolSize":null,"maxPoolSize":10,"feePercent":1}""", "minPoolSize", "nullable")]
    [InlineData("""{"minPoolSize":"2","maxPoolSize":10,"feePercent":1}""", "minPoolSize", "type")]       // строка вместо числа
    [InlineData("""{"minPoolSize":2.0,"maxPoolSize":10,"feePercent":1}""", "minPoolSize", "type")]       // 2.0 не int
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":"1"}""", "feePercent", "type")]
    [InlineData("""{"minPoolSize":-1,"maxPoolSize":10,"feePercent":1}""", "minPoolSize", "min")]
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":100.01}""", "feePercent", "max")]
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":1,"connectTimeoutMs":99}""", "connectTimeoutMs", "min")]
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":1,"mode":"slow"}""", "mode", "allowed")]
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":1,"mode":"faster"}""", "mode", "maxLength")]
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":1,"enabled":"true"}""", "enabled", "type")]
    [InlineData("""{"minPoolSize":2,"maxPoolSize":10,"feePercent":1,"extra":1}""", "extra", "unknown_field")]
    [InlineData("""{"minPoolSize":8,"maxPoolSize":6,"feePercent":1}""", null, "lessOrEqual:minPoolSize:maxPoolSize")] // T-10
    public void Invalid_snapshot_is_rejected(string values, string? field, string rule)
    {
        var violation = Validate(values);
        Assert.NotNull(violation);
        Assert.Equal(SchemaViolation.kSchemaInvalid, violation.Code);
        Assert.Equal(field, violation.Field);
        Assert.Equal(rule, violation.Rule);
    }

    [Fact]
    public void Snapshot_over_16384_bytes_is_rejected()
    {
        using var schemaDocument = JsonDocument.Parse("""{"fields":{"text":{"type":"string","required":true}},"rules":[]}""");
        var schema = SchemaParser.Parse(schemaDocument.RootElement).Schema!;
        using var big = JsonDocument.Parse(JsonSerializer.Serialize(new { text = new string('x', 16_384) }));
        Assert.Equal("size", SnapshotValidator.Validate(schema, big.RootElement)?.Rule);
    }
}
