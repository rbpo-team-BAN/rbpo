using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConfigRelease.Tests;

/// <summary>
/// Тестовый сервер: окружение Testing, своя временная база SQLite, свои учебные данные и токены (D-01).
/// Журнал сервера собирается в память, чтобы проверять, что в него не попадает токен.
/// </summary>
public sealed class TestHost : WebApplicationFactory<Program>
{
    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"configrelease-test-{Guid.NewGuid():N}.db");

    public LogCollector Logs { get; } = new();

    private SeedTokens? tokens;

    public SeedTokens Tokens => tokens ?? throw new InvalidOperationException("Call SeedAsync first.");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={DbPath};Foreign Keys=True;Default Timeout=2");
        // Переменные окружения разработчика не должны влиять на тесты: данные создаёт сам тест.
        builder.UseSetting("CONFIGRELEASE_SEED", "false");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
    }

    /// <summary>Создаёт сервер с учебными данными.</summary>
    public static TestHost CreateSeeded()
    {
        var host = new TestHost();
        _ = host.Server; // запуск: миграции применяются при старте
        host.tokens = host.WithDb(db => SeedData.Seed(db, TimeProvider.System));
        return host;
    }

    public T WithDb<T>(Func<AppDbContext, T> action)
    {
        using var scope = Services.CreateScope();
        return action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public long UserId(string login) => WithDb(db => db.Users.Single(u => u.Login == login).Id);

    public long EnvId(string config, Env env) =>
        WithDb(db => db.ConfigEnvs.Single(p => p.ConfigId == config && p.Env == env).Id);

    /// <summary>Снимок предметного состояния (SR, «Термины»): чтобы проверить, что запрос его не изменил.</summary>
    public string StateSnapshot() => WithDb(db => JsonSerializer.Serialize(new
    {
        proposals = db.Proposals.AsNoTracking().OrderBy(p => p.Id).ToList(),
        versions = db.Versions.AsNoTracking().OrderBy(v => v.EnvId).ThenBy(v => v.Number).ToList(),
        current = db.CurrentPublications.AsNoTracking().OrderBy(c => c.EnvId).ToList(),
        marks = db.FieldMarks.AsNoTracking().OrderBy(m => m.EnvId).ThenBy(m => m.FieldName).ToList(),
        approvers = db.ProdApprovers.AsNoTracking().OrderBy(a => a.ConfigId).ThenBy(a => a.UserId).ToList(),
        history = db.History.AsNoTracking().OrderBy(h => h.Id).ToList(),
        editors = db.Editors.AsNoTracking().OrderBy(a => a.ConfigId).ThenBy(a => a.UserId).ToList(),
        access = db.ClientAccess.AsNoTracking().OrderBy(a => a.EnvId).ThenBy(a => a.ServiceClientId).ToList(),
        admins = db.Users.AsNoTracking().Where(u => u.IsAdmin).Select(u => u.Id).ToList(),
    }));

    /// <summary>
    /// Добавляет предложение и событие истории прямо в базу. Отправка (O4) реализуется отдельно,
    /// а для проверок чтения нужны существующие предложения.
    /// </summary>
    public long AddProposal(string config, Env env, string authorLogin, string changesJson = """{"retryCount":{"old":3,"new":4}}""")
    {
        var envId = EnvId(config, env);
        var authorId = UserId(authorLogin);
        return WithDb(db =>
        {
            var proposal = new Proposal
            {
                EnvId = envId, AuthorId = authorId, BaseVersion = 1, ChangesJson = changesJson,
                Status = ProposalStatus.InReview, CreatedAt = DateTime.UtcNow,
            };
            db.Proposals.Add(proposal);
            db.SaveChanges();
            db.History.Add(new HistoryEntry
            {
                ConfigId = config, EnvId = envId, ProposalId = proposal.Id, ActorId = authorId,
                CreatedAt = DateTime.UtcNow, EventType = EventTypes.ProposalSubmitted,
                DetailsJson = $$"""{"proposalId":{{proposal.Id}},"changes":{{changesJson}}}""",
            });
            db.SaveChanges();
            return proposal.Id;
        });
    }

    public HttpClient ClientFor(string? token)
    {
        var client = CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public HttpClient UserClient(string login) => ClientFor(Tokens.Users[login]);

    public HttpClient ServiceClient(string name) => ClientFor(Tokens.ServiceClients[name]);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
            return;
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(DbPath + suffix);
    }
}

public static class Http
{
    public static Task<HttpResponseMessage> PostJsonAsync(this HttpClient client, string path, object body) =>
        client.PostRawAsync(path, JsonSerializer.Serialize(body));

    public static Task<HttpResponseMessage> PostRawAsync(
        this HttpClient client, string path, string body, string contentType = "application/json") =>
        client.PostAsync(path, new StringContent(body, Encoding.UTF8, MediaTypeHeaderValue.Parse(contentType)));

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    public static async Task<string> ErrorCodeAsync(this HttpResponseMessage response) =>
        (await response.JsonAsync()).GetProperty("code").GetString()!;

    public static async Task AssertStatusAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
            Assert.Fail($"{response.RequestMessage?.RequestUri?.AbsolutePath}: expected {(int)expected}, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    public static object Pair(string config, string env) => new { configId = config, environment = env };
}

/// <summary>Собирает все сообщения журнала сервера.</summary>
public sealed class LogCollector : ILoggerProvider
{
    private readonly ConcurrentQueue<string> messages = new();

    public IEnumerable<string> Messages => messages;

    public ILogger CreateLogger(string categoryName) => new Collector(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Collector(LogCollector owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            owner.messages.Enqueue($"{category}: {formatter(state, exception)}");
    }
}
