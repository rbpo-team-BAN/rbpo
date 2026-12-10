using System.Text.Json;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Schema;

namespace ConfigRelease.Api.Storage;

/// <summary>
/// Учебные данные: две конфигурации в обоих окружениях и пользователи с разными правами
/// (паспорт, раздел 9). Схема конфигурации задаётся файлом seed/&lt;конфигурация&gt;.schema.json,
/// один файл на конфигурацию для dev и prod. Значения версии 1 каждой пары задаёт файл
/// seed/&lt;конфигурация&gt;.&lt;окружение&gt;.values.json. Файлы читаются только при заполнении пустой базы:
/// правка файла потом не меняет уже опубликованные версии.
///
/// До записи в базу проверяются схемы и начальные снимки значений (SchemaParser, SnapshotValidator).
/// Повтор ключа в файле тоже считается ошибкой, как и в теле запроса (D-03).
/// Ошибка в файле останавливает запуск, и в базе не появляется ни одной записи.
///
/// Пользователи:
/// - alice: редактор checkout, апрувер prod checkout;
/// - bob: редактор checkout;
/// - carol: апрувер prod checkout, не редактор;
/// - dave: редактор payments, апрувер prod payments;
/// - erin: редактор payments;
/// - admin: администратор, без назначений на конфигурации.
///
/// Сервисные клиенты: checkout-dev-app (checkout, dev), checkout-prod-app (checkout, prod),
/// payments-prod-app (payments, prod).
/// </summary>
public static class SeedData
{
    public const string kSeedDirectoryName = "seed";

    /// <summary>Каталог seed рядом со сборкой сервера; туда его копируют сборка и dotnet publish.</summary>
    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, kSeedDirectoryName);

    private static readonly string[] ConfigIds = ["checkout", "payments"];

    /// <summary>Пары с начальной версией. Имя окружения входит в имя файла значений.</summary>
    private static readonly (string Config, string EnvName, Env Env)[] Pairs =
    [
        ("checkout", "dev", Env.Dev),
        ("checkout", "prod", Env.Prod),
        ("payments", "dev", Env.Dev),
        ("payments", "prod", Env.Prod),
    ];

    /// <summary>Повтор ключа в файле начальных данных - ошибка, а не «последний ключ побеждает».</summary>
    private static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };

    /// <summary>
    /// Заполняет пустую базу в одной транзакции и возвращает токены, которые больше нигде не сохраняются.
    /// beforeCommit вызывается с токенами до фиксации: если он упадёт (например, не записался файл токенов),
    /// транзакция откатится, база останется пустой, и следующий запуск заполнит её заново.
    /// </summary>
    public static SeedTokens Seed(
        AppDbContext db, TimeProvider time, string seedDirectory, Action<SeedTokens>? beforeCommit = null)
    {
        if (db.Users.Any())
        {
            throw new InvalidOperationException("Начальные данные записываются только в пустую базу.");
        }

        // Всё, что читается из файлов, проверяется до первой записи в базу.
        var versions = PrepareVersions(seedDirectory);

        var now = time.GetUtcNow().UtcDateTime;
        using var transaction = db.Database.BeginTransaction();

        db.Configs.AddRange(new Config { Id = "checkout" }, new Config { Id = "payments" });
        db.SaveChanges();

        // Порядок: пара, версия 1, затем указатель и отметки - без цикла ссылок.
        var envIds = new Dictionary<(string, Env), long>();
        foreach (var (config, env, schema, values, fields) in versions)
        {
            var pair = new ConfigEnv { ConfigId = config, Env = env };
            db.ConfigEnvs.Add(pair);
            db.SaveChanges();
            envIds[(config, env)] = pair.Id;

            db.Versions.Add(new ConfigVersion
            {
                EnvId = pair.Id, Number = 1, SchemaJson = schema, ValuesJson = values,
                PublishedAt = now, PublishedBy = null,
            });
            db.SaveChanges();
            db.CurrentPublications.Add(new CurrentPublication { EnvId = pair.Id, VersionNumber = 1 });
            foreach (var field in fields)
            {
                db.FieldMarks.Add(new FieldMark { EnvId = pair.Id, FieldName = field, LastChangedVersion = 1 });
            }
        }

        var users = new Dictionary<string, User>();
        foreach (var (login, isAdmin) in new[]
                 {
                     ("alice", false), ("bob", false), ("carol", false),
                     ("dave", false), ("erin", false), ("admin", true),
                 })
        {
            users[login] = new User { Login = login, IsAdmin = isAdmin };
            db.Users.Add(users[login]);
        }

        var clients = new Dictionary<string, ServiceClient>();
        foreach (var name in new[] { "checkout-dev-app", "checkout-prod-app", "payments-prod-app" })
        {
            clients[name] = new ServiceClient { Name = name };
            db.ServiceClients.Add(clients[name]);
        }
        db.SaveChanges();

        foreach (var (config, login) in new[]
                 { ("checkout", "alice"), ("checkout", "bob"), ("payments", "dave"), ("payments", "erin") })
        {
            db.Editors.Add(new Editor { ConfigId = config, UserId = users[login].Id });
        }

        foreach (var (config, login) in new[]
                 { ("checkout", "alice"), ("checkout", "carol"), ("payments", "dave") })
        {
            db.ProdApprovers.Add(new ProdApprover { ConfigId = config, UserId = users[login].Id });
        }

        foreach (var (name, config, env) in new[]
                 {
                     ("checkout-dev-app", "checkout", Env.Dev),
                     ("checkout-prod-app", "checkout", Env.Prod),
                     ("payments-prod-app", "payments", Env.Prod),
                 })
        {
            db.ClientAccess.Add(new ClientAccess { EnvId = envIds[(config, env)], ServiceClientId = clients[name].Id });
        }

        var userTokens = new Dictionary<string, string>();
        foreach (var (login, user) in users)
        {
            var token = Tokens.Generate();
            userTokens[login] = token;
            db.Credentials.Add(new Credential { TokenHash = Tokens.Hash(token), UserId = user.Id, IsActive = true });
        }

        var clientTokens = new Dictionary<string, string>();
        foreach (var (name, client) in clients)
        {
            var token = Tokens.Generate();
            clientTokens[name] = token;
            db.Credentials.Add(new Credential { TokenHash = Tokens.Hash(token), ServiceClientId = client.Id, IsActive = true });
        }

        db.SaveChanges();
        var tokens = new SeedTokens(userTokens, clientTokens);
        beforeCommit?.Invoke(tokens);
        transaction.Commit();
        return tokens;
    }

    /// <summary>Схема конфигурации из seed/&lt;конфигурация&gt;.schema.json в компактной записи, как она хранится в базе.</summary>
    public static string LoadSchemaJson(string seedDirectory, string config)
    {
        return LoadJson(Path.Combine(seedDirectory, $"{config}.schema.json"));
    }

    /// <summary>Значения версии 1 из seed/&lt;конфигурация&gt;.&lt;окружение&gt;.values.json в компактной записи.</summary>
    public static string LoadValuesJson(string seedDirectory, string config, string envName)
    {
        return LoadJson(Path.Combine(seedDirectory, $"{config}.{envName}.values.json"));
    }

    /// <summary>
    /// Читает файл начальных данных и возвращает JSON в компактной записи.
    /// Имя файла строится из списков в этом классе, каталог задаёт оператор (CONFIGRELEASE_SEED_DIR).
    /// </summary>
    private static string LoadJson(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Нет файла начальных данных {path}.");
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path), ParseOptions);
            return JsonSerializer.Serialize(document.RootElement);
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException($"Файл начальных данных {path} - некорректный JSON.", e);
        }
    }

    private static List<SeedVersion> PrepareVersions(string seedDirectory)
    {
        var schemas = new Dictionary<string, (string Json, ConfigSchema Schema)>();
        foreach (var config in ConfigIds)
        {
            var json = LoadSchemaJson(seedDirectory, config);
            using var document = JsonDocument.Parse(json);
            var (schema, violation) = SchemaParser.Parse(document.RootElement);
            if (schema is null)
            {
                throw new InvalidOperationException($"Начальная схема {config} отклонена: {violation}.");
            }

            schemas[config] = (json, schema);
        }

        var versions = new List<SeedVersion>();
        foreach (var (config, envName, env) in Pairs)
        {
            var (json, schema) = schemas[config];
            var values = LoadValuesJson(seedDirectory, config, envName);
            using var document = JsonDocument.Parse(values);
            var violation = SnapshotValidator.Validate(schema, document.RootElement);
            if (violation is not null)
            {
                throw new InvalidOperationException($"Начальный снимок {config}/{envName} не проходит схему: {violation}.");
            }

            versions.Add(new SeedVersion(config, env, json, values, schema.Fields.Keys.ToArray()));
        }

        return versions;
    }

    /// <summary>Проверенная начальная версия пары: схема, значения и поля для отметок изменений.</summary>
    private sealed record SeedVersion(string Config, Env Env, string Schema, string Values, string[] Fields);
}
