namespace NetOps.Server.Data.Entities;

/// <summary>
/// Bảng quy tắc ngưỡng cảnh báo tài nguyên CPU/RAM/Disk hoặc mất kết nối (nền tảng cho CK06).
/// </summary>
public sealed class AlertRuleEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? AgentId { get; set; }
    public string MetricType { get; set; } = string.Empty;
    public string Operator { get; set; } = "GreaterThan";
    public double ThresholdValue { get; set; }
    public int ForDurationSeconds { get; set; } = 30;
    public string Severity { get; set; } = "Warning";
    public bool NotifyDesktop { get; set; } = true;
    public bool NotifyExternal { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public AgentEntity? Agent { get; set; }
    public ICollection<AlertEventEntity> Events { get; set; } = new List<AlertEventEntity>();
}
