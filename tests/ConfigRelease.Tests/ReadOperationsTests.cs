using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Tests;

public class ReadOperationsTests
{
    private static readonly string[] ReadPaths = ["versions", "proposals", "history"];

    [Fact]
    public async Task Versions_list_returns_current_version()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        var response = await Api.Get(factory, tokens["editor"], "/configs/payments/envs/dev/versions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<JsonArray>(Api.Ct);
        var item = Assert.Single(list!);
        Assert.Equal(1, item!["number"]!.GetValue<int>());
        Assert.True(item["isCurrent"]!.GetValue<bool>());
        Assert.EndsWith("Z", item["createdAt"]!.GetValue<string>());
        Assert.False(item.AsObject().ContainsKey("values"));
    }

    [Fact]
    public async Task Version_by_number_returns_values()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        var response = await Api.Get(factory, tokens["editor"], "/configs/payments/envs/prod/versions/1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(Api.Ct);
        var expected = JsonNode.Parse("""
            {"logLevel":"Information","requestTimeoutSeconds":30,"featureEnabled":false,"minPoolSize":5,"maxPoolSize":10,"bannerText":null}
            """);
        Assert.True(JsonNode.DeepEquals(expected, body!["values"]));
    }

    [Fact]
    public async Task Missing_version_returns_404()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        var response = await Api.Get(factory, tokens["editor"], "/configs/payments/envs/dev/versions/2");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // D-01-P1: запрос с токеном выполняется, без токена и с хешем вместо токена - отклоняется.
    [Fact]
    public async Task Versions_need_token_not_hash()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        var hash = Base64Url.EncodeToString(Tokens.Hash(tokens["editor"]));
        const string path = "/configs/payments/envs/dev/versions";

        Assert.Equal(HttpStatusCode.OK, (await Api.Get(factory, tokens["editor"], path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Api.Get(factory, null, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Api.Get(factory, hash, path)).StatusCode);
    }

    [Fact]
    public async Task Proposals_list_and_item_return_pair_proposals()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        var own = TestData.AddProposal(factory, "payments", Env.Dev, "editor");
        TestData.AddProposal(factory, "payments", Env.Prod, "editor");

        var list = await (await Api.Get(factory, tokens["editor"], "/configs/payments/envs/dev/proposals"))
            .Content.ReadFromJsonAsync<JsonArray>(Api.Ct);
        var item = await Api.Get(factory, tokens["editor"], $"/configs/payments/envs/dev/proposals/{own}");

        Assert.Equal([own], list!.Select(p => p!["id"]!.GetValue<int>()));
        Assert.Equal(HttpStatusCode.OK, item.StatusCode);
        var body = await item.Content.ReadFromJsonAsync<JsonObject>(Api.Ct);
        Assert.Equal("in_review", body!["status"]!.GetValue<string>());
        Assert.Equal("Debug", body["changes"]!["logLevel"]!["new"]!.GetValue<string>());
    }

    [Fact]
    public async Task History_returns_pair_entries()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        TestData.AddHistory(factory, "payments", Env.Dev, "editor", "submit");
        TestData.AddHistory(factory, "payments", Env.Prod, "editor", "submit");

        var list = await (await Api.Get(factory, tokens["editor"], "/configs/payments/envs/dev/history"))
            .Content.ReadFromJsonAsync<JsonArray>(Api.Ct);

        var entry = Assert.Single(list!);
        Assert.Equal("submit", entry!["action"]!.GetValue<string>());
    }

    // D-04-P1, часть чтения: объект другой конфигурации через адрес своей пары не находится.
    [Fact]
    public async Task Object_of_other_config_via_own_pair_returns_404()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        var foreign = TestData.AddProposal(factory, "notifications", Env.Dev, "other-editor");
        TestData.AddVersion(factory, "notifications", Env.Dev, 2);

        var proposal = await Api.Get(factory, tokens["editor"], $"/configs/payments/envs/dev/proposals/{foreign}");
        var version = await Api.Get(factory, tokens["editor"], "/configs/payments/envs/dev/versions/2");

        Assert.Equal(HttpStatusCode.NotFound, proposal.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, version.StatusCode);
        Assert.DoesNotContain("notifications", await proposal.Content.ReadAsStringAsync(Api.Ct));
    }

    // D-04-P4, часть чтения: права читаются из базы при каждом запросе.
    [Fact]
    public async Task Removed_assignment_applies_to_same_token()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        const string path = "/configs/payments/envs/prod/versions";
        Assert.Equal(HttpStatusCode.OK, (await Api.Get(factory, tokens["approver"], path)).StatusCode);

        factory.WithDb(db =>
        {
            var approverId = db.Users.Single(u => u.Login == "approver").Id;
            db.ProdApprovers.Remove(db.ProdApprovers.Single(a => a.UserId == approverId));
            return db.SaveChanges();
        });

        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Get(factory, tokens["approver"], path)).StatusCode);
    }

    // SR-02, пп. 1–4 и 7.
    [Theory]
    [InlineData("editor", "payments", "dev", HttpStatusCode.OK)]
    [InlineData("editor", "payments", "prod", HttpStatusCode.OK)]
    [InlineData("editor-approver", "payments", "prod", HttpStatusCode.OK)]
    [InlineData("approver", "payments", "prod", HttpStatusCode.OK)]
    [InlineData("approver", "payments", "dev", HttpStatusCode.Forbidden)]
    [InlineData("approver", "notifications", "prod", HttpStatusCode.Forbidden)]
    [InlineData("other-editor", "payments", "dev", HttpStatusCode.Forbidden)]
    [InlineData("admin", "payments", "dev", HttpStatusCode.Forbidden)]
    [InlineData("admin", "payments", "prod", HttpStatusCode.Forbidden)]
    public async Task Read_access_follows_assignments(string login, string config, string env, HttpStatusCode expected)
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        foreach (var path in ReadPaths)
        {
            var response = await Api.Get(factory, tokens[login], $"/configs/{config}/envs/{env}/{path}");
            Assert.Equal(expected, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("/configs/missing/envs/dev/versions")]
    [InlineData("/configs/payments/envs/staging/versions")]
    public async Task Unknown_config_or_env_returns_403(string path)
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Get(factory, tokens["editor"], path)).StatusCode);
    }

    // SR-08, п. 2: сервисный клиент не читает O1–O3 даже своей пары.
    [Fact]
    public async Task Service_client_cannot_read_pair_data()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        foreach (var path in ReadPaths)
        {
            var response = await Api.Get(factory, tokens["payments-dev"], $"/configs/payments/envs/dev/{path}");
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }
}

internal static class Api
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> Get(ConfigReleaseFactory factory, string? token, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        return factory.CreateClient().SendAsync(request, Ct);
    }
}

internal static class TestData
{
    public static int AddProposal(ConfigReleaseFactory factory, string config, Env env, string author) =>
        factory.WithDb(db =>
        {
            var proposal = new Proposal
            {
                PairId = PairId(db, config, env),
                AuthorId = db.Users.Single(u => u.Login == author).Id,
                BaseVersion = 1,
                ChangesJson = """{"logLevel":{"old":"Information","new":"Debug"}}""",
                Status = ProposalStatus.InReview,
                CreatedAt = DateTime.UtcNow,
            };
            db.Proposals.Add(proposal);
            db.SaveChanges();
            return proposal.Id;
        });

    public static void AddVersion(ConfigReleaseFactory factory, string config, Env env, int number) =>
        factory.WithDb(db =>
        {
            db.Versions.Add(new ConfigVersion
            {
                PairId = PairId(db, config, env), Number = number, ValuesJson = "{}", CreatedAt = DateTime.UtcNow,
            });
            return db.SaveChanges();
        });

    public static void AddHistory(ConfigReleaseFactory factory, string config, Env env, string actor, string action) =>
        factory.WithDb(db =>
        {
            db.History.Add(new HistoryEntry
            {
                PairId = PairId(db, config, env),
                Action = action,
                ActorId = db.Users.Single(u => u.Login == actor).Id,
                At = DateTime.UtcNow,
                DetailsJson = JsonSerializer.Serialize(new { proposalId = 1 }),
            });
            return db.SaveChanges();
        });

    private static int PairId(AppDbContext db, string config, Env env) =>
        db.Pairs.Single(p => p.ConfigId == config && p.Env == env).Id;
}
