namespace NetOps.Shared;

/// <summary>
/// Kết quả phân trang dùng chung cho các API tra cứu lịch sử lệnh và cảnh báo.
/// </summary>
public sealed record PagedResultDto<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>
/// Thông tin tóm tắt của một lần thực thi lệnh (không kèm Output lớn để danh sách tải nhanh).
/// </summary>
public sealed record CommandExecutionSummaryDto(
    string CommandId,
    string AgentId,
    string ExecutionChannel,
    string CommandText,
    string NormalizedCommand,
    string OsPlatform,
    string RequestedByUserId,
    string RequestedByUsername,
    string Status,
    int? ExitCode,
    int TimeoutSeconds,
    int OutputBytes,
    bool IsOutputTruncated,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc);

/// <summary>
/// Chi tiết một lần thực thi lệnh kèm Stdout và Stderr (tối đa 128 KB UTF-8).
/// </summary>
public sealed record CommandExecutionDetailDto(
    string CommandId,
    string AgentId,
    string ExecutionChannel,
    string CommandText,
    string NormalizedCommand,
    string OsPlatform,
    string RequestedByUserId,
    string RequestedByUsername,
    string Status,
    int? ExitCode,
    int TimeoutSeconds,
    string OutputText,
    string ErrorOutputText,
    int OutputBytes,
    bool IsOutputTruncated,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc);

/// <summary>
/// Thống kê các lệnh được dùng nhiều nhất theo hệ điều hành.
/// </summary>
public sealed record TopCommandDto(
    string NormalizedCommand,
    string OsPlatform,
    int ExecutionCount,
    int SuccessCount,
    DateTime LastUsedAtUtc);

/// <summary>
/// Gợi ý lệnh Autocomplete từ lịch sử thực thi theo hệ điều hành (CK05).
/// </summary>
public sealed record CommandSuggestionDto(
    string CommandText,
    string NormalizedCommand,
    string OsPlatform,
    int ExecutionCount,
    DateTime? LastUsedAtUtc);
