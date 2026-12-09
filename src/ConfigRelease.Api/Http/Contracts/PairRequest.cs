namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса с парой (O1–O3). Сервер читает тело через JsonBody; запись описывает его в OpenAPI.</summary>
public sealed record PairRequest(string ConfigId, string Environment);
