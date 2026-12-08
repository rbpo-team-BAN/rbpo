using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ConfigRelease.Api.Storage;

public static class DatabaseStartup
{
    public const string DefaultConnectionString = "Data Source=data/configrelease.db";

    /// <summary>Создаёт каталог файла базы и саму базу по моделям (без миграций).</summary>
    public static void Initialize(WebApplication app)
    {
        var connectionString = app.Configuration.GetConnectionString("Default") ?? DefaultConnectionString;
        var directory = Path.GetDirectoryName(Path.GetFullPath(new SqliteConnectionStringBuilder(connectionString).DataSource));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();

        // Учебные данные создаются только по флагу и только в пустой базе.
        // Так токены в базе и в файле не разойдутся.
        if (app.Configuration["CONFIGRELEASE_SEED"] != "true" || db.Users.Any())
            return;

        var tokens = SeedData.Seed(db);
        var tokensFile = Path.GetFullPath(app.Configuration["Seed:TokensFile"] ?? DefaultTokensFile);
        Directory.CreateDirectory(Path.GetDirectoryName(tokensFile)!);
        File.WriteAllText(tokensFile, JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true }));
    }

    public const string DefaultTokensFile = "data/seed-tokens.json";
}
