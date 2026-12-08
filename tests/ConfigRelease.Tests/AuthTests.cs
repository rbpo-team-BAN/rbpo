using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConfigRelease.Tests;

public class AuthTests
{
    private const string WhoAmI = "/test/whoami";

    [Fact]
    public async Task No_token_returns_401()
    {
        using var factory = new ConfigReleaseFactory();
        await factory.SeedAsync();

        var response = await factory.CreateClient().GetAsync(WhoAmI, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_token_returns_401()
    {
        using var factory = new ConfigReleaseFactory();
        await factory.SeedAsync();

        var response = await SendWithHeader(factory, "Bearer " + Tokens.Generate());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Hash_instead_of_token_returns_401()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        var hash = Base64Url.EncodeToString(Tokens.Hash(tokens["editor"]));

        var response = await SendWithHeader(factory, "Bearer " + hash);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Revoked_token_returns_401()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        var hash = Tokens.Hash(tokens["editor"]);
        factory.WithDb(db =>
        {
            db.Credentials.Single(c => c.TokenHash == hash).IsActive = false;
            return db.SaveChanges();
        });

        var response = await SendWithHeader(factory, "Bearer " + tokens["editor"]);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("Basic {0}")]
    [InlineData("Bearer")]
    [InlineData("Bearer ")]
    [InlineData("{0}")]
    public async Task Malformed_header_returns_401(string format)
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        var response = await SendWithHeader(factory, string.Format(format, tokens["editor"]));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task User_token_identifies_user()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        var editorId = factory.WithDb(db => db.Users.Single(u => u.Login == "editor").Id);

        var response = await SendWithHeader(factory, "Bearer " + tokens["editor"]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new Sender(editorId, SenderKind.User), await response.Content.ReadFromJsonAsync<Sender>(Ct));
    }

    [Fact]
    public async Task Bearer_scheme_is_case_insensitive()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        var response = await SendWithHeader(factory, "bearer " + tokens["editor"]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Service_client_token_identifies_client()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        var clientId = factory.WithDb(db => db.ServiceClients.Single(c => c.Name == "payments-prod").Id);

        var response = await SendWithHeader(factory, "Bearer " + tokens["payments-prod"]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new Sender(clientId, SenderKind.ServiceClient), await response.Content.ReadFromJsonAsync<Sender>(Ct));
    }

    [Fact]
    public async Task Whoami_absent_outside_testing()
    {
        using var factory = new ConfigReleaseFactory(environment: "Development");
        var tokens = await factory.SeedAsync();

        var response = await SendWithHeader(factory, "Bearer " + tokens["editor"]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Log_has_redacted_authorization_not_token()
    {
        var logs = new CollectingLoggerProvider();
        using var baseFactory = new ConfigReleaseFactory();
        using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureLogging(l => l.AddProvider(logs)));
        IReadOnlyDictionary<string, string> tokens;
        using (var scope = factory.Services.CreateScope())
            tokens = SeedData.Seed(scope.ServiceProvider.GetRequiredService<AppDbContext>());

        var request = new HttpRequestMessage(HttpMethod.Get, WhoAmI);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + tokens["editor"]);
        var response = await factory.CreateClient().SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(logs.Messages, m => m.Contains("Authorization: [Redacted]"));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(tokens["editor"]));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> SendWithHeader(ConfigReleaseFactory factory, string authorization)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, WhoAmI);
        request.Headers.TryAddWithoutValidation("Authorization", authorization);
        return factory.CreateClient().SendAsync(request, Ct);
    }

    private sealed class CollectingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Collector(Messages);

        public void Dispose() { }

        private sealed class Collector(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => messages.Enqueue(formatter(state, exception));
        }
    }
}
