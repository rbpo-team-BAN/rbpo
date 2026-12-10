using System.Net;
using System.Text.Json;
using ConfigRelease.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace ConfigRelease.Tests;

/// <summary>
/// Начальная загрузка при запуске: схемы из seed/*.schema.json и значения из seed/*.values.json
/// проверяются до записи, а сбой записи файла токенов не оставляет заполненную базу без токенов (D-01).
/// </summary>
public sealed class SeedStartupTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"configrelease-seed-{Guid.NewGuid():N}");

    private string SeedDirectory => Path.Combine(root, "seed");

    private string DataDirectory => Path.Combine(root, "data");

    private string DbPath => Path.Combine(DataDirectory, "configrelease.db");

    private string TokensPath => Path.Combine(DataDirectory, DatabaseStartup.kTokensFileName);

    public SeedStartupTests()
    {
        // Каждый тест работает со своей копией файлов начальных данных, чтобы их можно было портить.
        Directory.CreateDirectory(SeedDirectory);
        foreach (var file in Directory.GetFiles(SeedData.DefaultDirectory))
        {
            File.Copy(file, Path.Combine(SeedDirectory, Path.GetFileName(file)));
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private WebApplicationFactory<Program> Start() => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseEnvironment("Testing");
        b.UseSetting("ConnectionStrings:Default", $"Data Source={DbPath}");
        b.UseSetting("CONFIGRELEASE_SEED", "true");
        b.UseSetting("CONFIGRELEASE_SEED_DIR", SeedDirectory);
    });

    private long Count(string table)
    {
        using var connection = new SqliteConnection($"Data Source={DbPath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM {table}";
        return (long)command.ExecuteScalar()!;
    }

    private void EditSchema(string config, Func<string, string> change)
    {
        EditFile($"{config}.schema.json", change);
    }

    private void EditFile(string fileName, Func<string, string> change)
    {
        var path = Path.Combine(SeedDirectory, fileName);
        File.WriteAllText(path, change(File.ReadAllText(path)));
    }

    private void AssertStartupFails()
    {
        using var host = Start();
        var error = Assert.ThrowsAny<Exception>(() => host.Server);
        Assert.Contains("InvalidOperationException", error.ToString());

        AssertDatabaseEmpty();
        Assert.False(File.Exists(TokensPath));
    }

    private void AssertDatabaseEmpty()
    {
        SqliteConnection.ClearAllPools();
        foreach (var table in new[] { "users", "configs", "config_versions", "current_publications", "credentials" })
        {
            Assert.Equal(0, Count(table));
        }
    }

    // Ошибочная схема: запуск останавливается, текущая публикация не появляется, токенов нет.
    [Theory]
    [InlineData("payments", "\"lessOrEqual\": [\"minPoolSize\", \"maxPoolSize\"]", "\"lessOrEqual\": [\"minPoolSize\", \"maxPoolSiz\"]")] // опечатка в правиле
    [InlineData("checkout", "\"min\": 1, \"max\": 120", "\"min\": 121, \"max\": 120\"")]                                          // испорченный JSON
    [InlineData("checkout", "\"min\": 1, \"max\": 120", "\"min\": 121, \"max\": 120")]                                           // min > max
    [InlineData("checkout", "\"min\": 1, \"max\": 120", "\"min\": 1, \"max\": 10")]                                              // начальное значение 30 вне схемы
    [InlineData("payments", "\"type\": \"number\"", "\"type\": \"decimal\"")]                                                     // неизвестный тип
    [InlineData("checkout", "\"min\": 1, \"max\": 120", "\"min\": 1, \"max\": 120, \"max\": 120")]                               // повтор ключа с тем же значением
    public void Invalid_seed_schema_stops_startup_without_publication(string config, string from, string to)
    {
        EditSchema(config, text =>
        {
            Assert.Contains(from, text);
            return text.Replace(from, to);
        });

        AssertStartupFails();
    }

    // Ошибочные начальные значения: запуск останавливается так же, как при ошибке в схеме.
    [Theory]
    [InlineData("checkout.dev.values.json", "\"requestTimeoutSeconds\": 30", "\"requestTimeoutSeconds\": 500")]          // вне min/max
    [InlineData("checkout.prod.values.json", "\"logLevel\": \"Information\"", "\"logLevel\": \"Verbose\"")]               // не из allowed
    [InlineData("checkout.dev.values.json", "\"retryCount\": 3", "\"retryCount\": \"3\"")]                                // строка вместо числа
    [InlineData("payments.prod.values.json", "\"minPoolSize\": 5", "\"minPoolSize\": 50")]                                // нарушено lessOrEqual
    [InlineData("payments.prod.values.json", "\"feePercent\": 1.25", "\"feePercent\": 1.25, \"discount\": 1")]            // поле не из схемы
    [InlineData("payments.dev.values.json", "\"feePercent\": 1.5", "\"feePercent\": 1.5,")]                               // испорченный JSON
    [InlineData("checkout.dev.values.json", "\"retryCount\": 3", "\"retryCount\": 3, \"retryCount\": 3")]                 // повтор ключа с тем же значением
    public void Invalid_seed_values_stop_startup_without_publication(string fileName, string from, string to)
    {
        EditFile(fileName, text =>
        {
            Assert.Contains(from, text);
            return text.Replace(from, to);
        });

        AssertStartupFails();
    }

    [Theory]
    [InlineData("payments.schema.json")]
    [InlineData("checkout.prod.values.json")]
    public void Missing_seed_file_stops_startup(string fileName)
    {
        File.Delete(Path.Combine(SeedDirectory, fileName));
        AssertStartupFails();
    }

    // Файл токенов не записался: база остаётся пустой, повторный запуск с тем же томом всё заполняет.
    [Fact]
    public async Task Tokens_file_failure_leaves_database_recoverable()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(TokensPath); // на месте файла - каталог, запись файла упадёт

        using (var failed = Start())
        {
            Assert.ThrowsAny<Exception>(() => failed.Server);
        }

        AssertDatabaseEmpty();

        Directory.Delete(TokensPath);
        SqliteConnection.ClearAllPools();
        using var second = Start();
        _ = second.Server;

        Assert.True(File.Exists(TokensPath));
        using var tokens = JsonDocument.Parse(await File.ReadAllTextAsync(TokensPath, TestContext.Current.CancellationToken));
        var bob = second.CreateClient();
        bob.DefaultRequestHeaders.Authorization = new("Bearer", tokens.RootElement.GetProperty("users").GetProperty("bob").GetString());
        await (await bob.PostJsonAsync("/versions/list", Http.Pair("checkout", "dev"))).AssertStatusAsync(HttpStatusCode.OK);
        Assert.False(File.Exists(TokensPath + ".tmp"));
    }

    // Правка файлов схемы и значений после заполнения базы не меняет опубликованную версию.
    [Fact]
    public async Task Editing_seed_file_later_does_not_change_published_version()
    {
        string bobToken;
        using (var first = Start())
        {
            _ = first.Server;
            using var tokens = JsonDocument.Parse(await File.ReadAllTextAsync(TokensPath, TestContext.Current.CancellationToken));
            bobToken = tokens.RootElement.GetProperty("users").GetProperty("bob").GetString()!;
        }

        var publishedSchema = SeedData.LoadSchemaJson(SeedDirectory, "checkout");
        var publishedValues = SeedData.LoadValuesJson(SeedDirectory, "checkout", "dev");
        EditSchema("checkout", text => text.Replace("\"max\": 120", "\"max\": 60"));
        EditFile("checkout.dev.values.json", text => text.Replace("\"retryCount\": 3", "\"retryCount\": 7"));
        SqliteConnection.ClearAllPools();

        using var second = Start();
        var bob = second.CreateClient();
        bob.DefaultRequestHeaders.Authorization = new("Bearer", bobToken);
        var version = await (await bob.PostJsonAsync("/versions/get", new { configId = "checkout", environment = "dev", number = 1 })).JsonAsync();
        Assert.Equal(publishedSchema, version.GetProperty("schema").GetRawText());
        Assert.Equal(publishedValues, version.GetProperty("values").GetRawText());
        Assert.Equal(4, Count("config_versions")); // по одной версии на пару, новых не появилось
    }
}
