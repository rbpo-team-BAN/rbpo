namespace ConfigRelease.Api.Http;

/// <summary>Тело изменения списка апруверов (O8). Описание для OpenAPI.</summary>
public sealed record ApproverChangeRequest(string ConfigId, long UserId);
