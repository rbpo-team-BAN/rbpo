using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace ConfigRelease.Tests;

/// <summary>
/// D-03, шаги 1–2, и коды ответов из D-04: общие ограничения тела для всех ручек с JSON.
/// Проверяется на O1; O4 использует то же чтение тела.
/// </summary>
public sealed class JsonBodyTests : IDisposable
{
    private readonly TestHost host = TestHost.CreateSeeded();

    public void Dispose() => host.Dispose();

    private Task<HttpResponseMessage> Send(byte[] body, string? contentType = "application/json")
    {
        var content = new ByteArrayContent(body);
        if (contentType is not null)
        {
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        return host.UserClient("bob").PostAsync("/versions/list", content, TestContext.Current.CancellationToken);
    }

    private Task<HttpResponseMessage> Send(string body, string? contentType = "application/json") =>
        Send(Encoding.UTF8.GetBytes(body), contentType);

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string body)
    {
        await response.AssertStatusAsync(status);
        Assert.Equal(body, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Valid_body_is_accepted()
    {
        await (await Send("""{"configId":"checkout","environment":"dev"}""")).AssertStatusAsync(HttpStatusCode.OK);
        await (await Send("""{"configId":"checkout","environment":"dev"}""", "application/json; charset=utf-8")).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/xml")]
    [InlineData("application/json; charset=utf-16")]
    [InlineData(null)]
    public async Task Other_content_type_is_415(string? contentType)
    {
        var response = await Send("""{"configId":"checkout","environment":"dev"}""", contentType);
        await AssertError(response, HttpStatusCode.UnsupportedMediaType, """{"code":"unsupported_media_type"}""");
    }

    // Тело больше 16 384 байт - 413 и по Content-Length, и по фактическим байтам без Content-Length.
    [Fact]
    public async Task Body_over_limit_is_413()
    {
        var big = "{\"configId\":\"checkout\",\"environment\":\"dev\",\"pad\":\"" + new string('x', 16_384) + "\"}";
        await AssertError(await Send(big), HttpStatusCode.RequestEntityTooLarge, """{"code":"payload_too_large"}""");

        var chunked = new HttpRequestMessage(HttpMethod.Post, "/versions/list")
        {
            Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(big))),
        };
        chunked.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        chunked.Headers.TransferEncodingChunked = true;
        var response = await host.UserClient("bob").SendAsync(chunked, TestContext.Current.CancellationToken);
        await AssertError(response, HttpStatusCode.RequestEntityTooLarge, """{"code":"payload_too_large"}""");
    }

    [Fact]
    public async Task Body_exactly_at_limit_is_read()
    {
        var prefix = "{\"configId\":\"checkout\",\"environment\":\"dev\",\"pad\":\"";
        var body = prefix + new string('x', 16_384 - prefix.Length - 2) + "\"}";
        Assert.Equal(16_384, Encoding.UTF8.GetByteCount(body));
        await (await Send(body)).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("""{"configId":"checkout","environment":"dev",}""")]             // завершающая запятая
    [InlineData("""{"configId":"checkout", /* c */ "environment":"dev"}""")]     // комментарий
    [InlineData("""{"configId":"checkout","environment":"dev"}{}""")]            // второе значение
    [InlineData("""{"configId":"checkout","environment":"dev"} x""")]            // данные после объекта
    [InlineData("""{"configId":"checkout" "environment":"dev"}""")]              // синтаксис
    [InlineData("")]                                                             // пустое тело
    public async Task Malformed_json_is_400(string body)
    {
        await AssertError(await Send(body), HttpStatusCode.BadRequest, """{"code":"invalid_json"}""");
    }

    [Theory]
    [InlineData("""{"configId":"checkout","environment":"dev","configId":"payments"}""", "configId")]
    [InlineData("""{"configId":"checkout","environment":"dev","x":{"a":1,"a":2}}""", "a")]
    [InlineData("""{"configId":"checkout","environment":"dev","\u0065nvironment":"prod"}""", "environment")] // повтор после декодирования \u0065
    public async Task Duplicate_key_is_400(string body, string field)
    {
        await AssertError(await Send(body), HttpStatusCode.BadRequest, $$"""{"code":"duplicate_key","field":"{{field}}"}""");
    }

    // Не глубже 8 уровней, корень - первый.
    [Fact]
    public async Task Depth_limit_is_8()
    {
        const string kEightLevels = """{"configId":"checkout","environment":"dev","x":[[[[[[{}]]]]]]}""";   // 8 уровней
        const string kNineLevels = """{"configId":"checkout","environment":"dev","x":[[[[[[[{}]]]]]]]}"""; // 9 уровней
        await (await Send(kEightLevels)).AssertStatusAsync(HttpStatusCode.OK);
        await AssertError(await Send(kNineLevels), HttpStatusCode.BadRequest, """{"code":"too_deep"}""");

        var veryDeep = "{\"a\":" + new string('[', 5000) + new string(']', 5000) + "}";
        await AssertError(await Send(veryDeep), HttpStatusCode.BadRequest, """{"code":"too_deep"}""");
    }

    [Fact]
    public async Task Invalid_utf8_is_400()
    {
        var bytes = Encoding.UTF8.GetBytes("""{"configId":"check?","environment":"dev"}""");
        bytes[Array.IndexOf(bytes, (byte)'?')] = 0xFF;
        await AssertError(await Send(bytes), HttpStatusCode.BadRequest, """{"code":"invalid_encoding"}""");
    }

    [Theory]
    [InlineData("""[]""", """{"code":"invalid_body"}""")]
    [InlineData("""{"environment":"dev"}""", """{"code":"invalid_body","field":"configId"}""")]
    [InlineData("""{"configId":"","environment":"dev"}""", """{"code":"invalid_body","field":"configId"}""")]
    [InlineData("""{"configId":5,"environment":"dev"}""", """{"code":"invalid_body","field":"configId"}""")]
    [InlineData("""{"configId":"checkout","environment":"DEV"}""", """{"code":"invalid_body","field":"environment"}""")]
    [InlineData("""{"configId":"checkout","environment":"stage"}""", """{"code":"invalid_body","field":"environment"}""")]
    public async Task Wrong_shape_is_400(string body, string expected)
    {
        await AssertError(await Send(body), HttpStatusCode.BadRequest, expected);
    }

    // ID и номер - положительные целые числа; строки и дроби не приводятся.
    [Theory]
    [InlineData("\"1\"")]
    [InlineData("1.0")]
    [InlineData("1e0")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("9007199254740992")]
    [InlineData("null")]
    public async Task Ids_must_be_plain_positive_integers(string value)
    {
        var client = host.UserClient("bob");
        var proposal = await client.PostRawAsync("/proposals/get", $$"""{"proposalId":{{value}}}""");
        await AssertError(proposal, HttpStatusCode.BadRequest, """{"code":"invalid_body","field":"proposalId"}""");

        var version = await client.PostRawAsync("/versions/get", $$"""{"configId":"checkout","environment":"dev","number":{{value}}}""");
        await AssertError(version, HttpStatusCode.BadRequest, """{"code":"invalid_body","field":"number"}""");
    }

    // Порядок проверок: 401 до тела, 403 по виду отправителя до тела, ошибка тела до 403 по паре.
    [Fact]
    public async Task Check_order()
    {
        var anonymous = await host.CreateClient().PostRawAsync("/versions/list", "not json", "text/plain");
        await anonymous.AssertStatusAsync(HttpStatusCode.Unauthorized);

        var client = await host.ServiceClient("checkout-dev-app").PostRawAsync("/versions/list", "not json", "text/plain");
        await client.AssertStatusAsync(HttpStatusCode.Forbidden);

        var foreignPairBadBody = await host.UserClient("erin").PostRawAsync("/versions/list", """{"configId":"checkout","environment":1}""");
        await foreignPairBadBody.AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    // Ответ об ошибке не содержит текст исключения и сам документ.
    [Fact]
    public async Task Error_does_not_echo_input()
    {
        var response = await Send("""{"configId":"<script>secret</script>", "environment": oops}""");
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("Exception", text);
    }

    // Неизвестный адрес и неверный метод - та же форма ErrorBody.
    [Fact]
    public async Task Routing_errors_use_error_body()
    {
        var bob = host.UserClient("bob");
        await AssertError(await bob.GetAsync("/nope", TestContext.Current.CancellationToken), HttpStatusCode.NotFound, """{"code":"not_found"}""");
        await AssertError(await bob.GetAsync("/versions/list", TestContext.Current.CancellationToken), HttpStatusCode.MethodNotAllowed, """{"code":"method_not_allowed"}""");
    }
}
