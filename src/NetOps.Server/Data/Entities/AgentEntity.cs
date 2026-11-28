namespace NetOps.Server.Data.Entities;

/// <summary>
/// Bảng danh bạ máy trạm (Agent) đã đăng ký với hệ thống, giúp giữ lại danh sách máy sau khi Server khởi động lại.
/// </summary>
public sealed class AgentEntity
{
    public string AgentId { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string OsDescription { get; set; } = string.Empty;
    public string OsPlatform { get; set; } = "Unknown";
    public int CpuCores { get; set; }
    public long TotalMemoryBytes { get; set; }
    public bool IsMonitoringOnly { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public ICollection<CommandExecutionEntity> CommandExecutions { get; set; } = new List<CommandExecutionEntity>();
    public ICollection<AlertRuleEntity> AlertRules { get; set; } = new List<AlertRuleEntity>();
    public ICollection<AlertEventEntity> AlertEvents { get; set; } = new List<AlertEventEntity>();
    public ICollection<DiskCleanupProposalEntity> DiskCleanupProposals { get; set; } = new List<DiskCleanupProposalEntity>();
    public ICollection<AgentLogEntryEntity> LogEntries { get; set; } = new List<AgentLogEntryEntity>();
}
