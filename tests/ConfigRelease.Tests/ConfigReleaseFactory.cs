using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace ConfigRelease.Tests;

/// <summary>
/// Тестовый хост: окружение Testing и своя временная база SQLite.
/// Через settings задаются ключи конфигурации, например CONFIGRELEASE_SEED.
/// </summary>
public class ConfigReleaseFactory(
    string? dbPath = null,
    IReadOnlyDictionary<string, string>? settings = null,
    string environment = "Testing") : WebApplicationFactory<Program>
{
    public string DbPath { get; } = dbPath ?? Path.Combine(Path.GetTempPath(), $"configrelease-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={DbPath}");
        // Переменная окружения разработчика не должна влиять на тесты.
        builder.UseSetting("CONFIGRELEASE_SEED", "false");
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            builder.UseSetting(key, value);
    }

    /// <summary>Заполняет базу тестового хоста начальными данными и возвращает выданные токены.</summary>
    public Task<IReadOnlyDictionary<string, string>> SeedAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return Task.FromResult(SeedData.Seed(db));
    }

    public T WithDb<T>(Func<AppDbContext, T> query)
    {
        using var scope = Services.CreateScope();
        return query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(DbPath + suffix);
    }
}
