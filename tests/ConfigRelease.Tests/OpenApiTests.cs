using System.Net;
using System.Text.Json;

namespace ConfigRelease.Tests;

/// <summary>Описание API для DAST и клиентов: /openapi/v1.json при CONFIGRELEASE_OPENAPI=true.</summary>
public sealed class OpenApiTests : IDisposable
{
    private readonly TestHost host = TestHost.CreateSeeded();

    public void Dispose() => host.Dispose();

    private async Task<JsonElement> DocumentAsync()
    {
        using var withOpenApi = host.WithWebHostBuilder(b => b.UseSetting("CONFIGRELEASE_OPENAPI", "true"));
        var client = withOpenApi.CreateClient();
        await (await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken)).AssertStatusAsync(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = new("Bearer", host.Tokens.Users["bob"]);
        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        await response.AssertStatusAsync(HttpStatusCode.OK);
        return await response.JsonAsync();
    }

    // O10: ответ описан двумя формами, и выбирает форму includeSchema.
    [Fact]
    public async Task Consumer_response_has_both_shapes()
    {
        var operation = (await DocumentAsync()).GetProperty("paths").GetProperty("/consumer/configs/current").GetProperty("post");
        var schema = operation.GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema");
        var shapes = schema.GetProperty("oneOf").EnumerateArray().ToList();
        Assert.Equal(2, shapes.Count);
        Assert.True(shapes[0].TryGetProperty("additionalProperties", out _));
        Assert.Equal(["number", "schema", "values"], shapes[1].GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList());

        var body = operation.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema");
        Assert.Equal("boolean", body.GetProperty("properties").GetProperty("includeSchema").GetProperty("type").GetString());
    }

    // Тела запросов описаны типами записей; числа не принимаются строкой, служебное свойство Env не попадает в схему.
    [Fact]
    public async Task Request_bodies_are_described()
    {
        var paths = (await DocumentAsync()).GetProperty("paths");
        var version = paths.GetProperty("/versions/get").GetProperty("post").GetProperty("requestBody")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema");
        Assert.Equal(["configId", "environment", "number"], version.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList());
        Assert.Equal("integer", version.GetProperty("properties").GetProperty("number").GetProperty("type").GetString());
        Assert.False(version.GetProperty("properties").TryGetProperty("env", out _));
    }
}
