using System;
using System.Collections.Generic;
using System.Text;

namespace NetOps.Shared;

/// <summary>
/// [BỔ SUNG - CK07] Mô tả thông tin chi tiết của một thư mục rác nằm trong danh sách an toàn (Whitelist)
/// sau khi Agent quét thử (Dry-run).
/// </summary>
public sealed class DiskCleanupTargetDto
{
    /// <summary>Mã định danh cố định của mục whitelist (ví dụ: "win_user_temp", "linux_tmp").</summary>
    public string TargetKey { get; set; } = string.Empty;

    /// <summary>Tên hiển thị thân thiện trên giao diện quản trị Desktop.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Đường dẫn thực tế đã phân giải trên máy trạm Agent.</summary>
    public string ResolvedPath { get; set; } = string.Empty;

    /// <summary>Tổng dung lượng (byte) có thể giải phóng trong thư mục này.</summary>
    public long ReclaimableBytes { get; set; }

    /// <summary>Số lượng tệp rác hợp lệ tìm thấy.</summary>
    public int FileCount { get; set; }

    /// <summary>Thư mục có tồn tại thực tế trên máy trạm hay không.</summary>
    public bool Exists { get; set; }
}

/// <summary>
/// [BỔ SUNG - CK07] Yêu cầu Server gửi xuống Agent để thực hiện pha 1: Quét xem trước (Dry-run, chưa xóa tệp).
/// </summary>
public sealed class DiskCleanupScanRequest
{
    /// <summary>Mã phiên quét duy nhất để Server đối chiếu kết quả trả về qua SignalR.</summary>
    public string ScanId { get; set; } = string.Empty;

    /// <summary>Có bao gồm các thư mục tạm cấp hệ thống (như C:\Windows\Temp, /var/tmp) hay không.</summary>
    public bool IncludeSystemTemp { get; set; } = true;
}

/// <summary>
/// [BỔ SUNG - CK07] Kết quả quét Dry-run mà Agent gửi ngược lại Server sau khi đo đạc dung lượng rác.
/// </summary>
public sealed class DiskCleanupScanResult
{
    public string AgentId { get; set; } = string.Empty;
    public string ScanId { get; set; } = string.Empty;

    /// <summary>Dung lượng trống ổ đĩa hệ thống (byte) tại thời điểm trước khi dọn.</summary>
    public long DiskFreeBytesBefore { get; set; }

    /// <summary>Tổng dung lượng (byte) dự kiến thu hồi được trên tất cả các mục whitelist.</summary>
    public long EstimatedReclaimBytes { get; set; }

    /// <summary>Danh sách chi tiết từng thư mục whitelist đã quét.</summary>
    public List<DiskCleanupTargetDto> Targets { get; set; } = new();

    /// <summary>Thông báo lỗi nếu quá trình quét gặp sự cố.</summary>
    public string? ErrorMessage { get; set; }
}

/// <summary>
/// [BỔ SUNG - CK07] Lệnh thực thi pha 2: Chỉ gửi xuống Agent SAU KHI quản trị viên đã xem trước và phê duyệt (HITL).
/// </summary>
public sealed class DiskCleanupExecuteRequest
{
    /// <summary>Mã định danh của đề xuất đã được phê duyệt (trùng với ProposalId).</summary>
    public string ExecutionId { get; set; } = string.Empty;

    /// <summary>Danh sách các TargetKey được quản trị viên tích chọn cho phép xóa.</summary>
    public List<string> ApprovedTargetKeys { get; set; } = new();
}

/// <summary>
/// [BỔ SUNG - CK07] Báo cáo kết quả dọn dẹp thực tế do Agent gửi về Server sau khi hoàn tất xóa tệp.
/// </summary>
public sealed class DiskCleanupExecuteResult
{
    public string AgentId { get; set; } = string.Empty;
    public string ExecutionId { get; set; } = string.Empty;
    public bool Success { get; set; }

    /// <summary>Dung lượng trống ổ đĩa ngay trước lúc xóa.</summary>
    public long DiskFreeBytesBefore { get; set; }

    /// <summary>Dung lượng trống ổ đĩa ngay sau khi xóa xong.</summary>
    public long DiskFreeBytesAfter { get; set; }

    /// <summary>Dung lượng thực tế (byte) đã giải phóng được.</summary>
    public long ActualReclaimBytes { get; set; }

    /// <summary>Tổng số tệp rác đã xóa thành công.</summary>
    public int DeletedFileCount { get; set; }

    /// <summary>Số tệp bỏ qua an toàn do đang bị tiến trình khác khóa (file in use) hoặc mới tạo.</summary>
    public int SkippedLockedFileCount { get; set; }

    /// <summary>Chuỗi tóm tắt kết quả hiển thị cho quản trị viên.</summary>
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// [BỔ SUNG - CK07] Bản ghi đề xuất dọn dẹp ổ cứng trao đổi giữa Server và Desktop theo quy trình HITL Runbook.
/// </summary>
public sealed class DiskCleanupProposalDto
{
    public Guid ProposalId { get; set; }
    public string AgentId { get; set; } = string.Empty;

    /// <summary>Trạng thái vòng đời HITL: PendingApproval -> Approved -> Completed / Failed (hoặc Rejected).</summary>
    public string Status { get; set; } = "PendingApproval";

    public long DiskFreeBytesBefore { get; set; }
    public long? DiskFreeBytesAfter { get; set; }
    public long EstimatedReclaimBytes { get; set; }
    public long? ActualReclaimBytes { get; set; }
    public List<DiskCleanupTargetDto> Targets { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? RejectedReason { get; set; }
    public string? SummaryMessage { get; set; }
}

/// <summary>Yêu cầu duyệt hoặc từ chối đề xuất dọn Disk qua REST API (CK08/CK10).</summary>
public sealed record ApproveDiskCleanupRequest(List<string>? SelectedTargetKeys = null);
public sealed record RejectDiskCleanupRequest(string? Reason = null);