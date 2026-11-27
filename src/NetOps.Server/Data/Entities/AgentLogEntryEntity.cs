namespace NetOps.Server.Data.Entities;

/// <summary>
/// Bảng thu thập log hệ thống đa máy (WARN/ERROR) và dấu hiệu brute-force SSH (nền tảng cho CK09, CK10).
/// </summary>
public sealed class AgentLogEntryEntity
{
    public long Id { get; set; }
    public string AgentId { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Level { get; set; } = "Error";
    public string Message { get; set; } = string.Empty;
    public string? SourceIp { get; set; }
    public bool IsSshAuthFailure { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public DateTime IngestedAtUtc { get; set; }

    public AgentEntity? Agent { get; set; }
}
