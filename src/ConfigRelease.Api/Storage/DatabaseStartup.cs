using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Storage;

/// <summary>
/// При запуске применяет миграции EF Core. Если база пуста и CONFIGRELEASE_SEED=true,
/// записывает учебные данные, а токены - в seed-tokens.json рядом с файлом базы (D-01).
/// Повторный запуск с непустой базой данные не меняет.
/// </summary>
public static class DatabaseStartup
{
    // Внешние ключи и время ожидания права записи задаёт Program.cs для любой строки подключения.
    public const string kDefaultConnectionString = "Data Source=data/configrelease.db";

    public const string kTokensFileName = "seed-tokens.json";

    public static void Initialize(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseStartup));

        var dbPath = new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
        var directory = Path.GetDirectoryName(Path.GetFullPath(dbPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        db.Database.Migrate();

        if (!app.Configuration.GetValue<bool>("CONFIGRELEASE_SEED") || db.Users.Any())
        {
            return;
        }

        var tokens = SeedData.Seed(db, scope.ServiceProvider.GetRequiredService<TimeProvider>());
        var tokensPath = Path.Combine(directory ?? ".", kTokensFileName);
        WriteTokensFile(tokensPath, tokens);
        // В журнал пишется только место файла, не токены.
        logger.LogInformation("Seed data created; tokens written to {TokensPath}", tokensPath);
    }

    private static void WriteTokensFile(string path, SeedTokens tokens)
    {
        var json = JsonSerializer.Serialize(new { users = tokens.Users, serviceClients = tokens.ServiceClients },
            new JsonSerializerOptions { WriteIndented = true });
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; // 0600
        }

        using var writer = new StreamWriter(path, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false), options);
        writer.Write(json);
    }
}
