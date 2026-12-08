using ConfigRelease.Api.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConfigRelease.Tests;

public class DatabaseTests
{
    [Fact]
    public void Startup_creates_database_file_in_missing_directory()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"configrelease-{Guid.NewGuid():N}", "data");
        using (var factory = new ConfigReleaseFactory(Path.Combine(dir, "test.db")))
        {
            factory.CreateClient();
            Assert.True(File.Exists(factory.DbPath));
        }
        Directory.Delete(Path.GetDirectoryName(dir)!, recursive: true);
    }

    [Fact]
    public void Version_number_is_unique_per_pair()
    {
        using var factory = new ConfigReleaseFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (dev, prod) = AddConfigWithPairs(db);

        db.Versions.Add(NewVersion(dev.Id, 1));
        db.Versions.Add(NewVersion(prod.Id, 1));
        db.SaveChanges();

        db.Versions.Add(NewVersion(dev.Id, 1));
        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    [Fact]
    public void Pair_is_unique_per_config_and_env()
    {
        using var factory = new ConfigReleaseFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        AddConfigWithPairs(db);

        db.Pairs.Add(new Pair { ConfigId = "payments", Env = Env.Prod, CurrentVersion = 1 });
        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    [Fact]
    public void Token_hash_is_unique()
    {
        using var factory = new ConfigReleaseFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var a = new User { Login = "a" };
        var b = new User { Login = "b" };
        db.Users.AddRange(a, b);
        db.SaveChanges();
        var hash = new byte[32];
        hash[0] = 7;

        db.Credentials.Add(new Credential { TokenHash = hash, Kind = SenderKind.User, UserId = a.Id, IsActive = true });
        db.SaveChanges();
        db.Credentials.Add(new Credential { TokenHash = (byte[])hash.Clone(), Kind = SenderKind.User, UserId = b.Id, IsActive = true });
        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    private static (Pair Dev, Pair Prod) AddConfigWithPairs(AppDbContext db)
    {
        db.Configs.Add(new Config { Id = "payments", SchemaJson = "{}" });
        var dev = new Pair { ConfigId = "payments", Env = Env.Dev, CurrentVersion = 1 };
        var prod = new Pair { ConfigId = "payments", Env = Env.Prod, CurrentVersion = 1 };
        db.Pairs.AddRange(dev, prod);
        db.SaveChanges();
        return (dev, prod);
    }

    private static ConfigVersion NewVersion(int pairId, int number) =>
        new() { PairId = pairId, Number = number, ValuesJson = "{}", CreatedAt = DateTime.UtcNow };
}
