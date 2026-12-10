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
/// Thông tin thực thi lệnh (list trả OutputText/ErrorOutputText = null để nhẹ; detail trả đủ tối đa 128 KB UTF-8).
/// </summary>
public sealed record CommandExecutionDto(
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
    DateTime? CompletedAtUtc,
    string? OutputText = null,
    string? ErrorOutputText = null);

/// <summary>
/// Thống kê Top lệnh và gợi ý Autocomplete theo hệ điều hành.
/// </summary>
public sealed record TopCommandDto(
    string NormalizedCommand,
    string OsPlatform,
    int ExecutionCount,
    int SuccessCount,
    DateTime LastUsedAtUtc);
