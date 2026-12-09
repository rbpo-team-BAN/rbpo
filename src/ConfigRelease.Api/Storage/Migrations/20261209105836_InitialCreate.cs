using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConfigRelease.Api.Storage.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "configs",
                columns: table => new
                {
                    id = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_configs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "service_clients",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_clients", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    login = table.Column<string>(type: "TEXT", nullable: false),
                    is_admin = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "config_envs",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    config_id = table.Column<string>(type: "TEXT", nullable: false),
                    env = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_config_envs", x => x.id);
                    table.UniqueConstraint("AK_config_envs_config_id_id", x => new { x.config_id, x.id });
                    table.CheckConstraint("ck_config_envs_env", "env IN ('dev', 'prod')");
                    table.ForeignKey(
                        name: "FK_config_envs_configs_config_id",
                        column: x => x.config_id,
                        principalTable: "configs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "credentials",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    token_hash = table.Column<byte[]>(type: "BLOB", nullable: false),
                    user_id = table.Column<long>(type: "INTEGER", nullable: true),
                    service_client_id = table.Column<long>(type: "INTEGER", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credentials", x => x.id);
                    table.CheckConstraint("ck_credentials_hash_length", "length(token_hash) = 32");
                    table.CheckConstraint("ck_credentials_one_owner", "(user_id IS NULL) <> (service_client_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_credentials_service_clients_service_client_id",
                        column: x => x.service_client_id,
                        principalTable: "service_clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_credentials_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "editors",
                columns: table => new
                {
                    config_id = table.Column<string>(type: "TEXT", nullable: false),
                    user_id = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_editors", x => new { x.config_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_editors_configs_config_id",
                        column: x => x.config_id,
                        principalTable: "configs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_editors_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "prod_approvers",
                columns: table => new
                {
                    config_id = table.Column<string>(type: "TEXT", nullable: false),
                    user_id = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_prod_approvers", x => new { x.config_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_prod_approvers_configs_config_id",
                        column: x => x.config_id,
                        principalTable: "configs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_prod_approvers_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "client_access",
                columns: table => new
                {
                    env_id = table.Column<long>(type: "INTEGER", nullable: false),
                    service_client_id = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_client_access", x => new { x.env_id, x.service_client_id });
                    table.ForeignKey(
                        name: "FK_client_access_config_envs_env_id",
                        column: x => x.env_id,
                        principalTable: "config_envs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_client_access_service_clients_service_client_id",
                        column: x => x.service_client_id,
                        principalTable: "service_clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "config_versions",
                columns: table => new
                {
                    env_id = table.Column<long>(type: "INTEGER", nullable: false),
                    number = table.Column<int>(type: "INTEGER", nullable: false),
                    schema_json = table.Column<string>(type: "TEXT", nullable: false),
                    values_json = table.Column<string>(type: "TEXT", nullable: false),
                    published_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    published_by = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_config_versions", x => new { x.env_id, x.number });
                    table.CheckConstraint("ck_config_versions_number", "number >= 1");
                    table.ForeignKey(
                        name: "FK_config_versions_config_envs_env_id",
                        column: x => x.env_id,
                        principalTable: "config_envs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_config_versions_users_published_by",
                        column: x => x.published_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "current_publications",
                columns: table => new
                {
                    env_id = table.Column<long>(type: "INTEGER", nullable: false),
                    version_number = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_current_publications", x => x.env_id);
                    table.ForeignKey(
                        name: "FK_current_publications_config_envs_env_id",
                        column: x => x.env_id,
                        principalTable: "config_envs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_current_publications_config_versions_env_id_version_number",
                        columns: x => new { x.env_id, x.version_number },
                        principalTable: "config_versions",
                        principalColumns: new[] { "env_id", "number" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "field_marks",
                columns: table => new
                {
                    env_id = table.Column<long>(type: "INTEGER", nullable: false),
                    field_name = table.Column<string>(type: "TEXT", nullable: false),
                    last_changed_version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_field_marks", x => new { x.env_id, x.field_name });
                    table.ForeignKey(
                        name: "FK_field_marks_config_versions_env_id_last_changed_version",
                        columns: x => new { x.env_id, x.last_changed_version },
                        principalTable: "config_versions",
                        principalColumns: new[] { "env_id", "number" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "proposals",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    env_id = table.Column<long>(type: "INTEGER", nullable: false),
                    author_id = table.Column<long>(type: "INTEGER", nullable: false),
                    base_version = table.Column<int>(type: "INTEGER", nullable: false),
                    changes_json = table.Column<string>(type: "TEXT", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    decided_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    decided_by = table.Column<long>(type: "INTEGER", nullable: true),
                    reason_code = table.Column<string>(type: "TEXT", nullable: true),
                    reason_text = table.Column<string>(type: "TEXT", nullable: true),
                    applied_version = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_proposals", x => x.id);
                    table.UniqueConstraint("AK_proposals_env_id_id", x => new { x.env_id, x.id });
                    table.CheckConstraint("ck_proposals_applied_version", "(status = 'applied') = (applied_version IS NOT NULL)");
                    table.CheckConstraint("ck_proposals_decided", "(status = 'in_review') = (decided_at IS NULL)");
                    table.CheckConstraint("ck_proposals_reason_code", "reason_code IS NULL OR reason_code IN ('manual_rejection', 'withdrawn', 'field_conflict', 'schema_invalid')");
                    table.CheckConstraint("ck_proposals_status", "status IN ('in_review', 'applied', 'rejected')");
                    table.ForeignKey(
                        name: "FK_proposals_config_envs_env_id",
                        column: x => x.env_id,
                        principalTable: "config_envs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_proposals_config_versions_env_id_applied_version",
                        columns: x => new { x.env_id, x.applied_version },
                        principalTable: "config_versions",
                        principalColumns: new[] { "env_id", "number" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_proposals_config_versions_env_id_base_version",
                        columns: x => new { x.env_id, x.base_version },
                        principalTable: "config_versions",
                        principalColumns: new[] { "env_id", "number" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_proposals_users_author_id",
                        column: x => x.author_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_proposals_users_decided_by",
                        column: x => x.decided_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "history",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    config_id = table.Column<string>(type: "TEXT", nullable: false),
                    env_id = table.Column<long>(type: "INTEGER", nullable: true),
                    proposal_id = table.Column<long>(type: "INTEGER", nullable: true),
                    actor_id = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    event_type = table.Column<string>(type: "TEXT", nullable: false),
                    details_json = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_history", x => x.id);
                    table.CheckConstraint("ck_history_event_type", "event_type IN ('proposal_submitted', 'proposal_applied', 'proposal_rejected', 'proposal_withdrawn', 'proposal_conflict', 'proposal_schema_invalid', 'approver_added', 'approver_removed')");
                    table.CheckConstraint("ck_history_proposal_env", "proposal_id IS NULL OR env_id IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_history_config_envs_config_id_env_id",
                        columns: x => new { x.config_id, x.env_id },
                        principalTable: "config_envs",
                        principalColumns: new[] { "config_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_history_configs_config_id",
                        column: x => x.config_id,
                        principalTable: "configs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_history_proposals_env_id_proposal_id",
                        columns: x => new { x.env_id, x.proposal_id },
                        principalTable: "proposals",
                        principalColumns: new[] { "env_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_history_users_actor_id",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_client_access_service_client_id",
                table: "client_access",
                column: "service_client_id");

            migrationBuilder.CreateIndex(
                name: "IX_config_envs_config_id_env",
                table: "config_envs",
                columns: new[] { "config_id", "env" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_config_versions_published_by",
                table: "config_versions",
                column: "published_by");

            migrationBuilder.CreateIndex(
                name: "IX_credentials_service_client_id",
                table: "credentials",
                column: "service_client_id");

            migrationBuilder.CreateIndex(
                name: "IX_credentials_token_hash",
                table: "credentials",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_credentials_user_id",
                table: "credentials",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_current_publications_env_id_version_number",
                table: "current_publications",
                columns: new[] { "env_id", "version_number" });

            migrationBuilder.CreateIndex(
                name: "IX_editors_user_id",
                table: "editors",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_field_marks_env_id_last_changed_version",
                table: "field_marks",
                columns: new[] { "env_id", "last_changed_version" });

            migrationBuilder.CreateIndex(
                name: "IX_history_actor_id",
                table: "history",
                column: "actor_id");

            migrationBuilder.CreateIndex(
                name: "IX_history_config_id_env_id",
                table: "history",
                columns: new[] { "config_id", "env_id" });

            migrationBuilder.CreateIndex(
                name: "IX_history_env_id_id",
                table: "history",
                columns: new[] { "env_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_history_env_id_proposal_id",
                table: "history",
                columns: new[] { "env_id", "proposal_id" });

            migrationBuilder.CreateIndex(
                name: "IX_history_event_type_id",
                table: "history",
                columns: new[] { "event_type", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_prod_approvers_user_id",
                table: "prod_approvers",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_proposals_author_id",
                table: "proposals",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_proposals_decided_by",
                table: "proposals",
                column: "decided_by");

            migrationBuilder.CreateIndex(
                name: "IX_proposals_env_id_applied_version",
                table: "proposals",
                columns: new[] { "env_id", "applied_version" });

            migrationBuilder.CreateIndex(
                name: "IX_proposals_env_id_base_version",
                table: "proposals",
                columns: new[] { "env_id", "base_version" });

            migrationBuilder.CreateIndex(
                name: "IX_proposals_env_id_status",
                table: "proposals",
                columns: new[] { "env_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_service_clients_name",
                table: "service_clients",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_login",
                table: "users",
                column: "login",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "client_access");

            migrationBuilder.DropTable(
                name: "credentials");

            migrationBuilder.DropTable(
                name: "current_publications");

            migrationBuilder.DropTable(
                name: "editors");

            migrationBuilder.DropTable(
                name: "field_marks");

            migrationBuilder.DropTable(
                name: "history");

            migrationBuilder.DropTable(
                name: "prod_approvers");

            migrationBuilder.DropTable(
                name: "service_clients");

            migrationBuilder.DropTable(
                name: "proposals");

            migrationBuilder.DropTable(
                name: "config_versions");

            migrationBuilder.DropTable(
                name: "config_envs");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "configs");
        }
    }
}
