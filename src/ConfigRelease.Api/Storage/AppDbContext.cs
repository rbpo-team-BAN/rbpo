using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ConfigRelease.Api.Storage;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<ServiceClient> ServiceClients => Set<ServiceClient>();
    public DbSet<Credential> Credentials => Set<Credential>();
    public DbSet<Config> Configs => Set<Config>();
    public DbSet<Pair> Pairs => Set<Pair>();
    public DbSet<ConfigVersion> Versions => Set<ConfigVersion>();
    public DbSet<FieldMark> FieldMarks => Set<FieldMark>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<HistoryEntry> History => Set<HistoryEntry>();
    public DbSet<Editor> Editors => Set<Editor>();
    public DbSet<ProdApprover> ProdApprovers => Set<ProdApprover>();
    public DbSet<Admin> Admins => Set<Admin>();
    public DbSet<ClientPair> ClientPairs => Set<ClientPair>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<SenderKind>().HaveConversion<string>();
        builder.Properties<Env>().HaveConversion<string>();
        builder.Properties<ProposalStatus>().HaveConversion<string>();
        // SQLite теряет пометку UTC. Время в базе всегда UTC, поэтому при чтении пометка ставится заново.
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasIndex(x => x.Login).IsUnique();
        });

        b.Entity<ServiceClient>(e =>
        {
            e.ToTable("service_clients");
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Credential>(e =>
        {
            e.ToTable("credentials");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<ServiceClient>().WithMany().HasForeignKey(x => x.ServiceClientId);
        });

        b.Entity<Config>().ToTable("configs");

        b.Entity<Pair>(e =>
        {
            e.ToTable("pairs");
            e.HasIndex(x => new { x.ConfigId, x.Env }).IsUnique();
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId);
        });

        b.Entity<ConfigVersion>(e =>
        {
            e.ToTable("versions");
            e.HasIndex(x => new { x.PairId, x.Number }).IsUnique();
            e.HasOne<Pair>().WithMany().HasForeignKey(x => x.PairId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy);
        });

        b.Entity<FieldMark>(e =>
        {
            e.ToTable("field_marks");
            e.HasKey(x => new { x.PairId, x.Field });
            e.HasOne<Pair>().WithMany().HasForeignKey(x => x.PairId);
        });

        b.Entity<Proposal>(e =>
        {
            e.ToTable("proposals");
            e.HasOne<Pair>().WithMany().HasForeignKey(x => x.PairId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedBy);
        });

        b.Entity<HistoryEntry>(e =>
        {
            e.ToTable("history");
            e.HasOne<Pair>().WithMany().HasForeignKey(x => x.PairId);
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId);
        });

        // Имена таблиц назначений взяты из D-04.
        b.Entity<Editor>(e =>
        {
            e.ToTable("editors");
            e.HasKey(x => new { x.UserId, x.ConfigId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId);
        });

        b.Entity<ProdApprover>(e =>
        {
            e.ToTable("prod_approvers");
            e.HasKey(x => new { x.UserId, x.ConfigId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId);
        });

        b.Entity<Admin>(e =>
        {
            e.ToTable("admins");
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<ClientPair>(e =>
        {
            e.ToTable("client_pairs");
            e.HasKey(x => new { x.ServiceClientId, x.PairId });
            e.HasOne<ServiceClient>().WithMany().HasForeignKey(x => x.ServiceClientId);
            e.HasOne<Pair>().WithMany().HasForeignKey(x => x.PairId);
        });
    }
}

public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.ToUniversalTime(),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
