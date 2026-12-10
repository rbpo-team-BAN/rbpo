using System.Net;
using System.Text.Json;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Tests;

/// <summary>
/// SR-02, T-02, D-04: версии, предложения и история пары (O1–O3) - только по назначениям.
/// В учебных данных: alice - редактор и апрувер prod checkout, bob - редактор checkout,
/// carol - только апрувер prod checkout, dave и erin - payments, admin - без назначений.
/// </summary>
public sealed class PairReadTests : IDisposable
{
    private readonly TestHost host = TestHost.CreateSeeded();

    public PairReadTests()
    {
        host.AddProposal("checkout", Env.Dev, "bob");
        host.AddProposal("checkout", Env.Prod, "alice");
        host.AddProposal("payments", Env.Dev, "erin", """{"minPoolSize":{"old":2,"new":3}}""");
        host.AddProposal("payments", Env.Prod, "dave", """{"minPoolSize":{"old":5,"new":6}}""");
    }

    public void Dispose() => host.Dispose();

    private static readonly string[] PairOperations = ["/versions/list", "/proposals/list", "/history/list"];

    /// <summary>Кто какую пару читает. true - данные возвращаются, false - 403.</summary>
    public static TheoryData<string, string, string, bool> Matrix => new()
    {
        // SR-02 п. 6: редактор читает обе пары своей конфигурации.
        { "bob", "checkout", "dev", true },
        { "bob", "checkout", "prod", true },
        { "alice", "checkout", "dev", true },
        { "alice", "checkout", "prod", true },
        // SR-02 п. 7: апрувер prod читает prod своей конфигурации.
        { "carol", "checkout", "prod", true },
        // SR-02 п. 3: апрувер prod без роли редактора не читает dev.
        { "carol", "checkout", "dev", false },
        // SR-02 пп. 1–2: чужая конфигурация - отказ.
        { "bob", "payments", "dev", false },
        { "bob", "payments", "prod", false },
        { "carol", "payments", "prod", false },
        { "erin", "checkout", "dev", false },
        { "dave", "checkout", "prod", false },
        // SR-02 п. 4: администратор без назначений не читает настройки.
        { "admin", "checkout", "dev", false },
        { "admin", "checkout", "prod", false },
        { "admin", "payments", "prod", false },
        // Несуществующая конфигурация - тот же ответ, что и чужая (D-04).
        { "alice", "nonexistent", "dev", false },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Pair_read_follows_assignments(string login, string config, string env, bool allowed)
    {
        var client = host.UserClient(login);
        foreach (var path in PairOperations)
        {
            var response = await client.PostJsonAsync(path, Http.Pair(config, env));
            await response.AssertStatusAsync(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
            var body = await response.JsonAsync();
            if (allowed)
            {
                Assert.Equal(JsonValueKind.Array, body.ValueKind);
            }
            else
            {
                Assert.Equal("""{"code":"forbidden"}""", body.GetRawText()); // данных в ответе нет
            }
        }

        var version = await client.PostJsonAsync("/versions/get", new { configId = config, environment = env, number = 1 });
        await version.AssertStatusAsync(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
    }

    // Ответы содержат данные только запрошенной пары.
    [Fact]
    public async Task Pair_lists_contain_only_that_pair()
    {
        var bob = host.UserClient("bob");
        var devEnv = host.EnvId("checkout", Env.Dev);
        var devIds = host.WithDb(db => db.Proposals.Where(p => p.EnvId == devEnv).Select(p => p.Id).ToList());

        var proposals = await (await bob.PostJsonAsync("/proposals/list", Http.Pair("checkout", "dev"))).JsonAsync();
        Assert.Equal(devIds, proposals.EnumerateArray().Select(p => p.GetProperty("id").GetInt64()).ToList());

        var history = await (await bob.PostJsonAsync("/history/list", Http.Pair("checkout", "dev"))).JsonAsync();
        Assert.All(history.EnumerateArray(), h =>
        {
            Assert.Equal("checkout", h.GetProperty("configId").GetString());
            Assert.Equal("dev", h.GetProperty("environment").GetString());
        });
        Assert.Equal(devIds.Count, history.GetArrayLength());

        var versions = await (await bob.PostJsonAsync("/versions/list", Http.Pair("checkout", "dev"))).JsonAsync();
        var only = Assert.Single(versions.EnumerateArray());
        Assert.Equal(1, only.GetProperty("number").GetInt32());
        Assert.True(only.GetProperty("isCurrent").GetBoolean());
    }

    // O1: версия возвращается с той же схемой и значениями, что хранятся; типы значений не меняются.
    [Fact]
    public async Task Version_detail_returns_stored_snapshot()
    {
        var response = await host.UserClient("dave").PostJsonAsync("/versions/get",
            new { configId = "payments", environment = "prod", number = 1 });
        await response.AssertStatusAsync(HttpStatusCode.OK);
        var body = await response.JsonAsync();
        Assert.Equal("""{"minPoolSize":5,"maxPoolSize":10,"feePercent":1.25}""", body.GetProperty("values").GetRawText());
        Assert.Equal(SeedData.LoadSchemaJson(SeedData.DefaultDirectory, "payments"), body.GetProperty("schema").GetRawText());
        Assert.True(body.GetProperty("isCurrent").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("publishedBy").ValueKind);
    }

    // O1: признак текущей версии берётся из той же выборки, что и список, и стоит ровно у одной версии.
    [Fact]
    public async Task Current_flag_follows_current_publication()
    {
        var envId = host.EnvId("checkout", Env.Dev);
        host.WithDb(db =>
        {
            var first = db.Versions.Single(v => v.EnvId == envId && v.Number == 1);
            db.Versions.Add(new ConfigVersion
            {
                EnvId = envId, Number = 2, SchemaJson = first.SchemaJson, ValuesJson = first.ValuesJson,
                PublishedAt = DateTime.UtcNow, PublishedBy = db.Users.Single(u => u.Login == "bob").Id,
            });
            db.SaveChanges();
            db.CurrentPublications.Single(c => c.EnvId == envId).VersionNumber = 2;
            return db.SaveChanges();
        });

        var bob = host.UserClient("bob");
        var list = await (await bob.PostJsonAsync("/versions/list", Http.Pair("checkout", "dev"))).JsonAsync();
        Assert.Equal(
            [(1, false), (2, true)],
            list.EnumerateArray().Select(v => (v.GetProperty("number").GetInt32(), v.GetProperty("isCurrent").GetBoolean())).ToList());

        var old = await (await bob.PostJsonAsync("/versions/get", new { configId = "checkout", environment = "dev", number = 1 })).JsonAsync();
        Assert.False(old.GetProperty("isCurrent").GetBoolean());
        var current = await (await bob.PostJsonAsync("/versions/get", new { configId = "checkout", environment = "dev", number = 2 })).JsonAsync();
        Assert.True(current.GetProperty("isCurrent").GetBoolean());
        Assert.Equal(host.UserId("bob"), current.GetProperty("publishedBy").GetInt64());
    }

    // D-04-P1 целиком: A - редактор checkout. В payments, где у A нет назначений, есть предложение;
    // в (checkout, dev) нет версии 3. Чтение предложения и версии, апрув и отклонение чужого предложения
    // получают «не найдено», данные payments не возвращаются, предметное состояние не меняется.
    // Свои объекты те же запросы находят. Механизм - фильтр пары в Access.ReadablePairs.
    [Fact]
    public async Task D04_P1_Object_is_found_by_id_and_pair_together()
    {
        var alice = host.UserClient("alice");
        var foreign = host.AddProposal("payments", Env.Dev, "erin", """{"minPoolSize":{"old":2,"new":3}}""");
        var own = host.AddProposal("checkout", Env.Dev, "bob");
        var missing = host.WithDb(db => db.Proposals.Max(p => p.Id)) + 100;
        var notFound = await (await alice.PostJsonAsync("/proposals/get", new { proposalId = missing }))
            .Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal("""{"code":"not_found"}""", notFound);

        // Негативная: все обращения к чужому предложению и к несуществующей версии - тот же ответ 404.
        var before = host.StateSnapshot();
        var foreignRequests = new (string Path, object Body)[]
        {
            ("/proposals/get", new { proposalId = foreign }),
            ("/versions/get", new { configId = "checkout", environment = "dev", number = 3 }),
            ("/proposals/approve", new { proposalId = foreign }),
            ("/proposals/reject", new { proposalId = foreign, reason = "чужое" }),
        };
        foreach (var (path, body) in foreignRequests)
        {
            var response = await alice.PostJsonAsync(path, body);
            await response.AssertStatusAsync(HttpStatusCode.NotFound);
            Assert.Equal(notFound, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        Assert.Equal(before, host.StateSnapshot());

        // Позитивная: версию и предложение своей пары alice находит и может отклонить предложение в dev.
        await (await alice.PostJsonAsync("/versions/get", new { configId = "checkout", environment = "dev", number = 1 }))
            .AssertStatusAsync(HttpStatusCode.OK);
        var read = await alice.PostJsonAsync("/proposals/get", new { proposalId = own });
        await read.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(own, (await read.JsonAsync()).GetProperty("id").GetInt64());
        var rejected = await alice.PostJsonAsync("/proposals/reject", new { proposalId = own, reason = "своё" });
        await rejected.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal("rejected", (await rejected.JsonAsync()).GetProperty("status").GetString());
    }

    // D-04-P1: объект ищется по ID вместе с доступной парой. Версии 3 нет - 404, чужой драфт - тот же 404.
    [Fact]
    public async Task Object_lookup_is_bound_to_accessible_pair()
    {
        var alice = host.UserClient("alice");
        var foreign = host.WithDb(db => db.Proposals.First(p => p.EnvId == db.ConfigEnvs.Single(e => e.ConfigId == "payments" && e.Env == Env.Prod).Id).Id);
        var missing = host.WithDb(db => db.Proposals.Max(p => p.Id)) + 100;

        var foreignResponse = await alice.PostJsonAsync("/proposals/get", new { proposalId = foreign });
        var missingResponse = await alice.PostJsonAsync("/proposals/get", new { proposalId = missing });
        await foreignResponse.AssertStatusAsync(HttpStatusCode.NotFound);
        await missingResponse.AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(await missingResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), await foreignResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var noVersion = await alice.PostJsonAsync("/versions/get", new { configId = "checkout", environment = "dev", number = 3 });
        await noVersion.AssertStatusAsync(HttpStatusCode.NotFound);

        // Свой драфт читается; лишние поля пары в теле не влияют на поиск.
        var own = host.WithDb(db => db.Proposals.First(p => p.EnvId == db.ConfigEnvs.Single(e => e.ConfigId == "checkout" && e.Env == Env.Prod).Id).Id);
        var ownResponse = await alice.PostJsonAsync("/proposals/get", new { proposalId = own, configId = "payments", environment = "dev" });
        await ownResponse.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(own, (await ownResponse.JsonAsync()).GetProperty("id").GetInt64());
    }

    // SR-02 п. 3: апрувер prod без роли редактора не видит драфты dev по ID.
    [Fact]
    public async Task Prod_approver_cannot_read_dev_proposal_by_id()
    {
        var devProposal = host.WithDb(db => db.Proposals.First(p => p.EnvId == db.ConfigEnvs.Single(e => e.ConfigId == "checkout" && e.Env == Env.Dev).Id).Id);
        await (await host.UserClient("carol").PostJsonAsync("/proposals/get", new { proposalId = devProposal }))
            .AssertStatusAsync(HttpStatusCode.NotFound);
        await (await host.UserClient("bob").PostJsonAsync("/proposals/get", new { proposalId = devProposal }))
            .AssertStatusAsync(HttpStatusCode.OK);
    }

    // Форма Proposal из контракта: все поля присутствуют, null - явно.
    [Fact]
    public async Task Proposal_has_contract_shape()
    {
        var id = host.AddProposal("checkout", Env.Dev, "alice");
        var body = await (await host.UserClient("bob").PostJsonAsync("/proposals/get", new { proposalId = id })).JsonAsync();
        var names = body.EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(
            ["id", "authorId", "baseVersion", "changes", "status", "createdAt", "decidedAt", "decidedBy", "appliedVersion", "reasonCode", "reasonText"],
            names);
        Assert.Equal("in_review", body.GetProperty("status").GetString());
        Assert.Equal(host.UserId("alice"), body.GetProperty("authorId").GetInt64());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("decidedAt").ValueKind);
        Assert.EndsWith("Z", body.GetProperty("createdAt").GetString());
    }

    // D-04-P4 для чтения: права читаются при каждом запросе, токен не перевыпускается.
    [Fact]
    public async Task Removed_approver_loses_read_access_immediately()
    {
        var carol = host.UserClient("carol");
        await (await carol.PostJsonAsync("/versions/list", Http.Pair("checkout", "prod"))).AssertStatusAsync(HttpStatusCode.OK);

        await (await host.UserClient("admin").PostJsonAsync("/approvers/remove",
            new { configId = "checkout", userId = host.UserId("carol") })).AssertStatusAsync(HttpStatusCode.OK);

        await (await carol.PostJsonAsync("/versions/list", Http.Pair("checkout", "prod"))).AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    // SR-08 п. 2: сервисный клиент не вызывает O1–O3 даже для своей пары.
    [Fact]
    public async Task Service_client_cannot_read_pair_data()
    {
        var client = host.ServiceClient("checkout-dev-app");
        foreach (var path in PairOperations)
        {
            await (await client.PostJsonAsync(path, Http.Pair("checkout", "dev"))).AssertStatusAsync(HttpStatusCode.Forbidden);
        }

        await (await client.PostJsonAsync("/versions/get", new { configId = "checkout", environment = "dev", number = 1 }))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await client.PostJsonAsync("/proposals/get", new { proposalId = 1 })).AssertStatusAsync(HttpStatusCode.Forbidden);
    }
}
