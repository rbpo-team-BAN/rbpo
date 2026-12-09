namespace ConfigRelease.Api.Http;

/// <summary>Ответ GET /health.</summary>
public sealed record HealthDto(string Status, string Service);
