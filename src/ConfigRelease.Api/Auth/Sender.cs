using System.Globalization;
using System.Security.Claims;

namespace ConfigRelease.Api.Auth;

public enum SenderKind
{
    User,
    ServiceClient,
}

/// <summary>
/// Отправитель запроса из записи токена (D-01): только ID и вид.
/// Прав в нём нет - их каждая операция читает из базы при каждом запросе (D-04).
/// </summary>
public sealed record Sender(long Id, SenderKind Kind)
{
    public const string IdClaim = "sender_id";
    public const string KindClaim = "sender_kind";
}

public static class SenderExtensions
{
    public static Sender GetSender(this ClaimsPrincipal principal) => new(
        long.Parse(principal.FindFirstValue(Sender.IdClaim)!, CultureInfo.InvariantCulture),
        Enum.Parse<SenderKind>(principal.FindFirstValue(Sender.KindClaim)!));
}
