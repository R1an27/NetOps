namespace NetOps.Shared;

/// <summary>
/// Thông tin quy tắc cảnh báo đang cấu hình trong Prometheus YAML (CK06 / CK10).
/// </summary>
public sealed record AlertRuleInfoDto(
    string Name,
    string MetricType,
    string Severity,
    string Query,
    int DurationSeconds,
    string State);

/// <summary>
/// Sự kiện cảnh báo theo vòng đời Firing -> Acknowledged -> Resolved (lưu trong alert_events).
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
