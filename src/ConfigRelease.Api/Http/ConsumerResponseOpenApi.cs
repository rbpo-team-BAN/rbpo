using Microsoft.OpenApi;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Описание ответа O10 в OpenAPI. Форма ответа зависит от includeSchema в теле запроса:
/// без него или с false - объект значений, с true - <see cref="PublicationDto"/>.
/// Produces&lt;T&gt;() описывает только одну форму, поэтому ответ 200 задаётся через oneOf.
/// </summary>
public static class ConsumerResponseOpenApi
{
    public static RouteHandlerBuilder ProducesConsumerConfig(this RouteHandlerBuilder builder)
    {
        return builder.AddOpenApiOperationTransformer(async (operation, context, ct) =>
        {
            var values = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "includeSchema отсутствует или false: значения текущей публикации, имя поля - строка, число, логическое значение или null.",
                AdditionalProperties = new OpenApiSchema
                {
                    Type = JsonSchemaType.String | JsonSchemaType.Number | JsonSchemaType.Boolean | JsonSchemaType.Null,
                },
            };
            var publication = await context.GetOrCreateSchemaAsync(typeof(PublicationDto), null, ct);
            publication.Description = "includeSchema: true: номер, схема и значения текущей публикации.";

            operation.Responses ??= new OpenApiResponses();
            operation.Responses["200"] = new OpenApiResponse
            {
                Description = "Форму ответа выбирает includeSchema в теле запроса.",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new()
                    {
                        Schema = new OpenApiSchema { OneOf = [values, publication] },
                    },
                },
            };
        });
    }
}
