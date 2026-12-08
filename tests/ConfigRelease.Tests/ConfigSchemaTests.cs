using ConfigRelease.Api.Schema;

namespace ConfigRelease.Tests;

public class ConfigSchemaTests
{
    public const string PaymentsSchemaJson = """
        {
          "fields": {
            "logLevel": { "type": "string", "required": true, "allowed": ["Debug", "Information", "Warning", "Error"] },
            "requestTimeoutSeconds": { "type": "int", "required": true, "min": 1, "max": 120 },
            "featureEnabled": { "type": "bool", "required": true },
            "minPoolSize": { "type": "int", "required": true, "min": 0, "max": 100 },
            "maxPoolSize": { "type": "int", "required": true, "min": 1, "max": 100 },
            "bannerText": { "type": "string", "required": true, "nullable": true, "maxLength": 200 }
          },
          "rules": [ { "lessOrEqual": ["minPoolSize", "maxPoolSize"] } ]
        }
        """;

    [Fact]
    public void Parse_reads_payments_schema()
    {
        var schema = ConfigSchema.Parse(PaymentsSchemaJson);

        Assert.Equal(6, schema.Fields.Count);
        var timeout = schema.Fields["requestTimeoutSeconds"];
        Assert.Equal(FieldType.Int, timeout.Type);
        Assert.Equal(1m, timeout.Min);
        Assert.Equal(120m, timeout.Max);
        Assert.True(schema.Fields["bannerText"].Nullable);
        Assert.False(schema.Fields["logLevel"].Nullable);
        Assert.Equal(["Debug", "Information", "Warning", "Error"], schema.Fields["logLevel"].Allowed!);
        Assert.Equal(["minPoolSize", "maxPoolSize"], schema.Rules[0].LessOrEqual);
    }

    [Fact]
    public void Parse_then_ToJson_roundtrips()
    {
        var first = ConfigSchema.Parse(PaymentsSchemaJson);
        var second = ConfigSchema.Parse(first.ToJson());

        Assert.Equal(first.Fields.Keys, second.Fields.Keys);
        foreach (var (name, field) in first.Fields)
        {
            var other = second.Fields[name];
            Assert.Equal(field.Type, other.Type);
            Assert.Equal(field.Required, other.Required);
            Assert.Equal(field.Nullable, other.Nullable);
            Assert.Equal(field.Min, other.Min);
            Assert.Equal(field.Max, other.Max);
            Assert.Equal(field.MaxLength, other.MaxLength);
            Assert.Equal(field.Allowed, other.Allowed);
        }
        Assert.Equal(first.Rules[0].LessOrEqual, second.Rules[0].LessOrEqual);
    }

    [Theory]
    [InlineData("""{ "fields": { "a": { "type": "date", "required": true } }, "rules": [] }""")]
    [InlineData("""{ "fields": { "a": { "type": "string", "required": true, "pattern": "x" } }, "rules": [] }""")]
    [InlineData("""{ "fields": { "a": { "type": "int", "required": true } }, "rules": [ { "lessOrEqual": ["a", "b"] } ] }""")]
    [InlineData("""{ "fields": { "a": { "type": "int", "required": true } }, "rules": [ { "lessOrEqual": ["a"] } ] }""")]
    [InlineData("""not json""")]
    public void Parse_rejects_bad_schema(string json)
    {
        Assert.Throws<FormatException>(() => ConfigSchema.Parse(json));
    }
}
