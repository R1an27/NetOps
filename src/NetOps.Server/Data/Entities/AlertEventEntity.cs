namespace NetOps.Server.Data.Entities;

/// <summary>
/// Bảng sự kiện cảnh báo theo vòng đời Firing -> Acknowledged -> Resolved (dùng cho CK06, CK08, CK10).
/// </summary>
public sealed class AlertEventEntity
{
    public Guid Id { get; set; }
    public Guid? RuleId { get; set; }
    public string AgentId { get; set; } = string.Empty;
    public string MetricType { get; set; } = string.Empty;
    public double MetricValue { get; set; }
    public double ThresholdValue { get; set; }
    public string Status { get; set; } = "Firing";
    public string Severity { get; set; } = "Warning";
    public string Summary { get; set; } = string.Empty;
    public DateTime FiredAtUtc { get; set; }
    public DateTime? LastNotifiedAtUtc { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }

    public AlertRuleEntity? Rule { get; set; }
    public AgentEntity? Agent { get; set; }
    public ICollection<DiskCleanupProposalEntity> DiskCleanupProposals { get; set; } = new List<DiskCleanupProposalEntity>();
}
