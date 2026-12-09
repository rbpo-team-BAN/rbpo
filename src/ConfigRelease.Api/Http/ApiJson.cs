using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConfigRelease.Api.Http;

/// <summary>Общие настройки JSON ответов: camelCase, null-поля присутствуют.</summary>
public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
    };
}
