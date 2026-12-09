using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ConfigRelease.Api.Storage;

/// <summary>
/// При запуске применяет миграции EF Core. Если база пуста и CONFIGRELEASE_SEED=true,
/// записывает учебные данные, а токены - в seed-tokens.json рядом с файлом базы (D-01).
/// Файл токенов записывается до фиксации транзакции: если запись не удалась, база остаётся пустой
/// и следующий запуск с тем же томом заполнит её заново. Повторный запуск с непустой базой данные не меняет.
/// Каталог файлов начальных данных (схемы и значения) - CONFIGRELEASE_SEED_DIR, по умолчанию seed рядом со сборкой.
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

        var seedDirectory = app.Configuration["CONFIGRELEASE_SEED_DIR"] ?? SeedData.DefaultDirectory;
        var tokensPath = Path.Combine(directory ?? ".", kTokensFileName);
        SeedData.Seed(
            db,
            scope.ServiceProvider.GetRequiredService<TimeProvider>(),
            seedDirectory,
            beforeCommit: tokens => WriteTokensFile(tokensPath, tokens));
        // В журнал пишется только место файла, не токены.
        logger.LogInformation("Seed data created; tokens written to {TokensPath}", tokensPath);
    }

    /// <summary>
    /// Пишет токены во временный файл с правами 0600 и затем заменяет им seed-tokens.json,
    /// чтобы при сбое не остался наполовину записанный файл.
    /// </summary>
    private static void WriteTokensFile(string path, SeedTokens tokens)
    {
        var json = JsonSerializer.Serialize(new { users = tokens.Users, serviceClients = tokens.ServiceClients },
            new JsonSerializerOptions { WriteIndented = true });

        var temporaryPath = path + ".tmp";
        File.Delete(temporaryPath);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; // 0600
        }

        using (var writer = new StreamWriter(temporaryPath, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false), options))
        {
            writer.Write(json);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }
}
