using System.Net;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Tests;

/// <summary>
/// SR-08, T-08: сервисный клиент получает только текущую публикацию своей пары (O10).
/// checkout-dev-app - (checkout, dev), checkout-prod-app - (checkout, prod), payments-prod-app - (payments, prod).
/// </summary>
public sealed class ConsumerTests : IDisposable
{
    private readonly TestHost host = TestHost.CreateSeeded();

    public void Dispose() => host.Dispose();

    // SR-08 п. 4: по умолчанию - объект значений текущей публикации, без служебных данных.
    [Fact]
    public async Task Client_gets_current_values_of_own_pair()
    {
        host.AddProposal("checkout", Env.Prod, "bob");
        var response = await host.ServiceClient("checkout-prod-app").PostJsonAsync("/consumer/configs/current", Http.Pair("checkout", "prod"));
        await response.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(
            """{"logLevel":"Information","requestTimeoutSeconds":30,"retryCount":3,"newCheckoutEnabled":false,"bannerText":null}""",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // SR-08 п. 4: с includeSchema - номер, схема и те же значения.
    [Fact]
    public async Task Client_gets_publication_with_schema()
    {
        var response = await host.ServiceClient("payments-prod-app").PostJsonAsync("/consumer/configs/current",
            new { configId = "payments", environment = "prod", includeSchema = true });
        await response.AssertStatusAsync(HttpStatusCode.OK);
        var body = await response.JsonAsync();
        Assert.Equal(["number", "schema", "values"], body.EnumerateObject().Select(p => p.Name).ToList());
        Assert.Equal(1, body.GetProperty("number").GetInt32());
        Assert.Equal(SeedData.LoadSchemaJson(SeedData.DefaultDirectory, "payments"), body.GetProperty("schema").GetRawText());
        // Типы значений сохраняются: 1.25 - число, отсутствующий необязательный ключ не появляется.
        Assert.Equal("""{"minPoolSize":5,"maxPoolSize":10,"feePercent":1.25}""", body.GetProperty("values").GetRawText());
    }

    // Выдаётся именно текущая публикация, а не последняя или первая версия.
    [Fact]
    public async Task Client_gets_version_pointed_by_current_publication()
    {
        var envId = host.EnvId("checkout", Env.Dev);
        host.WithDb(db =>
        {
            db.Versions.Add(new ConfigVersion
            {
                EnvId = envId, Number = 2, SchemaJson = SeedData.LoadSchemaJson(SeedData.DefaultDirectory, "checkout"),
                ValuesJson = """{"logLevel":"Warning","requestTimeoutSeconds":45,"retryCount":3,"newCheckoutEnabled":true,"bannerText":"sale"}""",
                PublishedAt = DateTime.UtcNow, PublishedBy = db.Users.Single(u => u.Login == "bob").Id,
            });
            db.SaveChanges();
            db.CurrentPublications.Single(c => c.EnvId == envId).VersionNumber = 2;
            return db.SaveChanges();
        });

        var body = await (await host.ServiceClient("checkout-dev-app").PostJsonAsync("/consumer/configs/current",
            new { configId = "checkout", environment = "dev", includeSchema = true })).JsonAsync();
        Assert.Equal(2, body.GetProperty("number").GetInt32());
        Assert.Equal("sale", body.GetProperty("values").GetProperty("bannerText").GetString());
    }

    // SR-08 п. 1: другая пара той же конфигурации, другая конфигурация, несуществующая - отказ.
    [Theory]
    [InlineData("checkout-prod-app", "checkout", "dev")]
    [InlineData("checkout-prod-app", "payments", "prod")]
    [InlineData("checkout-dev-app", "checkout", "prod")]
    [InlineData("payments-prod-app", "payments", "dev")]
    [InlineData("payments-prod-app", "nonexistent", "prod")]
    public async Task Client_cannot_read_other_pairs(string client, string config, string env)
    {
        var response = await host.ServiceClient(client).PostJsonAsync("/consumer/configs/current",
            new { configId = config, environment = env, includeSchema = true });
        await response.AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal("""{"code":"forbidden"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // SR-08 п. 3: токен человека, даже редактора этой конфигурации, - отказ; без токена - 401.
    [Theory]
    [InlineData("alice")]
    [InlineData("carol")]
    [InlineData("admin")]
    public async Task Human_cannot_use_consumer_endpoint(string login)
    {
        var response = await host.UserClient(login).PostJsonAsync("/consumer/configs/current", Http.Pair("checkout", "prod"));
        await response.AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Anonymous_cannot_use_consumer_endpoint()
    {
        var response = await host.CreateClient().PostJsonAsync("/consumer/configs/current", Http.Pair("checkout", "prod"));
        await response.AssertStatusAsync(HttpStatusCode.Unauthorized);
    }

    // Номер версии в O10 не принимается: лишнее поле не позволяет выбрать старую версию.
    [Fact]
    public async Task Client_cannot_select_version()
    {
        var envId = host.EnvId("checkout", Env.Prod);
        host.WithDb(db =>
        {
            db.Versions.Add(new ConfigVersion
            {
                EnvId = envId, Number = 2, SchemaJson = SeedData.LoadSchemaJson(SeedData.DefaultDirectory, "checkout"),
                ValuesJson = """{"logLevel":"Error","requestTimeoutSeconds":10,"retryCount":0,"newCheckoutEnabled":false,"bannerText":null}""",
                PublishedAt = DateTime.UtcNow,
            });
            db.SaveChanges();
            db.CurrentPublications.Single(c => c.EnvId == envId).VersionNumber = 2;
            return db.SaveChanges();
        });

        var body = await (await host.ServiceClient("checkout-prod-app").PostJsonAsync("/consumer/configs/current",
            new { configId = "checkout", environment = "prod", number = 1, version = 1 })).JsonAsync();
        Assert.Equal("Error", body.GetProperty("logLevel").GetString());
    }

    // Неверный тип includeSchema - 400, а не приведение строки к логическому значению.
    [Fact]
    public async Task Include_schema_must_be_boolean()
    {
        var response = await host.ServiceClient("checkout-prod-app").PostRawAsync("/consumer/configs/current",
            """{"configId":"checkout","environment":"prod","includeSchema":"true"}""");
        await response.AssertStatusAsync(HttpStatusCode.BadRequest);
        Assert.Equal("""{"code":"invalid_body","field":"includeSchema"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
