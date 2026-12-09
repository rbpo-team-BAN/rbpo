using System.Net;
using System.Text;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Tests;

/// <summary>SR-01, T-01, D-01: операции выполняются только с действительным токеном.</summary>
public sealed class AuthTests : IDisposable
{
    private readonly TestHost host = TestHost.CreateSeeded();

    public void Dispose() => host.Dispose();

    /// <summary>Все операции O1–O11 из D-04 с допустимыми телами.</summary>
    public static TheoryData<string, string, string?> Operations => new()
    {
        { "O1", "/versions/list", """{"configId":"checkout","environment":"dev"}""" },
        { "O1", "/versions/get", """{"configId":"checkout","environment":"dev","number":1}""" },
        { "O2", "/proposals/list", """{"configId":"checkout","environment":"dev"}""" },
        { "O2", "/proposals/get", """{"proposalId":1}""" },
        { "O3", "/history/list", """{"configId":"checkout","environment":"dev"}""" },
        { "O4", "/proposals/create", """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":4}}}""" },
        { "O5", "/proposals/approve", """{"proposalId":1}""" },
        { "O6", "/proposals/reject", """{"proposalId":1,"reason":"no"}""" },
        { "O11", "/proposals/withdraw", """{"proposalId":1}""" },
        { "O7", "/users", null },
        { "O7", "/approvers/list", """{"configId":"checkout"}""" },
        { "O8", "/approvers/add", """{"configId":"checkout","userId":2}""" },
        { "O8", "/approvers/remove", """{"configId":"checkout","userId":1}""" },
        { "O9", "/approvers/history", null },
        { "O10", "/consumer/configs/current", """{"configId":"checkout","environment":"dev"}""" },
    };

    private static HttpRequestMessage Request(string path, string? body, string? authorization)
    {
        var request = body is null
            ? new HttpRequestMessage(HttpMethod.Get, path)
            : new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        return request;
    }

    // SR-01 п. 1: без учётных данных, с пустыми и недействительными - отказ, состояние не меняется.
    [Theory]
    [MemberData(nameof(Operations))]
    public async Task Operation_without_valid_token_is_rejected(string operation, string path, string? body)
    {
        host.AddProposal("checkout", Env.Dev, "bob");
        var before = host.StateSnapshot();
        var client = host.CreateClient();
        var aliceHash = Convert.ToHexString(Tokens.Hash(host.Tokens.Users["alice"]));

        foreach (var authorization in new string?[]
                 {
                     null,                                   // нет заголовка
                     "Bearer ",                              // пустой токен
                     "Bearer not-a-real-token",              // неизвестный токен
                     $"Bearer {aliceHash}",                  // хеш из базы вместо токена (D-01-P1)
                     $"Basic {host.Tokens.Users["alice"]}",  // другая схема
                     host.Tokens.Users["alice"],             // токен без схемы
                 })
        {
            var response = await client.SendAsync(Request(path, body, authorization), TestContext.Current.CancellationToken);
            await response.AssertStatusAsync(HttpStatusCode.Unauthorized);
            Assert.Equal("unauthorized", await response.ErrorCodeAsync());
        }

        Assert.Equal(before, host.StateSnapshot());
        Assert.NotNull(operation);
    }

    // SR-01 п. 1: отозванный токен недействителен, хотя запись в базе осталась.
    [Fact]
    public async Task Revoked_token_is_rejected()
    {
        var alice = host.UserClient("alice");
        await (await alice.PostJsonAsync("/versions/list", Http.Pair("checkout", "dev"))).AssertStatusAsync(HttpStatusCode.OK);

        var hash = Tokens.Hash(host.Tokens.Users["alice"]);
        host.WithDb(db =>
        {
            db.Credentials.Single(c => c.TokenHash == hash).IsActive = false;
            return db.SaveChanges();
        });

        await (await alice.PostJsonAsync("/versions/list", Http.Pair("checkout", "dev"))).AssertStatusAsync(HttpStatusCode.Unauthorized);
    }

    // SR-01 п. 2: /health доступен без входа и не содержит данных.
    [Fact]
    public async Task Health_is_public_and_contains_no_data()
    {
        var response = await host.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);
        await response.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal("""{"status":"ok","service":"ConfigRelease"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // D-01-P1: токена нет ни в базе, ни в журнале; в журнале вместо заголовка [Redacted].
    [Fact]
    public async Task Token_is_stored_and_logged_only_as_hash_or_redacted()
    {
        var token = host.Tokens.Users["alice"];
        await (await host.UserClient("alice").PostJsonAsync("/versions/list", Http.Pair("checkout", "dev")))
            .AssertStatusAsync(HttpStatusCode.OK);

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var tokenBytes = Encoding.UTF8.GetBytes(token);
        foreach (var suffix in new[] { "", "-wal" })
        {
            var path = host.DbPath + suffix;
            if (!File.Exists(path))
            {
                continue;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            Assert.Equal(-1, copy.ToArray().AsSpan().IndexOf(tokenBytes));
        }

        var logs = host.Logs.Messages.ToList();
        Assert.DoesNotContain(logs, m => m.Contains(token, StringComparison.Ordinal));
        Assert.Contains(logs, m => m.Contains("Authorization: [Redacted]", StringComparison.Ordinal));
        Assert.Contains(logs, m => m.Contains($"Authenticated User {host.UserId("alice")}", StringComparison.Ordinal));
    }

    // SR-01 п. 3–4 для O8: исполнитель - владелец токена, а не пользователь из тела или заголовка.
    [Fact]
    public async Task Actor_comes_from_token_not_from_request()
    {
        var admin = host.UserId("admin");
        var alice = host.UserId("alice");
        var erin = host.UserId("erin");

        // У alice нет прав на O8, у admin есть: подстановка admin в тело и заголовок не помогает.
        var aliceClient = host.UserClient("alice");
        aliceClient.DefaultRequestHeaders.Add("X-User", "admin");
        var before = host.StateSnapshot();
        var denied = await aliceClient.PostJsonAsync("/approvers/add",
            new { configId = "payments", userId = erin, actorId = admin, author = "admin" });
        await denied.AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(before, host.StateSnapshot());

        // У admin права есть: в истории исполнитель - admin, а не alice из тела.
        var allowed = await host.UserClient("admin").PostJsonAsync("/approvers/add",
            new { configId = "payments", userId = erin, actorId = alice, author = "alice" });
        await allowed.AssertStatusAsync(HttpStatusCode.OK);
        var entry = host.WithDb(db => db.History.Single(h => h.EventType == EventTypes.kApproverAdded));
        Assert.Equal(admin, entry.ActorId);
    }

    // Токен - 32 случайных байта в base64url (43 символа), токены разные.
    [Fact]
    public void Generated_tokens_are_random_base64url()
    {
        var all = host.Tokens.Users.Values.Concat(host.Tokens.ServiceClients.Values).ToList();
        Assert.All(all, t => Assert.Matches("^[A-Za-z0-9_-]{43}$", t));
        Assert.Equal(all.Count, all.Distinct().Count());
    }
}
