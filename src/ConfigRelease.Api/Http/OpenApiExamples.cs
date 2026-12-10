using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Примеры значений полей тел запросов в описании API. По ним клиенты видят допустимый формат,
/// а сканер DAST строит запросы, которые проходят проверку тела и доходят до проверки прав и данных.
/// Значения взяты из учебных данных (конфигурация checkout).
/// </summary>
public static class OpenApiExamples
{
    public static void AddRequestExamples(this OpenApiOptions options)
    {
        options.AddSchemaTransformer((schema, context, ct) =>
        {
            var property = context.JsonPropertyInfo;
            if (property is null || !typeof(IRequestBody).IsAssignableFrom(property.DeclaringType))
            {
                return Task.CompletedTask;
            }

            switch (property.Name)
            {
                case "configId":
                    schema.Examples = [JsonValue.Create("checkout")];
                    break;
                case "environment":
                    schema.Enum = [JsonValue.Create("dev"), JsonValue.Create("prod")];
                    schema.Examples = [JsonValue.Create("prod")];
                    break;
                case "baseVersion":
                case "number":
                case "proposalId":
                    schema.Examples = [JsonValue.Create(1)];
                    break;
                case "userId":
                    schema.Examples = [JsonValue.Create(2)];
                    break;
                case "changes":
                    // Изменение, которое проходит схему checkout и начальное значение retryCount = 3.
                    schema.Examples = [new JsonObject { ["retryCount"] = new JsonObject { ["old"] = 3, ["new"] = 4 } }];
                    break;
                case "reason":
                    schema.Examples = [JsonValue.Create("Проверка DAST")];
                    break;
                case "includeSchema":
                    schema.Examples = [JsonValue.Create(true)];
                    break;
            }

            return Task.CompletedTask;
        });
    }
}
