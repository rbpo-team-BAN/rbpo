using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConfigRelease.Api.Auth;

/// <summary>
/// Вход по токену (D-01). Берёт токен из заголовка Authorization: Bearer,
/// считает SHA-256 и ищет действующую запись с таким хешом.
/// Токен не сохраняется и не пишется в журнал; в журнал пишется только ID отправителя.
/// Без действительного токена запрос отклоняется с 401 до любой предметной операции.
/// </summary>
public sealed class BearerTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext db) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Bearer";
    private const string Prefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers.Authorization;
        if (string.IsNullOrEmpty(header))
            return AuthenticateResult.NoResult();
        if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.Fail("Unsupported authorization scheme.");

        var token = header[Prefix.Length..].Trim();
        if (token.Length == 0)
            return AuthenticateResult.Fail("Empty token.");

        var hash = Tokens.Hash(token);
        var credential = await db.Credentials.AsNoTracking()
            .Where(c => c.TokenHash == hash && c.IsActive)
            .Select(c => new { c.UserId, c.ServiceClientId })
            .SingleOrDefaultAsync(Context.RequestAborted);
        if (credential is null)
            return AuthenticateResult.Fail("Unknown or revoked token.");

        var sender = credential.UserId is { } userId
            ? new Sender(userId, SenderKind.User)
            : new Sender(credential.ServiceClientId!.Value, SenderKind.ServiceClient);
        Logger.LogInformation("Authenticated {SenderKind} {SenderId}", sender.Kind, sender.Id);

        var identity = new ClaimsIdentity(
            [
                new Claim(Sender.IdClaim, sender.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(Sender.KindClaim, sender.Kind.ToString()),
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = SchemeName;
        return ApiErrors.Unauthorized().ExecuteAsync(Context);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ApiErrors.Forbidden().ExecuteAsync(Context);
}
