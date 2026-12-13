using Microsoft.Extensions.Logging;
using NetOps.Agent;
using NetOps.Shared;

namespace NetOps.Agent.Services;

/// <summary>
/// [BỔ SUNG - CK07] Dịch vụ quét Dry-run và dọn dẹp thư mục rác an toàn trên máy trạm Agent (Windows/Linux).
/// Nguyên tắc bảo mật:
/// 1. Danh sách đường dẫn được phép dọn (Whitelist) được cố định nội bộ tại Agent, tuyệt đối không nhận đường dẫn tùy ý từ mạng.
/// 2. Tách biệt hoàn toàn pha quét xem trước (ScanDryRun) và pha xóa thực tế (ExecuteApprovedCleanup).
/// 3. Bỏ qua tệp hệ thống, liên kết tượng trưng (Symlink/Junction), tệp mới ghi dưới 1 phút và tệp đang bị khóa.
/// </summary>
public sealed class DiskCleanupService
{
    private readonly ILogger<DiskCleanupService> _logger;

    private sealed record WhitelistEntry(string Key, string DisplayName, string Path);

    public DiskCleanupService(ILogger<DiskCleanupService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Trả về danh sách các thư mục tạm an toàn được phép quét/dọn tùy theo hệ điều hành của Agent.
    /// </summary>
    private static List<WhitelistEntry> GetWhitelistedTargets(bool includeSystemTemp)
    {
        var list = new List<WhitelistEntry>();

        if (OperatingSystem.IsWindows())
        {
            // 1. Thư mục tạm của người dùng hiện tại (%TEMP%)
            var userTemp = Path.GetTempPath();
            if (!string.IsNullOrWhiteSpace(userTemp))
            {
                list.Add(new WhitelistEntry("win_user_temp", "Windows User Temp (%TEMP%)", userTemp));
            }

            if (includeSystemTemp)
            {
                var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrWhiteSpace(winDir))
                {
                    // 2. Thư mục tạm dùng chung của hệ điều hành Windows
                    list.Add(new WhitelistEntry(
                        "win_system_temp",
                        "Windows System Temp (C:\\Windows\\Temp)",
                        Path.Combine(winDir, "Temp")));

                    // 3. Bộ nhớ đệm tải gói cập nhật Windows Update đã tải về
                    list.Add(new WhitelistEntry(
                        "win_update_cache",
                        "Windows Update Download Cache",
                        Path.Combine(winDir, "SoftwareDistribution", "Download")));
                }
            }
        }
        else
        {
            // 1. Thư mục tạm chuẩn trên Linux
            list.Add(new WhitelistEntry("linux_tmp", "Linux Temporary (/tmp)", "/tmp"));

            if (includeSystemTemp)
            {
                // 2. Thư mục tạm lưu qua các lần khởi động lại trên Linux
                list.Add(new WhitelistEntry("linux_var_tmp", "Linux Persistent Temp (/var/tmp)", "/var/tmp"));

                // 3. Bộ nhớ đệm gói cài đặt .deb của trình quản lý gói APT
                list.Add(new WhitelistEntry("linux_apt_cache", "APT Package Cache (/var/cache/apt/archives)", "/var/cache/apt/archives"));
            }
        }

        return list;
    }

    /// <summary>
    /// Pha 1 (Dry-run): Chỉ đọc thông tin kích thước và đếm số tệp trong các thư mục whitelist.
    /// Không thực hiện bất kỳ thao tác ghi hoặc xóa nào lên ổ đĩa.
    /// </summary>
    public DiskCleanupScanResult ScanDryRun(string agentId, DiskCleanupScanRequest request, CancellationToken ct)
    {
        var result = new DiskCleanupScanResult
        {
            AgentId = agentId,
            ScanId = request.ScanId,
            DiskFreeBytesBefore = MetricsExportService.GetSystemDriveFreeBytes()
        };

        try
        {
            var whitelist = GetWhitelistedTargets(request.IncludeSystemTemp);
            long totalReclaimable = 0;

            foreach (var entry in whitelist)
            {
                ct.ThrowIfCancellationRequested();
                var (bytes, files, exists) = MeasureDirectorySafe(entry.Path, ct);
                totalReclaimable += bytes;

                result.Targets.Add(new DiskCleanupTargetDto
                {
                    TargetKey = entry.Key,
                    DisplayName = entry.DisplayName,
                    ResolvedPath = entry.Path,
                    ReclaimableBytes = bytes,
                    FileCount = files,
                    Exists = exists
                });
            }

            result.EstimatedReclaimBytes = totalReclaimable;
            _logger.LogInformation(
                "[CK07 Dry-Run] Quét xong {Count} mục whitelist. Ước tính giải phóng: {Mb:F2} MB",
                result.Targets.Count, totalReclaimable / (1024.0 * 1024.0));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[CK07 Dry-Run] Lỗi khi quét thư mục rác.");
            result.ErrorMessage = ex.Message;
        }

        return result;
    }

    /// <summary>
    /// Pha 2 (HITL Approved Execute): Chỉ xóa các tệp nằm trong những TargetKey đã được Admin phê duyệt
    /// VÀ phải khớp với danh sách Whitelist cứng trên Agent.
    /// </summary>
    public DiskCleanupExecuteResult ExecuteApprovedCleanup(string agentId, DiskCleanupExecuteRequest request, CancellationToken ct)
    {
        long freeBefore = MetricsExportService.GetSystemDriveFreeBytes();

        // Nạp lại từ điển Whitelist nội bộ để đối chiếu từng TargetKey nhận từ Server
        var whitelist = GetWhitelistedTargets(includeSystemTemp: true)
            .ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);

        int deletedFiles = 0;
        int skippedLocked = 0;
        long reclaimedBytes = 0;

        foreach (var key in request.ApprovedTargetKeys.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();

            // Chặn mọi TargetKey lạ không thuộc Whitelist cố định của Agent
            if (!whitelist.TryGetValue(key, out var entry))
            {
                _logger.LogWarning("[CK07 Execute] Bỏ qua TargetKey không nằm trong whitelist: {Key}", key);
                continue;
            }

            var (deleted, skipped, bytes) = CleanDirectorySafe(entry.Path, ct);
            deletedFiles += deleted;
            skippedLocked += skipped;
            reclaimedBytes += bytes;
        }

        long freeAfter = MetricsExportService.GetSystemDriveFreeBytes();
        // Lấy giá trị lớn hơn giữa tổng kích thước tệp đã xóa và độ chênh lệch dung lượng trống thực tế của ổ đĩa
        long actualDelta = Math.Max(reclaimedBytes, Math.Max(0, freeAfter - freeBefore));

        _logger.LogInformation(
            "[CK07 Execute] Hoàn tất dọn dẹp: đã xóa {Deleted} tệp, bỏ qua {Skipped} tệp đang khóa, giải phóng {Mb:F2} MB.",
            deletedFiles, skippedLocked, actualDelta / (1024.0 * 1024.0));

        return new DiskCleanupExecuteResult
        {
            AgentId = agentId,
            ExecutionId = request.ExecutionId,
            Success = true,
            DiskFreeBytesBefore = freeBefore,
            DiskFreeBytesAfter = freeAfter,
            ActualReclaimBytes = actualDelta,
            DeletedFileCount = deletedFiles,
            SkippedLockedFileCount = skippedLocked,
            Message = $"Đã dọn {deletedFiles} tệp ({actualDelta / (1024.0 * 1024.0):F2} MB), bỏ qua {skippedLocked} tệp đang được sử dụng."
        };
    }

    /// <summary>
    /// Duyệt cây thư mục theo chiều sâu (dùng Stack tránh tràn ngăn xếp đệ quy) để tính tổng dung lượng rác ước tính.
    /// </summary>
    private static (long Bytes, int Files, bool Exists) MeasureDirectorySafe(string rootPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            return (0, 0, false);

        long totalBytes = 0;
        int totalFiles = 0;
        var stack = new Stack<string>();
        stack.Push(rootPath);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var currentDir = stack.Pop();

            try
            {
                foreach (var file in Directory.EnumerateFiles(currentDir))
                {
                    try
                    {
                        var fi = new FileInfo(file);

                        // Bỏ qua tệp có thuộc tính System của hệ điều hành
                        if ((fi.Attributes & FileAttributes.System) != 0)
                            continue;

                        // Bỏ qua tệp vừa được tạo/ghi trong vòng 1 phút gần nhất để tránh ảnh hưởng tiến trình đang chạy
                        if (DateTime.UtcNow - fi.LastWriteTimeUtc < TimeSpan.FromMinutes(1))
                            continue;

                        totalBytes += fi.Length;
                        totalFiles++;
                    }
                    catch
                    {
                        // Bỏ qua tệp không đủ quyền đọc metadata
                    }
                }

                foreach (var subDir in Directory.EnumerateDirectories(currentDir))
                {
                    try
                    {
                        var di = new DirectoryInfo(subDir);

                        // Chặn đi theo Symlink / Junction để tránh thoát khỏi thư mục gốc Whitelist
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;

                        stack.Push(subDir);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
                // Bỏ qua thư mục con bị từ chối quyền truy cập (Access Denied)
            }
        }

        return (totalBytes, totalFiles, true);
    }

    /// <summary>
    /// Thực hiện xóa an toàn các tệp rác trong thư mục Whitelist; tự động bỏ qua tệp đang bị khóa bởi ứng dụng khác.
    /// </summary>
    private static (int Deleted, int Skipped, long ReclaimedBytes) CleanDirectorySafe(string rootPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            return (0, 0, 0);

        int deleted = 0;
        int skipped = 0;
        long reclaimed = 0;
        var dirsToTryDelete = new List<string>();
        var stack = new Stack<string>();
        stack.Push(rootPath);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var currentDir = stack.Pop();

            // Ghi nhận thư mục con (không bao gồm thư mục gốc rootPath) để dọn thư mục rỗng ở cuối
            if (!string.Equals(currentDir, rootPath, StringComparison.OrdinalIgnoreCase))
                dirsToTryDelete.Add(currentDir);

            try
            {
                foreach (var file in Directory.EnumerateFiles(currentDir))
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        if ((fi.Attributes & FileAttributes.System) != 0)
                            continue;

                        // Giữ lại tệp mới phát sinh dưới 1 phút
                        if (DateTime.UtcNow - fi.LastWriteTimeUtc < TimeSpan.FromMinutes(1))
                        {
                            skipped++;
                            continue;
                        }

                        long size = fi.Length;

                        // Gỡ cờ ReadOnly (nếu có) trước khi xóa tệp tạm
                        if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                            fi.Attributes &= ~FileAttributes.ReadOnly;

                        fi.Delete();
                        deleted++;
                        reclaimed += size;
                    }
                    catch (IOException)
                    {
                        // Tệp đang được tiến trình khác mở/khóa -> bỏ qua an toàn, không làm gián đoạn luồng dọn
                        skipped++;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // Tệp thuộc quyền sở hữu tiến trình hệ thống khác -> bỏ qua an toàn
                        skipped++;
                    }
                }

                foreach (var subDir in Directory.EnumerateDirectories(currentDir))
                {
                    try
                    {
                        var di = new DirectoryInfo(subDir);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        stack.Push(subDir);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        // Dọn các thư mục con rỗng theo thứ tự từ sâu nhất ngược lên trên (luôn giữ lại thư mục gốc whitelist)
        for (int i = dirsToTryDelete.Count - 1; i >= 0; i--)
        {
            try
            {
                if (Directory.Exists(dirsToTryDelete[i]) && !Directory.EnumerateFileSystemEntries(dirsToTryDelete[i]).Any())
                    Directory.Delete(dirsToTryDelete[i], recursive: false);
            }
            catch
            {
            }
        }

        return (deleted, skipped, reclaimed);
    }
}