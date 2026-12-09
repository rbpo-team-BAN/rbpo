using ConfigRelease.Api.Auth;

namespace ConfigRelease.Api.Storage;

/// <summary>Выданные учебные токены. Возвращаются один раз и в базе не хранятся (D-01).</summary>
public sealed record SeedTokens(
    IReadOnlyDictionary<string, string> Users,
    IReadOnlyDictionary<string, string> ServiceClients);

/// <summary>
/// Учебные данные: две конфигурации в обоих окружениях и пользователи с разными правами
/// (паспорт, раздел 9). Схема конфигурации одинакова для dev и prod.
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
    public const string kCheckoutSchema = """
        {"fields":{"logLevel":{"type":"string","required":true,"allowed":["Debug","Information","Warning","Error"]},"requestTimeoutSeconds":{"type":"int","required":true,"min":1,"max":120},"retryCount":{"type":"int","required":true,"min":0,"max":10},"newCheckoutEnabled":{"type":"bool","required":true},"bannerText":{"type":"string","required":false,"nullable":true,"minLength":1,"maxLength":200}},"rules":[]}
        """;

    public const string kPaymentsSchema = """
        {"fields":{"minPoolSize":{"type":"int","required":true,"min":0},"maxPoolSize":{"type":"int","required":true,"min":1},"connectTimeoutMs":{"type":"int","required":false,"min":100,"max":60000},"feePercent":{"type":"number","required":true,"min":0,"max":100}},"rules":[{"lessOrEqual":["minPoolSize","maxPoolSize"]}]}
        """;

    private static readonly (string Config, Env Env, string Schema, string Values, string[] Fields)[] Pairs =
    [
        ("checkout", Env.Dev, kCheckoutSchema,
            """{"logLevel":"Debug","requestTimeoutSeconds":30,"retryCount":3,"newCheckoutEnabled":true,"bannerText":null}""",
            ["logLevel", "requestTimeoutSeconds", "retryCount", "newCheckoutEnabled", "bannerText"]),
        ("checkout", Env.Prod, kCheckoutSchema,
            """{"logLevel":"Information","requestTimeoutSeconds":30,"retryCount":3,"newCheckoutEnabled":false,"bannerText":null}""",
            ["logLevel", "requestTimeoutSeconds", "retryCount", "newCheckoutEnabled", "bannerText"]),
        ("payments", Env.Dev, kPaymentsSchema,
            """{"minPoolSize":2,"maxPoolSize":10,"connectTimeoutMs":500,"feePercent":1.5}""",
            ["minPoolSize", "maxPoolSize", "connectTimeoutMs", "feePercent"]),
        ("payments", Env.Prod, kPaymentsSchema,
            """{"minPoolSize":5,"maxPoolSize":10,"feePercent":1.25}""",
            ["minPoolSize", "maxPoolSize", "connectTimeoutMs", "feePercent"]),
    ];

    /// <summary>Заполняет пустую базу. Возвращает токены, которые больше нигде не сохраняются.</summary>
    public static SeedTokens Seed(AppDbContext db, TimeProvider time)
    {
        if (db.Users.Any())
        {
            throw new InvalidOperationException("Начальные данные записываются только в пустую базу.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        using var transaction = db.Database.BeginTransaction();

        db.Configs.AddRange(new Config { Id = "checkout" }, new Config { Id = "payments" });
        db.SaveChanges();

        // Порядок: пара, версия 1, затем указатель и отметки - без цикла ссылок.
        var envIds = new Dictionary<(string, Env), long>();
        foreach (var (config, env, schema, values, fields) in Pairs)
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
        transaction.Commit();
        return new SeedTokens(userTokens, clientTokens);
    }
}
