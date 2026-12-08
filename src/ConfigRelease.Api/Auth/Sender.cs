using System.Globalization;
using System.Security.Claims;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Auth;

/// <summary>
/// Отправитель запроса из записи токена (D-01).
/// Права каждая операция читает из базы при каждом запросе (D-04).
/// </summary>
public sealed record Sender(int Id, SenderKind Kind)
{
    public const string IdClaim = "sender_id";
    public const string KindClaim = "sender_kind";
}

public static class SenderExtensions
{
    public static Sender GetSender(this ClaimsPrincipal user) => new(
        int.Parse(user.FindFirstValue(Sender.IdClaim)!, CultureInfo.InvariantCulture),
        Enum.Parse<SenderKind>(user.FindFirstValue(Sender.KindClaim)!));
}
