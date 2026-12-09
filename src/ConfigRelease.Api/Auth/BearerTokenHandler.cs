using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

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
    public const string kSchemeName = "Bearer";
    private const string kBearerPrefix = "Bearer";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.ContainsKey("Authorization"))
        {
            return AuthenticateResult.NoResult();
        }

        var token = GetAuthorizationToken(Request.Headers.Authorization);
        if (token is null)
        {
            return AuthenticateResult.Fail("Missing or malformed bearer token.");
        }

        var hash = Tokens.Hash(token);
        var credential = await db.Credentials
            .Where(c => c.TokenHash == hash && c.IsActive)
            .Select(c => new { c.UserId, c.ServiceClientId })
            .SingleOrDefaultAsync(Context.RequestAborted);
        if (credential is null)
        {
            return AuthenticateResult.Fail("Unknown or revoked token.");
        }

        // У записи ровно один владелец: это обеспечивает ограничение в базе.
        Sender? sender = credential switch
        {
            { UserId: { } userId } => new Sender(userId, SenderKind.User),
            { ServiceClientId: { } clientId } => new Sender(clientId, SenderKind.ServiceClient),
            _ => null,
        };
        if (sender is null)
        {
            return AuthenticateResult.Fail("Credential has no owner.");
        }

        Logger.LogInformation("Authenticated {SenderKind} {SenderId}", sender.Kind, sender.Id);
        Context.SetSender(sender);

        // Принципал нужен ASP.NET Core только как признак входа: данных отправителя в claims нет.
        var principal = new ClaimsPrincipal(new ClaimsIdentity(kSchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, kSchemeName));
    }

    /// <summary>
    /// Токен из заголовка «Authorization: Bearer &lt;токен&gt;». null, если заголовок повторён,
    /// не разбирается, схема не Bearer или токен пустой.
    /// </summary>
    private static string? GetAuthorizationToken(StringValues header)
    {
        if (header.Count != 1 || !AuthenticationHeaderValue.TryParse(header[0], out var value))
        {
            return null;
        }

        if (!string.Equals(value.Scheme, kBearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(value.Parameter) ? null : value.Parameter;
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = kSchemeName;
        return ApiErrors.Unauthorized().ExecuteAsync(Context);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        return ApiErrors.Forbidden().ExecuteAsync(Context);
    }
}
