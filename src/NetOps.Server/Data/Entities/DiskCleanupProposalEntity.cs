namespace NetOps.Server.Data.Entities;

/// <summary>
/// Bảng đề xuất và lịch dọn dẹp ổ cứng có xác nhận Admin (Human-in-the-Loop, nền tảng cho CK07, CK08, CK10).
/// </summary>
public sealed class DiskCleanupProposalEntity
{
    public Guid Id { get; set; }
    public string AgentId { get; set; } = string.Empty;
    public Guid? AlertEventId { get; set; }
    public string Status { get; set; } = "PendingApproval";
    public long DiskFreeBytesBefore { get; set; }
    public long? DiskFreeBytesAfter { get; set; }
    public long EstimatedReclaimBytes { get; set; }
    public long? ActualReclaimBytes { get; set; }
    public string DryRunTargetsJson { get; set; } = "[]";
    public DateTime ProposedRunAtUtc { get; set; }
    public DateTime? ApprovedRunAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? RejectedBy { get; set; }
    public string? RejectedReason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ExecutedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }

    public AgentEntity? Agent { get; set; }
    public AlertEventEntity? AlertEvent { get; set; }
    public ICollection<CommandExecutionEntity> CommandExecutions { get; set; } = new List<CommandExecutionEntity>();
}
