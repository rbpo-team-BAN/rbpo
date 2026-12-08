using System.Net;
using ConfigRelease.Api.Endpoints;

namespace ConfigRelease.Tests;

public class ConsumerTests
{
    private const string PaymentsProd = "/consumer/configs/payments/envs/prod";

    // SR-08, п. 4: полная текущая конфигурация в YAML, без служебных данных.
    [Fact]
    public async Task Client_gets_own_pair_as_yaml()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        var response = await Api.Get(factory, tokens["payments-prod"], PaymentsProd);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/yaml", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(
            """
            "logLevel": "Information"
            "requestTimeoutSeconds": 30
            "featureEnabled": false
            "minPoolSize": 5
            "maxPoolSize": 10
            "bannerText": null

            """.ReplaceLineEndings("\n"),
            await response.Content.ReadAsStringAsync(Api.Ct));
    }

    // SR-08, п. 1.
    [Theory]
    [InlineData("/consumer/configs/payments/envs/dev")]
    [InlineData("/consumer/configs/notifications/envs/prod")]
    [InlineData("/consumer/configs/missing/envs/prod")]
    public async Task Client_cannot_get_other_pair(string path)
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Get(factory, tokens["payments-prod"], path)).StatusCode);
    }

    // SR-08, п. 3.
    [Fact]
    public async Task Consumer_endpoint_rejects_people_and_anonymous()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Get(factory, tokens["editor"], PaymentsProd)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Api.Get(factory, null, PaymentsProd)).StatusCode);
    }

    // D-03, шаг 4: строка, похожая на число или bool, остаётся строкой.
    [Fact]
    public void Yaml_keeps_types_explicit()
    {
        var yaml = ConsumerYaml.Write("""{"a":"60","b":60,"c":"yes","d":"x\n\"q\"","e":true,"f":null,"g":1.5}""");

        Assert.Equal(
            "\"a\": \"60\"\n\"b\": 60\n\"c\": \"yes\"\n\"d\": \"x\\n\\u0022q\\u0022\"\n\"e\": true\n\"f\": null\n\"g\": 1.5\n",
            yaml);
    }
}
