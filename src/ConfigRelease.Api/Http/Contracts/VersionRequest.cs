namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса версии по номеру (O1). Описание для OpenAPI.</summary>
public sealed record VersionRequest(string ConfigId, string Environment, int Number);
