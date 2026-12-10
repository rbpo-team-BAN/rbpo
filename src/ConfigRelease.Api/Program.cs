using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Endpoints;
using ConfigRelease.Api.Http;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Заголовок Server не раскрывает веб-сервер.
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// Для любой строки подключения, в том числе заданной при развёртывании:
// внешние ключи на каждом соединении (EF Core включает их и сам, здесь правило записано явно);
// команда ждёт право записи не дольше kWriteWaitSeconds, потом отвечает 503 (D-02).
// Без этого SQLite ждал бы 30 секунд по умолчанию.
const int kWriteWaitSeconds = 5;
var connectionString = new SqliteConnectionStringBuilder(
    builder.Configuration.GetConnectionString("Default") ?? DatabaseStartup.kDefaultConnectionString)
{
    ForeignKeys = true,
    DefaultTimeout = kWriteWaitSeconds,
}.ToString();
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<Access>();

// Журнал HTTP-запросов с настройками по умолчанию: тело не пишется,
// значение Authorization заменяется на [Redacted] (D-01).
builder.Services.AddHttpLogging(_ => { });

builder.Services.AddAuthentication(BearerTokenHandler.kSchemeName)
    .AddScheme<AuthenticationSchemeOptions, BearerTokenHandler>(BearerTokenHandler.kSchemeName, null);

// Вход нужен для всех адресов, кроме явно открытых. Открыт только /health (SR-01).
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// Числа в JSON не читаются из строк: "5" не равно 5 (D-03). Это же правило попадает в OpenAPI.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict);
builder.Services.AddOpenApi(options => options.AddRequestExamples());

var app = builder.Build();

DatabaseStartup.Initialize(app);

// Необработанная ошибка: только код, без текста исключения и стека (D-03).
app.UseExceptionHandler(errorApp => errorApp.Run(context => ApiErrors.Internal().ExecuteAsync(context)));
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.CacheControl = "no-store";
    await next();
});
// Ответы маршрутизации без тела (неизвестный адрес, метод, Content-Type) - в той же форме ErrorBody.
app.UseStatusCodePages(context => context.HttpContext.Response.StatusCode switch
{
    404 => ApiErrors.NotFound().ExecuteAsync(context.HttpContext),
    405 => ApiErrors.Error(405, "method_not_allowed").ExecuteAsync(context.HttpContext),
    415 => ApiErrors.UnsupportedMediaType().ExecuteAsync(context.HttpContext),
    var status => ApiErrors.Error(status, "error").ExecuteAsync(context.HttpContext),
});
app.UseHttpLogging();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Json(new HealthDto("ok", "ConfigRelease"), ApiJson.Options))
    .AllowAnonymous();

app.MapReadEndpoints();
app.MapProposalSubmit();
app.MapProposalDecisions();
app.MapApproverEndpoints();
app.MapConsumerEndpoints();

// Описание API для DAST и разработки: /openapi/v1.json, тоже только с токеном.
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("CONFIGRELEASE_OPENAPI"))
{
    app.MapOpenApi();
}

app.Run();

public partial class Program;
