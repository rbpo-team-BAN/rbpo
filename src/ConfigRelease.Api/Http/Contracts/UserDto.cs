namespace ConfigRelease.Api.Http;

/// <summary>Пользователь в ответах O7 и O8.</summary>
public sealed record UserDto(long Id, string Login);
