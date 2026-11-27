using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NetOps.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialNetOpsSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "agents",
                columns: table => new
                {
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    hostname = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    os_description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    os_platform = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Unknown"),
                    cpu_cores = table.Column<int>(type: "integer", nullable: false),
                    total_memory_bytes = table.Column<long>(type: "bigint", nullable: false),
                    is_monitoring_only = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    first_seen_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agents", x => x.agent_id);
                });

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actor_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    actor_username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    actor_role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    action = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    target_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    target_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Succeeded"),
                    details_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_logs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "agent_log_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    source = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Error"),
                    message = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    source_ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    is_ssh_auth_failure = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ingested_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_log_entries", x => x.id);
                    table.ForeignKey(
                        name: "FK_agent_log_entries_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "agent_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "alert_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    metric_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    @operator = table.Column<string>(name: "operator", type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "GreaterThan"),
                    threshold_value = table.Column<double>(type: "double precision", nullable: false),
                    for_duration_seconds = table.Column<int>(type: "integer", nullable: false, defaultValue: 30),
                    severity = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Warning"),
                    notify_desktop = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    notify_external = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_rules", x => x.id);
                    table.ForeignKey(
                        name: "FK_alert_rules_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "agent_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "alert_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    metric_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    metric_value = table.Column<double>(type: "double precision", nullable: false),
                    threshold_value = table.Column<double>(type: "double precision", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Firing"),
                    severity = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Warning"),
                    summary = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    fired_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_notified_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    acknowledged_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    acknowledged_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    resolved_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_alert_events_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "agent_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_alert_events_alert_rules_rule_id",
                        column: x => x.rule_id,
                        principalTable: "alert_rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "disk_cleanup_proposals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    alert_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "PendingApproval"),
                    disk_free_bytes_before = table.Column<long>(type: "bigint", nullable: false),
                    disk_free_bytes_after = table.Column<long>(type: "bigint", nullable: true),
                    estimated_reclaim_bytes = table.Column<long>(type: "bigint", nullable: false),
                    actual_reclaim_bytes = table.Column<long>(type: "bigint", nullable: true),
                    dry_run_targets_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    proposed_run_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    approved_run_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    approved_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    rejected_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    rejected_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    executed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_disk_cleanup_proposals", x => x.id);
                    table.ForeignKey(
                        name: "FK_disk_cleanup_proposals_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "agent_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_disk_cleanup_proposals_alert_events_alert_event_id",
                        column: x => x.alert_event_id,
                        principalTable: "alert_events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "command_executions",
                columns: table => new
                {
                    command_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    execution_channel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Agent"),
                    command_text = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    normalized_command = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    os_platform = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Unknown"),
                    requested_by_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    requested_by_username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Queued"),
                    exit_code = table.Column<int>(type: "integer", nullable: true),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false, defaultValue: 60),
                    output_text = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                    error_output_text = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                    output_bytes = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    is_output_truncated = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    cleanup_proposal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_command_executions", x => x.command_id);
                    table.ForeignKey(
                        name: "FK_command_executions_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "agent_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_command_executions_disk_cleanup_proposals_cleanup_proposal_~",
                        column: x => x.cleanup_proposal_id,
                        principalTable: "disk_cleanup_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_agent_log_entries_agent_occurred",
                table: "agent_log_entries",
                columns: new[] { "agent_id", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_agent_log_entries_level_occurred",
                table: "agent_log_entries",
                columns: new[] { "level", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_agent_log_entries_ssh_ip_occurred",
                table: "agent_log_entries",
                columns: new[] { "is_ssh_auth_failure", "source_ip", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_agents_last_seen_utc",
                table: "agents",
                column: "last_seen_utc");

            migrationBuilder.CreateIndex(
                name: "ix_agents_os_platform",
                table: "agents",
                column: "os_platform");

            migrationBuilder.CreateIndex(
                name: "ix_alert_events_agent_fired",
                table: "alert_events",
                columns: new[] { "agent_id", "fired_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_events_rule_agent_status",
                table: "alert_events",
                columns: new[] { "rule_id", "agent_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_events_status_fired",
                table: "alert_events",
                columns: new[] { "status", "fired_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_rules_agent_id",
                table: "alert_rules",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_alert_rules_enabled_metric",
                table: "alert_rules",
                columns: new[] { "is_enabled", "metric_type" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_actor_occurred",
                table: "audit_logs",
                columns: new[] { "actor_user_id", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_correlation_id",
                table: "audit_logs",
                column: "correlation_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_occurred_at_utc",
                table: "audit_logs",
                column: "occurred_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_target",
                table: "audit_logs",
                columns: new[] { "target_type", "target_id" });

            migrationBuilder.CreateIndex(
                name: "ix_command_executions_agent_created",
                table: "command_executions",
                columns: new[] { "agent_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_command_executions_cleanup_proposal_id",
                table: "command_executions",
                column: "cleanup_proposal_id");

            migrationBuilder.CreateIndex(
                name: "ix_command_executions_os_normalized",
                table: "command_executions",
                columns: new[] { "os_platform", "normalized_command" });

            migrationBuilder.CreateIndex(
                name: "ix_command_executions_status",
                table: "command_executions",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_command_executions_user_created",
                table: "command_executions",
                columns: new[] { "requested_by_user_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_disk_cleanup_proposals_agent_created",
                table: "disk_cleanup_proposals",
                columns: new[] { "agent_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_disk_cleanup_proposals_alert_event_id",
                table: "disk_cleanup_proposals",
                column: "alert_event_id");

            migrationBuilder.CreateIndex(
                name: "ix_disk_cleanup_proposals_status_scheduled",
                table: "disk_cleanup_proposals",
                columns: new[] { "status", "approved_run_at_utc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agent_log_entries");

            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "command_executions");

            migrationBuilder.DropTable(
                name: "disk_cleanup_proposals");

            migrationBuilder.DropTable(
                name: "alert_events");

            migrationBuilder.DropTable(
                name: "alert_rules");

            migrationBuilder.DropTable(
                name: "agents");
        }
    }
}
