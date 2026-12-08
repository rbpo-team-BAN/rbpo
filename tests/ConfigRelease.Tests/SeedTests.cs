using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ConfigRelease.Api.Auth;
using ConfigRelease.Api.Storage;
using Microsoft.Data.Sqlite;

namespace ConfigRelease.Tests;

public class SeedTests
{
    [Fact]
    public void Generate_returns_43_char_base64url()
    {
        var token = Tokens.Generate();

        Assert.Equal(43, token.Length);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.NotEqual(token, Tokens.Generate());
    }

    [Fact]
    public void Hash_is_sha256_of_utf8()
    {
        Assert.Equal(SHA256.HashData("abc"u8), Tokens.Hash("abc"));
        Assert.Equal(32, Tokens.Hash("abc").Length);
    }

    [Fact]
    public async Task Seed_creates_assignments()
    {
        using var factory = new ConfigReleaseFactory();
        await factory.SeedAsync();

        var (editors, approvers, admins) = factory.WithDb(db =>
        {
            var logins = db.Users.ToDictionary(u => u.Id, u => u.Login);
            return (
                db.Editors.AsEnumerable().Select(e => (logins[e.UserId], e.ConfigId)).OrderBy(x => x).ToList(),
                db.ProdApprovers.AsEnumerable().Select(e => (logins[e.UserId], e.ConfigId)).OrderBy(x => x).ToList(),
                db.Admins.AsEnumerable().Select(a => logins[a.UserId]).ToList());
        });

        Assert.Equal(
            [("editor", "payments"), ("editor-approver", "payments"), ("other-editor", "notifications")],
            editors);
        Assert.Equal([("approver", "payments"), ("editor-approver", "payments")], approvers);
        Assert.Equal(["admin"], admins);
    }

    [Fact]
    public async Task Seed_creates_versions_and_marks()
    {
        using var factory = new ConfigReleaseFactory();
        await factory.SeedAsync();

        factory.WithDb(db =>
        {
            var pairs = db.Pairs.ToList();
            Assert.Equal(4, pairs.Count);
            foreach (var pair in pairs)
            {
                Assert.Equal(1, pair.CurrentVersion);
                Assert.Equal([1], db.Versions.Where(v => v.PairId == pair.Id).Select(v => v.Number).ToList());
            }

            var paymentsProd = pairs.Single(p => p.ConfigId == "payments" && p.Env == Env.Prod);
            var values = JsonNode.Parse(db.Versions.Single(v => v.PairId == paymentsProd.Id).ValuesJson);
            var expected = JsonNode.Parse("""
                {"logLevel":"Information","requestTimeoutSeconds":30,"featureEnabled":false,"minPoolSize":5,"maxPoolSize":10,"bannerText":null}
                """);
            Assert.True(JsonNode.DeepEquals(expected, values));

            var marks = db.FieldMarks.Where(m => m.PairId == paymentsProd.Id).ToList();
            Assert.Equal(6, marks.Count);
            Assert.All(marks, m => Assert.Equal(1, m.LastChangedVersion));
            return 0;
        });
    }

    [Fact]
    public async Task Seed_returns_token_per_principal()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();

        Assert.Equal(
            ["admin", "approver", "editor", "editor-approver", "notifications-prod", "other-editor", "payments-dev", "payments-prod"],
            tokens.Keys.Order().ToList());
        Assert.Equal(8, factory.WithDb(db => db.Credentials.Count(c => c.IsActive)));
    }

    [Fact]
    public async Task Database_file_has_hashes_not_tokens()
    {
        using var factory = new ConfigReleaseFactory();
        var tokens = await factory.SeedAsync();
        SqliteConnection.ClearAllPools();

        var file = File.ReadAllBytes(factory.DbPath);
        foreach (var token in tokens.Values)
        {
            Assert.False(Contains(file, Encoding.UTF8.GetBytes(token)), "token found in database file");
            Assert.True(Contains(file, Tokens.Hash(token)), "token hash not found in database file");
        }
    }

    [Fact]
    public void Server_seeds_and_writes_token_file_when_enabled()
    {
        var tokensFile = TempTokensFile();
        using var factory = new ConfigReleaseFactory(settings: SeedSettings(tokensFile));
        factory.CreateClient();

        var tokens = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(tokensFile))!;
        Assert.Equal(8, tokens.Count);
        Assert.Equal(5, factory.WithDb(db => db.Users.Count()));
        Directory.Delete(Path.GetDirectoryName(tokensFile)!, recursive: true);
    }

    [Fact]
    public void Server_does_not_reseed_existing_database()
    {
        var tokensFile = TempTokensFile();
        using var first = new ConfigReleaseFactory(settings: SeedSettings(tokensFile));
        first.CreateClient();
        var before = File.ReadAllText(tokensFile);

        using var second = new ConfigReleaseFactory(first.DbPath, SeedSettings(tokensFile));
        second.CreateClient();

        Assert.Equal(5, second.WithDb(db => db.Users.Count()));
        Assert.Equal(before, File.ReadAllText(tokensFile));
        Directory.Delete(Path.GetDirectoryName(tokensFile)!, recursive: true);
    }

    [Fact]
    public void Server_without_flag_does_not_seed()
    {
        using var factory = new ConfigReleaseFactory();
        factory.CreateClient();

        Assert.Equal(0, factory.WithDb(db => db.Users.Count()));
    }

    private static string TempTokensFile() =>
        Path.Combine(Path.GetTempPath(), $"configrelease-{Guid.NewGuid():N}", "seed-tokens.json");

    private static Dictionary<string, string> SeedSettings(string tokensFile) => new()
    {
        ["CONFIGRELEASE_SEED"] = "true",
        ["Seed:TokensFile"] = tokensFile,
    };

    private static bool Contains(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;
}
