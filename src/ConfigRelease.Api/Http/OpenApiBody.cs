using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Описывает JSON-тело ручки только в документе OpenAPI (для DAST и разработчиков).
/// В отличие от Accepts&lt;T&gt;() не участвует в выборе маршрута: иначе маршрутизация
/// отвечала бы 415 раньше проверки вида отправителя, а порядок ответов задаёт D-04.
/// </summary>
public static class OpenApiBody
{
    public static RouteHandlerBuilder JsonBody<T>(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(async (operation, context, ct) =>
        {
            var schema = await context.GetOrCreateSchemaAsync(typeof(T), null, ct);
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new() { Schema = schema },
                },
            };
        });
}
