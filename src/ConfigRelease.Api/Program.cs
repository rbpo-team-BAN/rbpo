using System.Security.Claims;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Endpoints;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default") ?? DatabaseStartup.DefaultConnectionString;
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

// Журнал HTTP-запросов. Вместо значения Authorization в нём пишется [Redacted].
builder.Services.AddHttpLogging(_ => { });

builder.Services.AddAuthentication(BearerTokenHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, BearerTokenHandler>(BearerTokenHandler.SchemeName, null);

// Вход нужен для всех адресов, кроме явно открытых. Открыт только /health.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

DatabaseStartup.Initialize(app);

app.UseHttpLogging();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    service = "ConfigRelease"
})).AllowAnonymous();

app.MapReadEndpoints();

if (app.Environment.IsEnvironment("Testing"))
{
    // Только для тестов входа: показывает, кем сервер считает отправителя.
    app.MapGet("/test/whoami", (ClaimsPrincipal user) => user.GetSender());
}

app.Run();
