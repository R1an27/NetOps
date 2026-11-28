using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data.Configurations;
using NetOps.Server.Data.Entities;

namespace NetOps.Server.Data;

/// <summary>
/// DbContext nghiệp vụ của NetOps (tách biệt hoàn toàn với database keycloak).
/// </summary>
public sealed class NetOpsDbContext : DbContext
{
    public NetOpsDbContext(DbContextOptions<NetOpsDbContext> options) : base(options)
    {
    }

    public DbSet<AgentEntity> Agents => Set<AgentEntity>();
    public DbSet<CommandExecutionEntity> CommandExecutions => Set<CommandExecutionEntity>();
    public DbSet<AlertRuleEntity> AlertRules => Set<AlertRuleEntity>();
    public DbSet<AlertEventEntity> AlertEvents => Set<AlertEventEntity>();
    public DbSet<DiskCleanupProposalEntity> DiskCleanupProposals => Set<DiskCleanupProposalEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();
    public DbSet<AgentLogEntryEntity> AgentLogEntries => Set<AgentLogEntryEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        bool isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        NetOpsModelConfiguration.ConfigureAll(modelBuilder, isNpgsql);
    }
}
