using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Tests;

/// <summary>
/// Отправка предложения (O4): автор из токена (D-01-P2), разбор опасного JSON (D-03-P1),
/// типы значений (D-03-P2), откат при сбое записи истории (D-02-P3) и сквозной сценарий до O10.
/// </summary>
public sealed class ProposalSubmitTests : IDisposable
{
    private const string kPath = "/proposals/create";

    private readonly TestHost host = TestHost.CreateSeeded();

    public void Dispose() => host.Dispose();

    private static object Submit(string config, string env, object changes, int baseVersion = 1) =>
        new { configId = config, environment = env, baseVersion, changes };

    private static object Retry(int oldValue, int newValue) =>
        new { retryCount = new { old = oldValue, @new = newValue } };

    private Task<HttpResponseMessage> Create(string user, object body) =>
        host.UserClient(user).PostJsonAsync(kPath, body);

    private int ProposalCount() => host.WithDb(db => db.Proposals.Count());

    [Fact]
    public async Task Submit_stores_draft_from_token_and_history()
    {
        var response = await Create("bob", Submit("checkout", "prod", Retry(3, 4)));
        await response.AssertStatusAsync(HttpStatusCode.Created);
        var body = await response.JsonAsync();
        var id = body.GetProperty("id").GetInt64();
        Assert.Equal(host.UserId("bob"), body.GetProperty("authorId").GetInt64());
        Assert.Equal("in_review", body.GetProperty("status").GetString());
        Assert.Equal(4, body.GetProperty("changes").GetProperty("retryCount").GetProperty("new").GetInt32());

        var entry = host.WithDb(db => db.History.Single(h => h.ProposalId == id));
        Assert.Equal(EventTypes.kProposalSubmitted, entry.EventType);
        Assert.Equal(host.UserId("bob"), entry.ActorId);
        var stored = await host.UserClient("alice").PostJsonAsync("/proposals/get", new { proposalId = id });
        await stored.AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task D01_P2_Author_comes_from_token_not_from_request()
    {
        // alice - редактор checkout и апрувер prod checkout, bob - другой редактор.
        var before = host.StateSnapshot();
        var forged = await host.UserClient("alice").PostRawAsync(kPath,
            """{"configId":"checkout","environment":"prod","baseVersion":1,"changes":{"retryCount":{"old":3,"new":4}},"author":"bob"}""");
        await forged.AssertStatusAsync(HttpStatusCode.BadRequest);
        var error = await forged.JsonAsync();
        Assert.Equal("unknown_field", error.GetProperty("code").GetString());
        Assert.Equal("author", error.GetProperty("field").GetString());
        Assert.Equal(before, host.StateSnapshot());

        var alice = host.UserClient("alice");
        alice.DefaultRequestHeaders.Add("X-User", "bob");
        alice.DefaultRequestHeaders.Add("X-Forwarded-User", "bob");
        var created = await alice.PostJsonAsync(kPath, Submit("checkout", "prod", Retry(3, 4)));
        await created.AssertStatusAsync(HttpStatusCode.Created);
        var id = (await created.JsonAsync()).GetProperty("id").GetInt64();
        var aliceId = host.UserId("alice");
        Assert.Equal(aliceId, host.WithDb(db => db.Proposals.Single(p => p.Id == id).AuthorId));
        Assert.Equal(aliceId, host.WithDb(db => db.History.Single(h => h.ProposalId == id).ActorId));

        var afterCreate = host.StateSnapshot();
        var selfApproval = await alice.PostJsonAsync("/proposals/approve", new { proposalId = id });
        await selfApproval.AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(afterCreate, host.StateSnapshot());

        // Другой апрувер prod checkout одобряет то же предложение.
        await (await host.UserClient("carol").PostJsonAsync("/proposals/approve", new { proposalId = id }))
            .AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Errors_follow_request_order()
    {
        var anonymous = host.ClientFor(null);
        var service = host.ServiceClient("checkout-dev-app");
        var bob = host.UserClient("bob");
        await (await anonymous.PostRawAsync(kPath, "{", "text/plain")).AssertStatusAsync(HttpStatusCode.Unauthorized);
        await (await service.PostRawAsync(kPath, "{", "text/plain")).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await bob.PostRawAsync(kPath, "{", "text/plain")).AssertStatusAsync(HttpStatusCode.UnsupportedMediaType);
        await (await bob.PostRawAsync(kPath, new string('x', 16385))).AssertStatusAsync(HttpStatusCode.RequestEntityTooLarge);
        await (await bob.PostRawAsync(kPath, "{")).AssertStatusAsync(HttpStatusCode.BadRequest);
        // dave не редактор checkout, несуществующая конфигурация отвечает так же.
        await (await Create("dave", Submit("checkout", "dev", Retry(3, 4)))).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await Create("bob", Submit("missing", "dev", Retry(3, 4)))).AssertStatusAsync(HttpStatusCode.Forbidden);
        // carol - только апрувер prod checkout: читать может, отправлять нет.
        await (await Create("carol", Submit("checkout", "prod", Retry(3, 4)))).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await Create("bob", Submit("checkout", "dev", Retry(3, 4), baseVersion: 7))).AssertStatusAsync(HttpStatusCode.NotFound);
        await (await Create("bob", Submit("checkout", "dev", Retry(3, 11)))).AssertStatusAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal(0, ProposalCount());
    }

    public static TheoryData<string, int, string, string?> InvalidBodies => new()
    {
        // SR-07, п. 3: форма тела.
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{}}""", 400, "invalid_body", "changes" },
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3}}}""", 400, "invalid_body", "changes.retryCount" },
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":4,"why":"x"}}}""", 400, "invalid_body", "changes.retryCount" },
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":4}},"createdAt":"2026-01-01"}""", 400, "unknown_field", "createdAt" },
        // SR-07, п. 6: базовая версия.
        { """{"configId":"checkout","environment":"dev","baseVersion":0,"changes":{"retryCount":{"old":3,"new":4}}}""", 400, "invalid_body", "baseVersion" },
        { """{"configId":"checkout","environment":"dev","baseVersion":"1","changes":{"retryCount":{"old":3,"new":4}}}""", 400, "invalid_body", "baseVersion" },
        // SR-07, п. 7: поля нет в схеме.
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"poolSize":{"old":3,"new":4}}}""", 422, "schema_invalid", "poolSize" },
        // SR-07, п. 8: old не совпадает или равен new.
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":5,"new":4}}}""", 422, "invalid_change", "retryCount" },
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":3}}}""", 422, "invalid_change", "retryCount" },
        // SR-07, п. 9: тип и ограничения.
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":11}}}""", 422, "schema_invalid", "retryCount" },
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"logLevel":{"old":"Debug","new":"Trace"}}}""", 422, "schema_invalid", "logLevel" },
        // SR-07, п. 10: вложенные значения.
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":[4]}}}""", 400, "invalid_body", "changes.retryCount" },
        { """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":{"v":4}}}}""", 400, "invalid_body", "changes.retryCount" },
    };

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task Invalid_submission_is_rejected_without_draft(string json, int status, string code, string? field)
    {
        var before = host.StateSnapshot();
        var response = await host.UserClient("bob").PostRawAsync(kPath, json);
        Assert.Equal(status, (int)response.StatusCode);
        var error = await response.JsonAsync();
        Assert.Equal(code, error.GetProperty("code").GetString());
        if (field is not null)
        {
            Assert.Equal(field, error.GetProperty("field").GetString());
        }

        Assert.Equal(before, host.StateSnapshot());
    }

    /// <summary>Тело неизвестной длины: заголовка Content-Length нет, сервер считает байты сам.</summary>
    private sealed class EndlessBody(long length) : Stream
    {
        private long left = length;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, left);
            Array.Fill(buffer, (byte)' ', offset, n);
            left -= n;
            return n;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task D03_P1_Dangerous_json_is_rejected_fast_and_server_keeps_working()
    {
        var deep = """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":""" + new string('[', 9) + new string(']', 9) + "}";
        var trailingComma = """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"retryCount":{"old":3,"new":4}},}""";
        var bob = host.UserClient("bob");
        var before = host.StateSnapshot();

        async Task Expect(Func<Task<HttpResponseMessage>> send, HttpStatusCode status, string code)
        {
            var watch = Stopwatch.StartNew();
            var response = await send();
            watch.Stop();
            await response.AssertStatusAsync(status);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
            // Ответ называет правило и не раскрывает внутренние подробности.
            Assert.DoesNotContain("Exception", text);
            Assert.DoesNotContain(" at ", text);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{code}: {watch.Elapsed}");
        }

        await Expect(() => bob.PostRawAsync(kPath, deep), HttpStatusCode.BadRequest, "too_deep");
        await Expect(() => bob.PostRawAsync(kPath, trailingComma), HttpStatusCode.BadRequest, "invalid_json");
        await Expect(async () =>
        {
            var content = new StreamContent(new EndlessBody(4 * 1024 * 1024));
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            Assert.Null(content.Headers.ContentLength);
            return await bob.PostAsync(kPath, content, TestContext.Current.CancellationToken);
        }, HttpStatusCode.RequestEntityTooLarge, "payload_too_large");

        // Память здесь не измеряется: клиент и сервер в одном процессе, и TestServer буферизует всё,
        // что отправил клиент. Память отдельного процесса сервера измерена вручную (G-03 в release-decision.md).
        Assert.Equal(before, host.StateSnapshot());

        // Другой пользователь сразу получает ответы без перезапуска сервера (SR-07, п. 11).
        var alice = host.UserClient("alice");
        await (await host.ClientFor(null).GetAsync("/health", TestContext.Current.CancellationToken)).AssertStatusAsync(HttpStatusCode.OK);
        await (await alice.PostJsonAsync("/versions/list", Http.Pair("checkout", "prod"))).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task D03_P2_Server_decides_value_types()
    {
        var bob = host.UserClient("bob");
        object Timeout(object? value) => Submit("checkout", "prod", new { requestTimeoutSeconds = new { old = 30, @new = value } });
        object Flag(object value) => Submit("checkout", "prod", new { newCheckoutEnabled = new { old = false, @new = value } });

        async Task Reject(object body, string rule)
        {
            var response = await bob.PostJsonAsync(kPath, body);
            await response.AssertStatusAsync(HttpStatusCode.UnprocessableEntity);
            Assert.Equal(rule, (await response.JsonAsync()).GetProperty("rule").GetString());
        }

        await Reject(Timeout("60"), "type");
        await Reject(Timeout(null), "nullable");
        await Reject(Flag("true"), "type");
        var duplicate = await bob.PostRawAsync(kPath,
            """{"configId":"checkout","environment":"prod","baseVersion":1,"changes":{"retryCount":{"old":3,"new":4},"retryCount":{"old":3,"new":5}}}""");
        await duplicate.AssertStatusAsync(HttpStatusCode.BadRequest);
        Assert.Equal("duplicate_key", await duplicate.ErrorCodeAsync());
        Assert.Equal(0, ProposalCount());

        var both = Submit("checkout", "prod", new
        {
            requestTimeoutSeconds = new { old = 30, @new = 60 },
            newCheckoutEnabled = new { old = false, @new = true },
        });
        var created = await bob.PostJsonAsync(kPath, both);
        await created.AssertStatusAsync(HttpStatusCode.Created);
        var id = (await created.JsonAsync()).GetProperty("id").GetInt64();

        // Корректное тело ровно 16 384 байта принимается.
        var prefix = """{"configId":"checkout","environment":"dev","baseVersion":1,"changes":{"bannerText":{"old":null,"new":" """;
        prefix = prefix.TrimEnd(' ');
        const string kSuffix = "\"}}}";
        var edge = prefix + new string('x', 16_384 - Encoding.UTF8.GetByteCount(prefix) - kSuffix.Length) + kSuffix;
        Assert.Equal(16_384, Encoding.UTF8.GetByteCount(edge));
        await (await bob.PostRawAsync(kPath, edge)).AssertStatusAsync(HttpStatusCode.Created);

        await (await host.UserClient("alice").PostJsonAsync("/proposals/approve", new { proposalId = id }))
            .AssertStatusAsync(HttpStatusCode.OK);
        var config = await host.ServiceClient("checkout-prod-app")
            .PostJsonAsync("/consumer/configs/current", Http.Pair("checkout", "prod"));
        await config.AssertStatusAsync(HttpStatusCode.OK);
        var values = await config.JsonAsync();
        Assert.Equal(JsonValueKind.Number, values.GetProperty("requestTimeoutSeconds").ValueKind);
        Assert.Equal(60, values.GetProperty("requestTimeoutSeconds").GetInt32());
        Assert.Equal(JsonValueKind.True, values.GetProperty("newCheckoutEnabled").ValueKind);
    }

    [Fact]
    public async Task D02_P3_History_failure_rolls_back_submission()
    {
        var before = host.StateSnapshot();
        host.WithDb(db => db.Database.ExecuteSqlRaw(
            "CREATE TRIGGER fail_history BEFORE INSERT ON history BEGIN SELECT RAISE(ABORT,'test history write'); END"));
        var response = await Create("bob", Submit("checkout", "dev", Retry(3, 4)));
        await response.AssertStatusAsync(HttpStatusCode.InternalServerError);
        Assert.Equal("internal_error", await response.ErrorCodeAsync());
        host.WithDb(db => db.Database.ExecuteSqlRaw("DROP TRIGGER fail_history"));
        Assert.Equal(before, host.StateSnapshot());
    }

    [Fact]
    public async Task Submitted_draft_goes_through_approval_to_consumer()
    {
        var created = await Create("erin", Submit("payments", "prod", new { maxPoolSize = new { old = 10, @new = 12 } }));
        await created.AssertStatusAsync(HttpStatusCode.Created);
        var id = (await created.JsonAsync()).GetProperty("id").GetInt64();
        await (await host.UserClient("dave").PostJsonAsync("/proposals/approve", new { proposalId = id }))
            .AssertStatusAsync(HttpStatusCode.OK);

        var config = await host.ServiceClient("payments-prod-app")
            .PostJsonAsync("/consumer/configs/current", Http.Pair("payments", "prod"));
        await config.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(12, (await config.JsonAsync()).GetProperty("maxPoolSize").GetInt32());

        // Отправка по устаревшей базе: поле изменилось после версии 1, апрув даёт field_conflict.
        var stale = await Create("erin", Submit("payments", "prod", new { maxPoolSize = new { old = 10, @new = 11 } }));
        await stale.AssertStatusAsync(HttpStatusCode.Created);
        var staleId = (await stale.JsonAsync()).GetProperty("id").GetInt64();
        var conflict = await host.UserClient("dave").PostJsonAsync("/proposals/approve", new { proposalId = staleId });
        await conflict.AssertStatusAsync(HttpStatusCode.Conflict);
        Assert.Equal("field_conflict", await conflict.ErrorCodeAsync());
    }
}
