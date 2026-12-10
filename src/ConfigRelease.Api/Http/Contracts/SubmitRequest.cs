using System.Text.Json;
using System.Text.Json.Serialization;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Тело отправки предложения (O4, тип Submit в RFC 0001).
/// Лишние поля в корне отклоняются: автор и время берутся не из тела (SR-07, п. 3; D-01-P2).
/// Здесь проверяется только форма. Схема, базовая версия и old проверяются в самой операции.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitRequest(string ConfigId, string Environment, int BaseVersion, JsonElement Changes)
    : IRequestBody
{
    /// <summary>Окружение после проверки InvalidField. В JSON не входит.</summary>
    [JsonIgnore]
    public Env Env => RequestRules.ToEnv(Environment);

    public string? InvalidField()
    {
        if (!RequestRules.IsConfigId(ConfigId))
        {
            return "configId";
        }

        if (!RequestRules.IsEnvironment(Environment))
        {
            return "environment";
        }

        if (!RequestRules.IsVersionNumber(BaseVersion))
        {
            return "baseVersion";
        }

        // changes - непустой объект. У каждого поля ровно old и new, оба скалярные (SR-07, пп. 3, 10).
        if (Changes.ValueKind != JsonValueKind.Object || !Changes.EnumerateObject().Any())
        {
            return "changes";
        }

        foreach (var change in Changes.EnumerateObject())
        {
            if (!IsChange(change.Value))
            {
                return $"changes.{change.Name}";
            }
        }

        return null;
    }

    private static bool IsChange(JsonElement change)
    {
        if (change.ValueKind != JsonValueKind.Object || change.EnumerateObject().Count() != 2)
        {
            return false;
        }

        return change.TryGetProperty("old", out var oldValue) && IsScalar(oldValue)
            && change.TryGetProperty("new", out var newValue) && IsScalar(newValue);
    }

    private static bool IsScalar(JsonElement value)
    {
        return value.ValueKind is JsonValueKind.String or JsonValueKind.Number
            or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;
    }
}
