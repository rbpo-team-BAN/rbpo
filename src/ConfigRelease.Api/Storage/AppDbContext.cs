using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ConfigRelease.Api.Storage;

/// <summary>
/// Схема базы. Связи заданы составными внешними ключами:
/// ссылка на версию, публикацию или предложение всегда включает ID пары,
/// поэтому база сама не даст связать объект с версией чужой пары.
/// Удаление по связям запрещено (Restrict): история и снимки не стираются (SR-05, SR-10).
/// Навигационных свойств у сущностей нет: запросы явно соединяют таблицы,
/// поэтому видно, какие данные читает каждая проверка прав.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Config> Configs => Set<Config>();
    public DbSet<ConfigEnv> ConfigEnvs => Set<ConfigEnv>();
    public DbSet<ConfigVersion> Versions => Set<ConfigVersion>();
    public DbSet<CurrentPublication> CurrentPublications => Set<CurrentPublication>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<FieldMark> FieldMarks => Set<FieldMark>();
    public DbSet<HistoryEntry> History => Set<HistoryEntry>();
    public DbSet<User> Users => Set<User>();
    public DbSet<ServiceClient> ServiceClients => Set<ServiceClient>();
    public DbSet<Credential> Credentials => Set<Credential>();
    public DbSet<Editor> Editors => Set<Editor>();
    public DbSet<ProdApprover> ProdApprovers => Set<ProdApprover>();
    public DbSet<ClientAccess> ClientAccess => Set<ClientAccess>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Даты хранятся в TEXT в UTC; при чтении SQLite не помнит Kind, поэтому задаём его явно.
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        var envConverter = new ValueConverter<Env, string>(
            v => v == Env.Prod ? "prod" : "dev",
            v => v == "prod" ? Env.Prod : Env.Dev);
        var statusConverter = new ValueConverter<ProposalStatus, string>(
            v => v == ProposalStatus.Applied ? "applied" : v == ProposalStatus.Rejected ? "rejected" : "in_review",
            v => v == "applied" ? ProposalStatus.Applied : v == "rejected" ? ProposalStatus.Rejected : ProposalStatus.InReview);

        b.Entity<Config>(e =>
        {
            e.ToTable("configs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
        });

        b.Entity<ConfigEnv>(e =>
        {
            e.ToTable("config_envs", t => t.HasCheckConstraint("ck_config_envs_env", "env IN ('dev', 'prod')"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ConfigId).HasColumnName("config_id");
            e.Property(x => x.Env).HasColumnName("env").HasConversion(envConverter);
            e.HasIndex(x => new { x.ConfigId, x.Env }).IsUnique();
            // Нужен для составной ссылки из history на пару своей конфигурации.
            e.HasAlternateKey(x => new { x.ConfigId, x.Id });
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ConfigVersion>(e =>
        {
            e.ToTable("config_versions", t => t.HasCheckConstraint("ck_config_versions_number", "number >= 1"));
            e.HasKey(x => new { x.EnvId, x.Number });
            e.Property(x => x.EnvId).HasColumnName("env_id");
            e.Property(x => x.Number).HasColumnName("number");
            e.Property(x => x.SchemaJson).HasColumnName("schema_json");
            e.Property(x => x.ValuesJson).HasColumnName("values_json");
            e.Property(x => x.PublishedAt).HasColumnName("published_at");
            e.Property(x => x.PublishedBy).HasColumnName("published_by");
            e.HasOne<ConfigEnv>().WithMany().HasForeignKey(x => x.EnvId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.PublishedBy).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CurrentPublication>(e =>
        {
            e.ToTable("current_publications");
            e.HasKey(x => x.EnvId);
            e.Property(x => x.EnvId).HasColumnName("env_id");
            e.Property(x => x.VersionNumber).HasColumnName("version_number");
            e.HasOne<ConfigEnv>().WithOne().HasForeignKey<CurrentPublication>(x => x.EnvId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ConfigVersion>().WithMany()
                .HasForeignKey(x => new { x.EnvId, x.VersionNumber })
                .HasPrincipalKey(x => new { x.EnvId, x.Number })
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Proposal>(e =>
        {
            e.ToTable("proposals", t =>
            {
                t.HasCheckConstraint("ck_proposals_status", "status IN ('in_review', 'applied', 'rejected')");
                t.HasCheckConstraint("ck_proposals_reason_code",
                    $"reason_code IS NULL OR reason_code IN ({string.Join(", ", ReasonCodes.All.Select(c => $"'{c}'"))})");
                // Номер публикации есть только у применённого предложения.
                t.HasCheckConstraint("ck_proposals_applied_version",
                    "(status = 'applied') = (applied_version IS NOT NULL)");
                // Время решения есть ровно у завершённых предложений.
                t.HasCheckConstraint("ck_proposals_decided", "(status = 'in_review') = (decided_at IS NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.EnvId).HasColumnName("env_id");
            e.Property(x => x.AuthorId).HasColumnName("author_id");
            e.Property(x => x.BaseVersion).HasColumnName("base_version");
            e.Property(x => x.ChangesJson).HasColumnName("changes_json");
            e.Property(x => x.Status).HasColumnName("status").HasConversion(statusConverter);
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.DecidedAt).HasColumnName("decided_at");
            e.Property(x => x.DecidedBy).HasColumnName("decided_by");
            e.Property(x => x.ReasonCode).HasColumnName("reason_code");
            e.Property(x => x.ReasonText).HasColumnName("reason_text");
            e.Property(x => x.AppliedVersion).HasColumnName("applied_version");
            e.HasIndex(x => new { x.EnvId, x.Status });
            // Нужен для составной ссылки из history: предложение той же пары, что и событие.
            e.HasAlternateKey(x => new { x.EnvId, x.Id });
            e.HasOne<ConfigEnv>().WithMany().HasForeignKey(x => x.EnvId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ConfigVersion>().WithMany()
                .HasForeignKey(x => new { x.EnvId, x.BaseVersion })
                .HasPrincipalKey(x => new { x.EnvId, x.Number })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ConfigVersion>().WithMany()
                .HasForeignKey(x => new { x.EnvId, x.AppliedVersion })
                .HasPrincipalKey(x => new { x.EnvId, x.Number })
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<FieldMark>(e =>
        {
            e.ToTable("field_marks");
            e.HasKey(x => new { x.EnvId, x.FieldName });
            e.Property(x => x.EnvId).HasColumnName("env_id");
            e.Property(x => x.FieldName).HasColumnName("field_name");
            e.Property(x => x.LastChangedVersion).HasColumnName("last_changed_version");
            e.HasOne<ConfigVersion>().WithMany()
                .HasForeignKey(x => new { x.EnvId, x.LastChangedVersion })
                .HasPrincipalKey(x => new { x.EnvId, x.Number })
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<HistoryEntry>(e =>
        {
            e.ToTable("history", t =>
            {
                t.HasCheckConstraint("ck_history_event_type",
                    $"event_type IN ({string.Join(", ", EventTypes.All.Select(c => $"'{c}'"))})");
                // Событие предложения всегда относится к паре.
                t.HasCheckConstraint("ck_history_proposal_env", "proposal_id IS NULL OR env_id IS NOT NULL");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ConfigId).HasColumnName("config_id");
            e.Property(x => x.EnvId).HasColumnName("env_id");
            e.Property(x => x.ProposalId).HasColumnName("proposal_id");
            e.Property(x => x.ActorId).HasColumnName("actor_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.EventType).HasColumnName("event_type");
            e.Property(x => x.DetailsJson).HasColumnName("details_json");
            e.HasIndex(x => new { x.EnvId, x.Id });
            e.HasIndex(x => new { x.EventType, x.Id });
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ConfigEnv>().WithMany()
                .HasForeignKey(x => new { x.ConfigId, x.EnvId })
                .HasPrincipalKey(x => new { x.ConfigId, x.Id })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Proposal>().WithMany()
                .HasForeignKey(x => new { x.EnvId, x.ProposalId })
                .HasPrincipalKey(x => new { x.EnvId, x.Id })
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Login).HasColumnName("login");
            e.Property(x => x.IsAdmin).HasColumnName("is_admin").HasDefaultValue(false);
            e.HasIndex(x => x.Login).IsUnique();
        });

        b.Entity<ServiceClient>(e =>
        {
            e.ToTable("service_clients");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name");
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Credential>(e =>
        {
            e.ToTable("credentials", t =>
            {
                t.HasCheckConstraint("ck_credentials_one_owner",
                    "(user_id IS NULL) <> (service_client_id IS NULL)");
                t.HasCheckConstraint("ck_credentials_hash_length", "length(token_hash) = 32");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.TokenHash).HasColumnName("token_hash");
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.Property(x => x.ServiceClientId).HasColumnName("service_client_id");
            e.Property(x => x.IsActive).HasColumnName("is_active");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ServiceClient>().WithMany().HasForeignKey(x => x.ServiceClientId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Editor>(e =>
        {
            e.ToTable("editors");
            e.HasKey(x => new { x.ConfigId, x.UserId });
            e.Property(x => x.ConfigId).HasColumnName("config_id");
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ProdApprover>(e =>
        {
            e.ToTable("prod_approvers");
            e.HasKey(x => new { x.ConfigId, x.UserId });
            e.Property(x => x.ConfigId).HasColumnName("config_id");
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.HasOne<Config>().WithMany().HasForeignKey(x => x.ConfigId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ClientAccess>(e =>
        {
            e.ToTable("client_access");
            e.HasKey(x => new { x.EnvId, x.ServiceClientId });
            e.Property(x => x.EnvId).HasColumnName("env_id");
            e.Property(x => x.ServiceClientId).HasColumnName("service_client_id");
            e.HasOne<ConfigEnv>().WithMany().HasForeignKey(x => x.EnvId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ServiceClient>().WithMany().HasForeignKey(x => x.ServiceClientId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
