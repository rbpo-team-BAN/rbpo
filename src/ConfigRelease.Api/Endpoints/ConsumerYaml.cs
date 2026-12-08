using System.Text;
using System.Text.Json;

namespace ConfigRelease.Api.Endpoints;

/// <summary>
/// YAML для потребителя (D-03, шаг 4). Строки всегда в кавычках, поэтому "60" не станет числом.
/// </summary>
public static class ConsumerYaml
{
    public static string Write(string valuesJson)
    {
        using var document = JsonDocument.Parse(valuesJson);
        var yaml = new StringBuilder();
        foreach (var field in document.RootElement.EnumerateObject())
        {
            // Строка JSON в двойных кавычках - допустимая строка YAML.
            yaml.Append(JsonSerializer.Serialize(field.Name)).Append(": ").Append(Scalar(field.Value)).Append('\n');
        }
        return yaml.ToString();
    }

    private static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => JsonSerializer.Serialize(value.GetString()),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => throw new InvalidOperationException("Only top-level scalar fields are supported."),
    };
}
