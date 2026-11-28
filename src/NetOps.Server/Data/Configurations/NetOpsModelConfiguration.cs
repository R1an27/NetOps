using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NetOps.Server.Data.Entities;

namespace NetOps.Server.Data.Configurations;

internal static class NetOpsModelConfiguration
{
    public static void ConfigureAll(ModelBuilder modelBuilder, bool isNpgsql)
    {
        ConfigureAgent(modelBuilder.Entity<AgentEntity>());
        ConfigureCommandExecution(modelBuilder.Entity<CommandExecutionEntity>());
        ConfigureAlertRule(modelBuilder.Entity<AlertRuleEntity>());
        ConfigureAlertEvent(modelBuilder.Entity<AlertEventEntity>());
        ConfigureDiskCleanupProposal(modelBuilder.Entity<DiskCleanupProposalEntity>(), isNpgsql);
        ConfigureAuditLog(modelBuilder.Entity<AuditLogEntity>(), isNpgsql);
        ConfigureAgentLogEntry(modelBuilder.Entity<AgentLogEntryEntity>(), isNpgsql);
    }

    private static void ConfigureAgent(EntityTypeBuilder<AgentEntity> builder)
    {
        builder.ToTable("agents");
        builder.HasKey(x => x.AgentId);

        builder.Property(x => x.AgentId).HasColumnName("agent_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Hostname).HasColumnName("hostname").HasMaxLength(253).IsRequired();
        builder.Property(x => x.IpAddress).HasColumnName("ip_address").HasMaxLength(64).IsRequired();
        builder.Property(x => x.OsDescription).HasColumnName("os_description").HasMaxLength(512).IsRequired();
        builder.Property(x => x.OsPlatform).HasColumnName("os_platform").HasMaxLength(32).HasDefaultValue("Unknown").IsRequired();
        builder.Property(x => x.CpuCores).HasColumnName("cpu_cores").IsRequired();
        builder.Property(x => x.TotalMemoryBytes).HasColumnName("total_memory_bytes").IsRequired();
        builder.Property(x => x.IsMonitoringOnly).HasColumnName("is_monitoring_only").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.FirstSeenUtc).HasColumnName("first_seen_utc").IsRequired();
        builder.Property(x => x.LastSeenUtc).HasColumnName("last_seen_utc").IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

        builder.HasIndex(x => x.LastSeenUtc).HasDatabaseName("ix_agents_last_seen_utc");
        builder.HasIndex(x => x.OsPlatform).HasDatabaseName("ix_agents_os_platform");
    }

    private static void ConfigureCommandExecution(EntityTypeBuilder<CommandExecutionEntity> builder)
    {
        builder.ToTable("command_executions");
        builder.HasKey(x => x.CommandId);

        builder.Property(x => x.CommandId).HasColumnName("command_id").HasMaxLength(64).IsRequired();
        builder.Property(x => x.AgentId).HasColumnName("agent_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.ExecutionChannel).HasColumnName("execution_channel").HasMaxLength(32).HasDefaultValue("Agent").IsRequired();
        builder.Property(x => x.CommandText).HasColumnName("command_text").HasMaxLength(4096).IsRequired();
        builder.Property(x => x.NormalizedCommand).HasColumnName("normalized_command").HasMaxLength(512).IsRequired();
        builder.Property(x => x.OsPlatform).HasColumnName("os_platform").HasMaxLength(32).HasDefaultValue("Unknown").IsRequired();
        builder.Property(x => x.RequestedByUserId).HasColumnName("requested_by_user_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.RequestedByUsername).HasColumnName("requested_by_username").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).HasDefaultValue("Queued").IsRequired();
        builder.Property(x => x.ExitCode).HasColumnName("exit_code");
        builder.Property(x => x.TimeoutSeconds).HasColumnName("timeout_seconds").HasDefaultValue(60).IsRequired();
        builder.Property(x => x.OutputText).HasColumnName("output_text").HasColumnType("text").HasDefaultValue(string.Empty).IsRequired();
        builder.Property(x => x.ErrorOutputText).HasColumnName("error_output_text").HasColumnType("text").HasDefaultValue(string.Empty).IsRequired();
        builder.Property(x => x.OutputBytes).HasColumnName("output_bytes").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.IsOutputTruncated).HasColumnName("is_output_truncated").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.CleanupProposalId).HasColumnName("cleanup_proposal_id");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(x => x.StartedAtUtc).HasColumnName("started_at_utc");
        builder.Property(x => x.CompletedAtUtc).HasColumnName("completed_at_utc");

        builder.HasOne(x => x.Agent)
            .WithMany(a => a.CommandExecutions)
            .HasForeignKey(x => x.AgentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.CleanupProposal)
            .WithMany(p => p.CommandExecutions)
            .HasForeignKey(x => x.CleanupProposalId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => new { x.AgentId, x.CreatedAtUtc }).HasDatabaseName("ix_command_executions_agent_created");
        builder.HasIndex(x => new { x.RequestedByUserId, x.CreatedAtUtc }).HasDatabaseName("ix_command_executions_user_created");
        builder.HasIndex(x => new { x.OsPlatform, x.NormalizedCommand }).HasDatabaseName("ix_command_executions_os_normalized");
        builder.HasIndex(x => x.Status).HasDatabaseName("ix_command_executions_status");
    }

    private static void ConfigureAlertRule(EntityTypeBuilder<AlertRuleEntity> builder)
    {
        builder.ToTable("alert_rules");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        builder.Property(x => x.AgentId).HasColumnName("agent_id").HasMaxLength(128);
        builder.Property(x => x.MetricType).HasColumnName("metric_type").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Operator).HasColumnName("operator").HasMaxLength(16).HasDefaultValue("GreaterThan").IsRequired();
        builder.Property(x => x.ThresholdValue).HasColumnName("threshold_value").IsRequired();
        builder.Property(x => x.ForDurationSeconds).HasColumnName("for_duration_seconds").HasDefaultValue(30).IsRequired();
        builder.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(32).HasDefaultValue("Warning").IsRequired();
        builder.Property(x => x.NotifyDesktop).HasColumnName("notify_desktop").HasDefaultValue(true).IsRequired();
        builder.Property(x => x.NotifyExternal).HasColumnName("notify_external").HasDefaultValue(true).IsRequired();
        builder.Property(x => x.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true).IsRequired();
        builder.Property(x => x.CreatedBy).HasColumnName("created_by").HasMaxLength(128).IsRequired();
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

        builder.HasOne(x => x.Agent)
            .WithMany(a => a.AlertRules)
            .HasForeignKey(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.IsEnabled, x.MetricType }).HasDatabaseName("ix_alert_rules_enabled_metric");
        builder.HasIndex(x => x.AgentId).HasDatabaseName("ix_alert_rules_agent_id");
    }

    private static void ConfigureAlertEvent(EntityTypeBuilder<AlertEventEntity> builder)
    {
        builder.ToTable("alert_events");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.RuleId).HasColumnName("rule_id");
        builder.Property(x => x.AgentId).HasColumnName("agent_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.MetricType).HasColumnName("metric_type").HasMaxLength(64).IsRequired();
        builder.Property(x => x.MetricValue).HasColumnName("metric_value").IsRequired();
        builder.Property(x => x.ThresholdValue).HasColumnName("threshold_value").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).HasDefaultValue("Firing").IsRequired();
        builder.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(32).HasDefaultValue("Warning").IsRequired();
        builder.Property(x => x.Summary).HasColumnName("summary").HasMaxLength(512).IsRequired();
        builder.Property(x => x.FiredAtUtc).HasColumnName("fired_at_utc").IsRequired();
        builder.Property(x => x.LastNotifiedAtUtc).HasColumnName("last_notified_at_utc");
        builder.Property(x => x.AcknowledgedBy).HasColumnName("acknowledged_by").HasMaxLength(128);
        builder.Property(x => x.AcknowledgedAtUtc).HasColumnName("acknowledged_at_utc");
        builder.Property(x => x.ResolvedAtUtc).HasColumnName("resolved_at_utc");

        builder.HasOne(x => x.Rule)
            .WithMany(r => r.Events)
            .HasForeignKey(x => x.RuleId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(x => x.Agent)
            .WithMany(a => a.AlertEvents)
            .HasForeignKey(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.Status, x.FiredAtUtc }).HasDatabaseName("ix_alert_events_status_fired");
        builder.HasIndex(x => new { x.AgentId, x.FiredAtUtc }).HasDatabaseName("ix_alert_events_agent_fired");
        builder.HasIndex(x => new { x.RuleId, x.AgentId, x.Status }).HasDatabaseName("ix_alert_events_rule_agent_status");
    }

    private static void ConfigureDiskCleanupProposal(EntityTypeBuilder<DiskCleanupProposalEntity> builder, bool isNpgsql)
    {
        builder.ToTable("disk_cleanup_proposals");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.AgentId).HasColumnName("agent_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.AlertEventId).HasColumnName("alert_event_id");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).HasDefaultValue("PendingApproval").IsRequired();
        builder.Property(x => x.DiskFreeBytesBefore).HasColumnName("disk_free_bytes_before").IsRequired();
        builder.Property(x => x.DiskFreeBytesAfter).HasColumnName("disk_free_bytes_after");
        builder.Property(x => x.EstimatedReclaimBytes).HasColumnName("estimated_reclaim_bytes").IsRequired();
        builder.Property(x => x.ActualReclaimBytes).HasColumnName("actual_reclaim_bytes");

        var targetsJson = builder.Property(x => x.DryRunTargetsJson)
            .HasColumnName("dry_run_targets_json")
            .HasDefaultValue("[]")
            .IsRequired();
        if (isNpgsql)
        {
            targetsJson.HasColumnType("jsonb");
        }

        builder.Property(x => x.ProposedRunAtUtc).HasColumnName("proposed_run_at_utc").IsRequired();
        builder.Property(x => x.ApprovedRunAtUtc).HasColumnName("approved_run_at_utc");
        builder.Property(x => x.ApprovedBy).HasColumnName("approved_by").HasMaxLength(128);
        builder.Property(x => x.ApprovedAtUtc).HasColumnName("approved_at_utc");
        builder.Property(x => x.RejectedBy).HasColumnName("rejected_by").HasMaxLength(128);
        builder.Property(x => x.RejectedReason).HasColumnName("rejected_reason").HasMaxLength(512);
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(x => x.ExecutedAtUtc).HasColumnName("executed_at_utc");
        builder.Property(x => x.CompletedAtUtc).HasColumnName("completed_at_utc");

        builder.HasOne(x => x.Agent)
            .WithMany(a => a.DiskCleanupProposals)
            .HasForeignKey(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.AlertEvent)
            .WithMany(e => e.DiskCleanupProposals)
            .HasForeignKey(x => x.AlertEventId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => new { x.Status, x.ApprovedRunAtUtc }).HasDatabaseName("ix_disk_cleanup_proposals_status_scheduled");
        builder.HasIndex(x => new { x.AgentId, x.CreatedAtUtc }).HasDatabaseName("ix_disk_cleanup_proposals_agent_created");
    }

    private static void ConfigureAuditLog(EntityTypeBuilder<AuditLogEntity> builder, bool isNpgsql)
    {
        builder.ToTable("audit_logs");
        builder.HasKey(x => x.Id);

        var idProp = builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        if (isNpgsql)
        {
            idProp.UseIdentityByDefaultColumn();
        }

        builder.Property(x => x.OccurredAtUtc).HasColumnName("occurred_at_utc").IsRequired();
        builder.Property(x => x.ActorUserId).HasColumnName("actor_user_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.ActorUsername).HasColumnName("actor_username").HasMaxLength(128).IsRequired();
        builder.Property(x => x.ActorRole).HasColumnName("actor_role").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Action).HasColumnName("action").HasMaxLength(128).IsRequired();
        builder.Property(x => x.TargetType).HasColumnName("target_type").HasMaxLength(64).IsRequired();
        builder.Property(x => x.TargetId).HasColumnName("target_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128);
        builder.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(32).HasDefaultValue("Succeeded").IsRequired();

        var detailsJson = builder.Property(x => x.DetailsJson)
            .HasColumnName("details_json")
            .HasDefaultValue("{}")
            .IsRequired();
        if (isNpgsql)
        {
            detailsJson.HasColumnType("jsonb");
        }

        builder.HasIndex(x => x.OccurredAtUtc).HasDatabaseName("ix_audit_logs_occurred_at_utc");
        builder.HasIndex(x => new { x.ActorUserId, x.OccurredAtUtc }).HasDatabaseName("ix_audit_logs_actor_occurred");
        builder.HasIndex(x => new { x.TargetType, x.TargetId }).HasDatabaseName("ix_audit_logs_target");
        builder.HasIndex(x => x.CorrelationId).HasDatabaseName("ix_audit_logs_correlation_id");
    }

    private static void ConfigureAgentLogEntry(EntityTypeBuilder<AgentLogEntryEntity> builder, bool isNpgsql)
    {
        builder.ToTable("agent_log_entries");
        builder.HasKey(x => x.Id);

        var idProp = builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        if (isNpgsql)
        {
            idProp.UseIdentityByDefaultColumn();
        }

        builder.Property(x => x.AgentId).HasColumnName("agent_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Source).HasColumnName("source").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Level).HasColumnName("level").HasMaxLength(16).HasDefaultValue("Error").IsRequired();
        builder.Property(x => x.Message).HasColumnName("message").HasMaxLength(4000).IsRequired();
        builder.Property(x => x.SourceIp).HasColumnName("source_ip").HasMaxLength(64);
        builder.Property(x => x.IsSshAuthFailure).HasColumnName("is_ssh_auth_failure").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.OccurredAtUtc).HasColumnName("occurred_at_utc").IsRequired();
        builder.Property(x => x.IngestedAtUtc).HasColumnName("ingested_at_utc").IsRequired();

        builder.HasOne(x => x.Agent)
            .WithMany(a => a.LogEntries)
            .HasForeignKey(x => x.AgentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.AgentId, x.OccurredAtUtc }).HasDatabaseName("ix_agent_log_entries_agent_occurred");
        builder.HasIndex(x => new { x.Level, x.OccurredAtUtc }).HasDatabaseName("ix_agent_log_entries_level_occurred");
        builder.HasIndex(x => new { x.IsSshAuthFailure, x.SourceIp, x.OccurredAtUtc }).HasDatabaseName("ix_agent_log_entries_ssh_ip_occurred");
    }
}
