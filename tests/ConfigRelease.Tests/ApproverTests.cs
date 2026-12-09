using System.Net;
using System.Text.Json;

namespace ConfigRelease.Tests;

/// <summary>SR-09, T-04, D-04: списки апруверов prod видят и меняют только те, кому это разрешено.</summary>
public sealed class ApproverTests : IDisposable
{
    private readonly TestHost host = TestHost.CreateSeeded();

    public void Dispose() => host.Dispose();

    private static List<string> Logins(JsonElement users) =>
        users.EnumerateArray().Select(u => u.GetProperty("login").GetString()!).ToList();

    // SR-09 п. 1: не администратор не меняет список, даже добавляя себя. Состояние и история не меняются.
    [Theory]
    [InlineData("alice", "/approvers/add", "bob")]       // редактор и апрувер checkout добавляет коллегу
    [InlineData("bob", "/approvers/add", "bob")]         // редактор добавляет себя
    [InlineData("carol", "/approvers/remove", "alice")]  // апрувер удаляет другого апрувера
    [InlineData("dave", "/approvers/add", "dave")]       // апрувер payments лезет в checkout
    public async Task Non_admin_cannot_change_approvers(string login, string path, string target)
    {
        var before = host.StateSnapshot();
        var response = await host.UserClient(login).PostJsonAsync(path, new { configId = "checkout", userId = host.UserId(target) });
        await response.AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(before, host.StateSnapshot());
    }

    // SR-09 п. 2: полный список пользователей и O9 - только администратору.
    [Theory]
    [InlineData("alice")]
    [InlineData("carol")]
    [InlineData("dave")]
    public async Task Non_admin_cannot_list_users_or_approver_history(string login)
    {
        var client = host.UserClient(login);
        await (await client.GetAsync("/users", TestContext.Current.CancellationToken)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await client.GetAsync("/approvers/history", TestContext.Current.CancellationToken)).AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    // SR-09 пп. 3–4: список апруверов C видят редактор C, апрувер prod C и администратор.
    [Theory]
    [InlineData("alice", "checkout", true)]
    [InlineData("bob", "checkout", true)]
    [InlineData("carol", "checkout", true)]
    [InlineData("admin", "checkout", true)]
    [InlineData("admin", "payments", true)]
    [InlineData("dave", "checkout", false)]
    [InlineData("erin", "checkout", false)]
    [InlineData("bob", "payments", false)]
    [InlineData("carol", "payments", false)]
    [InlineData("admin", "nonexistent", false)]
    public async Task Approver_list_visibility(string login, string config, bool allowed)
    {
        var response = await host.UserClient(login).PostJsonAsync("/approvers/list", new { configId = config });
        await response.AssertStatusAsync(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        if (!allowed)
        {
            return;
        }

        var expected = config == "checkout" ? new[] { "alice", "carol" } : ["dave"];
        Assert.Equal(expected, Logins(await response.JsonAsync()));
    }

    // SR-09 п. 5: несуществующего пользователя добавить нельзя.
    [Fact]
    public async Task Admin_cannot_add_unknown_user()
    {
        var before = host.StateSnapshot();
        var response = await host.UserClient("admin").PostJsonAsync("/approvers/add", new { configId = "checkout", userId = 9999 });
        await response.AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(before, host.StateSnapshot());
    }

    // Несуществующая конфигурация - 403 и для администратора.
    [Fact]
    public async Task Admin_cannot_change_unknown_config()
    {
        var before = host.StateSnapshot();
        var response = await host.UserClient("admin").PostJsonAsync("/approvers/add",
            new { configId = "nonexistent", userId = host.UserId("bob") });
        await response.AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(before, host.StateSnapshot());
    }

    // SR-09 пп. 7–8, SR-10 п. 1: добавление и удаление меняют только список и пишут историю.
    [Fact]
    public async Task Admin_adds_and_removes_approver_with_history()
    {
        var admin = host.UserClient("admin");
        var erin = host.UserId("erin");
        var versionsBefore = host.WithDb(db => db.Versions.Count());

        var added = await admin.PostJsonAsync("/approvers/add", new { configId = "payments", userId = erin });
        await added.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(["dave", "erin"], Logins(await added.JsonAsync()));

        // Повтор - тот же список, нового события нет.
        var again = await admin.PostJsonAsync("/approvers/add", new { configId = "payments", userId = erin });
        await again.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(["dave", "erin"], Logins(await again.JsonAsync()));

        // erin сразу видит prod payments (права читаются при каждом запросе).
        await (await host.UserClient("erin").PostJsonAsync("/versions/list", Http.Pair("payments", "prod")))
            .AssertStatusAsync(HttpStatusCode.OK);

        var removed = await admin.PostJsonAsync("/approvers/remove", new { configId = "payments", userId = erin });
        await removed.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(["dave"], Logins(await removed.JsonAsync()));

        var removedAgain = await admin.PostJsonAsync("/approvers/remove", new { configId = "payments", userId = erin });
        await removedAgain.AssertStatusAsync(HttpStatusCode.OK);

        var history = await (await admin.GetAsync("/approvers/history", TestContext.Current.CancellationToken)).JsonAsync();
        var events = history.EnumerateArray().ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal("approver_added", events[0].GetProperty("type").GetString());
        Assert.Equal("approver_removed", events[1].GetProperty("type").GetString());
        Assert.All(events, e =>
        {
            Assert.Equal("payments", e.GetProperty("configId").GetString());
            Assert.Equal(JsonValueKind.Null, e.GetProperty("environment").ValueKind);
            Assert.Equal(host.UserId("admin"), e.GetProperty("actorId").GetInt64());
            Assert.Equal(erin, e.GetProperty("details").GetProperty("userId").GetInt64());
        });

        // Версии и публикации не изменились; события списка не попадают в историю пары (O3).
        Assert.Equal(versionsBefore, host.WithDb(db => db.Versions.Count()));
        var pairHistory = await (await host.UserClient("dave").PostJsonAsync("/history/list", Http.Pair("payments", "prod"))).JsonAsync();
        Assert.Equal(0, pairHistory.GetArrayLength());
    }

    // Администратор видит всех пользователей.
    [Fact]
    public async Task Admin_lists_all_users()
    {
        var response = await host.UserClient("admin").GetAsync("/users", TestContext.Current.CancellationToken);
        await response.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(["alice", "bob", "carol", "dave", "erin", "admin"], Logins(await response.JsonAsync()));
    }

    // SR-09 п. 6, SR-10 п. 3: ручек для редакторов, доступа клиентов, администраторов и истории нет.
    [Theory]
    [InlineData("/editors/add")]
    [InlineData("/editors/remove")]
    [InlineData("/admins/add")]
    [InlineData("/clients/access/add")]
    [InlineData("/history/delete")]
    [InlineData("/history/update")]
    public async Task No_api_to_change_other_assignments_or_history(string path)
    {
        var before = host.StateSnapshot();
        var response = await host.UserClient("admin").PostJsonAsync(path,
            new { configId = "checkout", userId = host.UserId("admin"), id = 1 });
        await response.AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(before, host.StateSnapshot());
    }

    // SR-08 п. 2: сервисный клиент не вызывает O7–O9.
    [Fact]
    public async Task Service_client_cannot_use_approver_operations()
    {
        var client = host.ServiceClient("checkout-prod-app");
        var before = host.StateSnapshot();
        await (await client.GetAsync("/users", TestContext.Current.CancellationToken)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await client.GetAsync("/approvers/history", TestContext.Current.CancellationToken)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await client.PostJsonAsync("/approvers/list", new { configId = "checkout" })).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await client.PostJsonAsync("/approvers/add", new { configId = "checkout", userId = 2 })).AssertStatusAsync(HttpStatusCode.Forbidden);
        await (await client.PostJsonAsync("/approvers/remove", new { configId = "checkout", userId = 1 })).AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(before, host.StateSnapshot());
    }

    // D-02: если право записи занято, команда ждёт около 5 секунд и отвечает 503, ничего не меняя.
    // Строка подключения теста время ожидания не задаёт: его задаёт сервер, иначе SQLite ждал бы 30 секунд.
    [Fact]
    public async Task Busy_database_returns_503()
    {
        var before = host.StateSnapshot();
        await using var blocker = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={host.DbPath}");
        await blocker.OpenAsync(TestContext.Current.CancellationToken);
        await using (var command = blocker.CreateCommand())
        {
            command.CommandText = "BEGIN IMMEDIATE;";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var response = await host.UserClient("admin").PostJsonAsync("/approvers/add",
            new { configId = "checkout", userId = host.UserId("bob") });
        stopwatch.Stop();
        await response.AssertStatusAsync(HttpStatusCode.ServiceUnavailable);
        Assert.Equal("database_busy", await response.ErrorCodeAsync());
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(15));

        await using (var rollback = blocker.CreateCommand())
        {
            rollback.CommandText = "ROLLBACK;";
            await rollback.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
        Assert.Equal(before, host.StateSnapshot());
    }
}
