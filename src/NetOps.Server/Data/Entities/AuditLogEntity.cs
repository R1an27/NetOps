namespace NetOps.Server.Data.Entities;

/// <summary>
/// Bảng nhật ký kiểm toán các hành động quản trị (ai làm gì, lên máy nào, lúc nào, kết quả ra sao).
/// </summary>
public sealed class AuditLogEntity
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorUsername { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string TargetType { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public string? CorrelationId { get; set; }
    public string Outcome { get; set; } = "Succeeded";
    public string DetailsJson { get; set; } = "{}";
}
