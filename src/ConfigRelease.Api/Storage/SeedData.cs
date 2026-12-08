using System.Text.Json.Nodes;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Schema;

namespace ConfigRelease.Api.Storage;

/// <summary>
/// Учебные начальные данные. Используются сервером (CONFIGRELEASE_SEED=true) и тестами.
/// Секретов и персональных данных в них нет.
/// </summary>
public static class SeedData
{
    private static readonly ConfigSchema PaymentsSchema = new(
        new Dictionary<string, FieldSchema>
        {
            ["logLevel"] = new(FieldType.String, Required: true, Allowed: ["Debug", "Information", "Warning", "Error"]),
            ["requestTimeoutSeconds"] = new(FieldType.Int, Required: true, Min: 1, Max: 120),
            ["featureEnabled"] = new(FieldType.Bool, Required: true),
            ["minPoolSize"] = new(FieldType.Int, Required: true, Min: 0, Max: 100),
            ["maxPoolSize"] = new(FieldType.Int, Required: true, Min: 1, Max: 100),
            ["bannerText"] = new(FieldType.String, Required: true, Nullable: true, MaxLength: 200),
        },
        [new SchemaRule(["minPoolSize", "maxPoolSize"])]);

    private static readonly ConfigSchema NotificationsSchema = new(
        new Dictionary<string, FieldSchema>
        {
            ["channel"] = new(FieldType.String, Required: true, Allowed: ["email", "sms"]),
            ["retryCount"] = new(FieldType.Int, Required: true, Min: 0, Max: 10),
        },
        []);

    private static readonly JsonObject PaymentsV1 = new()
    {
        ["logLevel"] = "Information",
        ["requestTimeoutSeconds"] = 30,
        ["featureEnabled"] = false,
        ["minPoolSize"] = 5,
        ["maxPoolSize"] = 10,
        ["bannerText"] = null,
    };

    private static readonly JsonObject NotificationsV1 = new()
    {
        ["channel"] = "email",
        ["retryCount"] = 3,
    };

    /// <summary>Заполняет пустую базу. Возвращает токены: логин или имя клиента → токен.</summary>
    public static IReadOnlyDictionary<string, string> Seed(AppDbContext db)
    {
        var now = DateTime.UtcNow;

        db.Configs.AddRange(
            new Config { Id = "payments", SchemaJson = PaymentsSchema.ToJson() },
            new Config { Id = "notifications", SchemaJson = NotificationsSchema.ToJson() });

        var pairs = new Dictionary<string, Pair>();
        foreach (var (configId, values) in new[] { ("payments", PaymentsV1), ("notifications", NotificationsV1) })
        {
            foreach (var env in new[] { Env.Dev, Env.Prod })
            {
                var pair = new Pair { ConfigId = configId, Env = env, CurrentVersion = 1 };
                db.Pairs.Add(pair);
                pairs[$"{configId}-{env.ToString().ToLowerInvariant()}"] = pair;
            }
        }
        db.SaveChanges();

        foreach (var pair in pairs.Values)
        {
            var values = pair.ConfigId == "payments" ? PaymentsV1 : NotificationsV1;
            db.Versions.Add(new ConfigVersion
            {
                PairId = pair.Id, Number = 1, ValuesJson = values.ToJsonString(), CreatedAt = now,
            });
            foreach (var (field, _) in values)
                db.FieldMarks.Add(new FieldMark { PairId = pair.Id, Field = field, LastChangedVersion = 1 });
        }

        var users = new[] { "editor-approver", "editor", "approver", "other-editor", "admin" }
            .ToDictionary(login => login, login => new User { Login = login });
        db.Users.AddRange(users.Values);

        var clients = new[] { "payments-dev", "payments-prod", "notifications-prod" }
            .ToDictionary(name => name, name => new ServiceClient { Name = name });
        db.ServiceClients.AddRange(clients.Values);
        db.SaveChanges();

        db.Editors.AddRange(
            new Editor { UserId = users["editor-approver"].Id, ConfigId = "payments" },
            new Editor { UserId = users["editor"].Id, ConfigId = "payments" },
            new Editor { UserId = users["other-editor"].Id, ConfigId = "notifications" });
        db.ProdApprovers.AddRange(
            new ProdApprover { UserId = users["editor-approver"].Id, ConfigId = "payments" },
            new ProdApprover { UserId = users["approver"].Id, ConfigId = "payments" });
        db.Admins.Add(new Admin { UserId = users["admin"].Id });
        foreach (var (name, client) in clients)
            db.ClientPairs.Add(new ClientPair { ServiceClientId = client.Id, PairId = pairs[name].Id });

        var tokens = new Dictionary<string, string>();
        foreach (var (login, user) in users)
        {
            tokens[login] = Tokens.Generate();
            db.Credentials.Add(new Credential
            {
                TokenHash = Tokens.Hash(tokens[login]), Kind = SenderKind.User, UserId = user.Id, IsActive = true,
            });
        }
        foreach (var (name, client) in clients)
        {
            tokens[name] = Tokens.Generate();
            db.Credentials.Add(new Credential
            {
                TokenHash = Tokens.Hash(tokens[name]), Kind = SenderKind.ServiceClient, ServiceClientId = client.Id, IsActive = true,
            });
        }

        db.SaveChanges();
        return tokens;
    }
}
