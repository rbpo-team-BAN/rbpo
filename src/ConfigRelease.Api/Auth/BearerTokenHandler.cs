using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConfigRelease.Api.Auth;

/// <summary>
/// Вход по токену (D-01). Берёт токен из заголовка Authorization: Bearer.
/// Ищет в базе действующую запись с его SHA-256.
/// Сам токен нигде не сохраняется и не пишется в журнал.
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
        if (header is null || !header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var token = header[Prefix.Length..];
        if (token.Length == 0)
            return AuthenticateResult.NoResult();

        var hash = Tokens.Hash(token);
        var credential = await db.Credentials.AsNoTracking()
            .SingleOrDefaultAsync(c => c.TokenHash == hash && c.IsActive, Context.RequestAborted);
        if (credential is null)
            return AuthenticateResult.Fail("Unknown or revoked token.");

        var id = credential.Kind == SenderKind.User ? credential.UserId!.Value : credential.ServiceClientId!.Value;
        Logger.LogInformation("Authenticated {SenderKind} {SenderId}", credential.Kind, id);

        var identity = new ClaimsIdentity(
            [
                new Claim(Sender.IdClaim, id.ToString(CultureInfo.InvariantCulture)),
                new Claim(Sender.KindClaim, credential.Kind.ToString()),
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
