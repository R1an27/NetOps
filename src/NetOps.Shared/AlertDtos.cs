using System.ComponentModel.DataAnnotations;

namespace NetOps.Shared;

/// <summary>
/// Thông tin quy tắc cảnh báo ngưỡng tài nguyên hoặc mất kết nối (CK06 / CK10).
/// </summary>
public sealed record AlertRuleDto(
    Guid Id,
    string Name,
    string? AgentId,
    string MetricType,
    string Operator,
    double ThresholdValue,
    int ForDurationSeconds,
    string Severity,
    bool NotifyDesktop,
    bool NotifyExternal,
    bool IsEnabled,
    string CreatedBy,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

/// <summary>
/// Dữ liệu tạo mới hoặc cập nhật quy tắc cảnh báo kèm ràng buộc DataAnnotations .NET 10.
/// </summary>
public sealed class UpsertAlertRuleRequest
{
    [Required(ErrorMessage = "Tên rule không được để trống.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Tên rule phải từ 1 đến 200 ký tự.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(128, ErrorMessage = "AgentId tối đa 128 ký tự.")]
    public string? AgentId { get; set; }

    [Required, AllowedValues("cpu_percent", "memory_percent", "disk_free_gb", "agent_offline",
        ErrorMessage = "MetricType chỉ chấp nhận: cpu_percent, memory_percent, disk_free_gb, agent_offline.")]
    public string MetricType { get; set; } = "cpu_percent";

    [Required, AllowedValues("GreaterThan", "GreaterThanOrEqual", "LessThan", "LessThanOrEqual",
        ErrorMessage = "Operator chỉ chấp nhận: GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual.")]
    public string Operator { get; set; } = "GreaterThan";

    public double ThresholdValue { get; set; }

    [Range(0, 86_400, ErrorMessage = "ForDurationSeconds phải trong khoảng 0..86400.")]
    public int ForDurationSeconds { get; set; } = 30;

    [Required, AllowedValues("Info", "Warning", "Critical",
        ErrorMessage = "Severity chỉ chấp nhận: Info, Warning, Critical.")]
    public string Severity { get; set; } = "Warning";

    public bool NotifyDesktop { get; set; } = true;
    public bool NotifyExternal { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
}

/// <summary>
/// Sự kiện cảnh báo theo vòng đời Firing -> Acknowledged -> Resolved.
/// </summary>
public sealed record AlertEventDto(
    Guid Id,
    Guid? RuleId,
    string? RuleName,
    string AgentId,
    string? Hostname,
    string MetricType,
    double MetricValue,
    double ThresholdValue,
    string Status,
    string Severity,
    string Summary,
    DateTime FiredAtUtc,
    DateTime? LastNotifiedAtUtc,
    string? AcknowledgedBy,
    DateTime? AcknowledgedAtUtc,
    DateTime? ResolvedAtUtc);

/// <summary>
/// Gói tin thông báo cảnh báo đẩy realtime qua SignalR sự kiện "AlertNotification".
/// </summary>
public sealed record AlertNotificationDto(
    string EventType,
    AlertEventDto Alert,
    DateTime SentAtUtc);
