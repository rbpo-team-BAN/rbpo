namespace ConfigRelease.Api.Auth;

/// <summary>
/// Отправитель запроса из записи токена (D-01): только ID и вид.
/// Прав в нём нет - их каждая операция читает из базы при каждом запросе (D-04).
/// </summary>
public sealed record Sender(long Id, SenderKind Kind);
