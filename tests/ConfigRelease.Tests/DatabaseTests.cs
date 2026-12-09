using System.Net;
using System.Text.Json;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConfigRelease.Tests;

/// <summary>Ограничения базы, начальные данные и запуск сервера.</summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"configrelease-start-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private WebApplicationFactory<Program> Start(bool seed) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Testing");
        b.UseSetting("ConnectionStrings:Default", $"Data Source={Path.Combine(directory, "data", "configrelease.db")};Foreign Keys=True");
        b.UseSetting("CONFIGRELEASE_SEED", seed ? "true" : "false");
    });

    // При пустой базе и CONFIGRELEASE_SEED=true сервер пишет данные и файл токенов рядом с базой;
    // повторный запуск с той же базой ничего не меняет, прежние токены работают.
    [Fact]
    public async Task Seed_writes_tokens_file_once_and_restart_keeps_data()
    {
        string aliceToken;
        using (var first = Start(seed: true))
        {
            _ = first.Server;
            var tokensPath = Path.Combine(directory, "data", DatabaseStartup.kTokensFileName);
            Assert.True(File.Exists(tokensPath));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(tokensPath));
            }

            using var tokens = JsonDocument.Parse(await File.ReadAllTextAsync(tokensPath, TestContext.Current.CancellationToken));
            Assert.Equal(6, tokens.RootElement.GetProperty("users").EnumerateObject().Count());
            Assert.Equal(3, tokens.RootElement.GetProperty("serviceClients").EnumerateObject().Count());
            aliceToken = tokens.RootElement.GetProperty("users").GetProperty("alice").GetString()!;

            var adminToken = tokens.RootElement.GetProperty("users").GetProperty("admin").GetString()!;
            var admin = first.CreateClient();
            admin.DefaultRequestHeaders.Authorization = new("Bearer", adminToken);
            await (await admin.PostJsonAsync("/approvers/add", new { configId = "payments", userId = 5 })).AssertStatusAsync(HttpStatusCode.OK);
        }

        var stamp = File.GetLastWriteTimeUtc(Path.Combine(directory, "data", DatabaseStartup.kTokensFileName));
        SqliteConnection.ClearAllPools();

        using var second = Start(seed: true);
        var client = second.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", aliceToken);
        await (await client.PostJsonAsync("/versions/list", Http.Pair("checkout", "prod"))).AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(Path.Combine(directory, "data", DatabaseStartup.kTokensFileName)));

        using var scope = second.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(6, db.Users.Count());
        Assert.True(db.ProdApprovers.Any(a => a.ConfigId == "payments" && a.UserId == 5));
        Assert.Single(db.History);
    }

    // Внешние ключи действуют, даже если в строке подключения нет Foreign Keys=True.
    [Fact]
    public void Foreign_keys_are_enforced_without_connection_string_flag()
    {
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Default", $"Data Source={Path.Combine(directory, "data", "configrelease.db")}");
            b.UseSetting("CONFIGRELEASE_SEED", "false");
        });
        _ = host.Server;
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ConfigEnvs.Add(new ConfigEnv { ConfigId = "no-such-config", Env = Env.Dev });
        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    [Fact]
    public void Without_seed_flag_database_stays_empty()
    {
        using var host = Start(seed: false);
        _ = host.Server;
        using var scope = host.Services.CreateScope();
        Assert.False(scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Any());
        Assert.False(File.Exists(Path.Combine(directory, "data", DatabaseStartup.kTokensFileName)));
    }

    // Учебные данные: обе пары каждой конфигурации, версия 1 - текущая, отметки на все поля схемы.
    [Fact]
    public void Seed_creates_consistent_pairs()
    {
        using var host = TestHost.CreateSeeded();
        host.WithDb(db =>
        {
            Assert.Equal(4, db.ConfigEnvs.Count());
            foreach (var pair in db.ConfigEnvs.ToList())
            {
                Assert.Equal(1, db.CurrentPublications.Single(c => c.EnvId == pair.Id).VersionNumber);
                var version = db.Versions.Single(v => v.EnvId == pair.Id);
                using var schema = JsonDocument.Parse(version.SchemaJson);
                var fields = schema.RootElement.GetProperty("fields").EnumerateObject().Select(f => f.Name).Order().ToList();
                Assert.Equal(fields, db.FieldMarks.Where(m => m.EnvId == pair.Id).Select(m => m.FieldName).ToList().Order().ToList());
            }
            Assert.Equal(9, db.Credentials.Count());
            Assert.All(db.Credentials.ToList(), c => Assert.Equal(32, c.TokenHash.Length));
            return 0;
        });
    }

    /// <summary>Ограничения базы срабатывают даже при ошибке в коде.</summary>
    [Fact]
    public void Database_constraints_hold()
    {
        using var host = TestHost.CreateSeeded();
        var devEnv = host.EnvId("checkout", Env.Dev);
        var prodEnv = host.EnvId("checkout", Env.Prod);
        var paymentsDev = host.EnvId("payments", Env.Dev);

        void Rejects(Action<AppDbContext> change) => host.WithDb(db =>
        {
            change(db);
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
            return 0;
        });

        // Учётные данные: ровно один владелец и 32 байта хеша.
        Rejects(db => db.Credentials.Add(new Credential { TokenHash = Tokens.Hash("x"), IsActive = true }));
        Rejects(db => db.Credentials.Add(new Credential { TokenHash = Tokens.Hash("y"), UserId = 1, ServiceClientId = 1, IsActive = true }));
        Rejects(db => db.Credentials.Add(new Credential { TokenHash = [1, 2, 3], UserId = 1, IsActive = true }));
        // Две версии с одним номером в паре невозможны.
        Rejects(db => db.Versions.Add(new ConfigVersion { EnvId = devEnv, Number = 1, SchemaJson = "{}", ValuesJson = "{}", PublishedAt = DateTime.UtcNow }));
        // Текущая публикация указывает только на версию своей пары.
        Rejects(db => db.CurrentPublications.Single(c => c.EnvId == prodEnv).VersionNumber = 2);
        // Базовая версия предложения - версия той же пары.
        Rejects(db => db.Proposals.Add(new Proposal
        {
            EnvId = devEnv, AuthorId = 1, BaseVersion = 5, ChangesJson = "{}", Status = ProposalStatus.InReview, CreatedAt = DateTime.UtcNow,
        }));
        // Применённое предложение обязано иметь номер публикации и время решения.
        Rejects(db => db.Proposals.Add(new Proposal
        {
            EnvId = devEnv, AuthorId = 1, BaseVersion = 1, ChangesJson = "{}", Status = ProposalStatus.Applied, CreatedAt = DateTime.UtcNow,
        }));
        // Событие истории ссылается на пару своей конфигурации.
        Rejects(db => db.History.Add(new HistoryEntry
        {
            ConfigId = "checkout", EnvId = paymentsDev, ActorId = 1, CreatedAt = DateTime.UtcNow,
            EventType = EventTypes.kProposalSubmitted, DetailsJson = "{}",
        }));
        // Неизвестный вид события и несуществующий исполнитель.
        Rejects(db => db.History.Add(new HistoryEntry
        {
            ConfigId = "checkout", ActorId = 1, CreatedAt = DateTime.UtcNow, EventType = "approver_promoted", DetailsJson = "{}",
        }));
        Rejects(db => db.History.Add(new HistoryEntry
        {
            ConfigId = "checkout", ActorId = 999, CreatedAt = DateTime.UtcNow, EventType = EventTypes.kApproverAdded, DetailsJson = "{}",
        }));
        // Удалить пользователя, на которого ссылается история, нельзя.
        host.AddProposal("checkout", Env.Dev, "bob");
        Rejects(db => db.Users.Remove(db.Users.Single(u => u.Login == "bob")));
    }
}
