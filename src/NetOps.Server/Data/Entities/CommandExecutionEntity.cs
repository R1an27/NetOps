namespace NetOps.Server.Data.Entities;

/// <summary>
/// Bảng lưu lịch sử thực thi lệnh và Output đối chiếu (tối đa 128KB/lệnh, dùng chung cho CK04, CK08, CK11).
/// </summary>
public sealed class CommandExecutionEntity
{
    public string CommandId { get; set; } = string.Empty;
    public string AgentId { get; set; } = string.Empty;
    public string ExecutionChannel { get; set; } = "Agent";
    public string CommandText { get; set; } = string.Empty;
    public string NormalizedCommand { get; set; } = string.Empty;
    public string OsPlatform { get; set; } = "Unknown";
    public string RequestedByUserId { get; set; } = string.Empty;
    public string RequestedByUsername { get; set; } = string.Empty;
    public string Status { get; set; } = "Queued";
    public int? ExitCode { get; set; }
    public int TimeoutSeconds { get; set; } = 60;
    public string OutputText { get; set; } = string.Empty;
    public string ErrorOutputText { get; set; } = string.Empty;
    public int OutputBytes { get; set; }
    public bool IsOutputTruncated { get; set; }
    public Guid? CleanupProposalId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }

    public AgentEntity? Agent { get; set; }
    public DiskCleanupProposalEntity? CleanupProposal { get; set; }
}
