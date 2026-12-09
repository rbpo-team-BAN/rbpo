namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса текущей конфигурации (O10). Описание для OpenAPI.</summary>
public sealed record ConsumerRequest(string ConfigId, string Environment, bool? IncludeSchema = null);
