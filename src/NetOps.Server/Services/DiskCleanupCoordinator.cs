using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Shared;

namespace NetOps.Server.Services;

/// <summary>
/// [BỔ SUNG - CK07] Bộ điều phối quy trình HITL Runbook (Human-in-the-Loop) cho tác vụ quét & dọn rác ổ cứng:
/// - Pha 1: Gửi yêu cầu Dry-run xuống Agent, chờ kết quả qua TaskCompletionSource, lưu đề xuất ở trạng thái PendingApproval.
/// - Pha 2: Chỉ gửi lệnh xóa khi nhận được xác nhận phê duyệt từ Admin/Operator, đo lại dung lượng trước/sau và ghi AuditLog.
/// </summary>
public sealed class DiskCleanupCoordinator
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<AgentHubService> _agentHubContext;
    private readonly AgentConnectionManager _connections;
    private readonly CommandHistoryService _auditHistory;
    private readonly ILogger<DiskCleanupCoordinator> _logger;

    // Bảng ánh xạ ScanId / ExecutionId -> TaskCompletionSource để đợi phản hồi bất đồng bộ từ Agent qua SignalR
    private readonly ConcurrentDictionary<string, TaskCompletionSource<DiskCleanupScanResult>> _pendingScans = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<DiskCleanupExecuteResult>> _pendingExecutions = new();

    // Bộ nhớ đệm dự phòng giúp quy trình HITL vẫn hoạt động trơn tru ngay cả khi Server chạy offline không có PostgreSQL
    private readonly ConcurrentDictionary<Guid, DiskCleanupProposalDto> _memoryProposals = new();

    public DiskCleanupCoordinator(
        IServiceScopeFactory scopeFactory,
        IHubContext<AgentHubService> agentHubContext,
        AgentConnectionManager connections,
        CommandHistoryService auditHistory,
        ILogger<DiskCleanupCoordinator> logger)
    {
        _scopeFactory = scopeFactory;
        _agentHubContext = agentHubContext;
        _connections = connections;
        _auditHistory = auditHistory;
        _logger = logger;
    }

    /// <summary>
    /// Pha 1 HITL: Yêu cầu Agent quét Dry-run và tạo bản đề xuất chờ phê duyệt (PendingApproval).
    /// </summary>
    public async Task<DiskCleanupProposalDto> RequestDryRunScanAsync(
        string agentId,
        bool includeSystemTemp,
        ClaimsPrincipal? user,
        string actorRole,
        string? fallbackUserId,
        CancellationToken ct)
    {
        if (!_connections.TryGetConnection(agentId, out var conn) || conn is null)
            throw new InvalidOperationException("Agent hiện không trực tuyến.");

        var scanId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<DiskCleanupScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingScans[scanId] = tcs;

        try
        {
            // Đẩy lệnh quét Dry-run xuống đúng kết nối SignalR của Agent mục tiêu
            await _agentHubContext.Clients.Client(conn.ConnectionId)
                .SendAsync("ScanDiskCleanup", new DiskCleanupScanRequest
                {
                    ScanId = scanId,
                    IncludeSystemTemp = includeSystemTemp
                }, ct);

            // Giới hạn tối đa 30 giây chờ Agent quét xong
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));
            var scanResult = await tcs.Task.WaitAsync(timeoutCts.Token);

            if (!string.IsNullOrWhiteSpace(scanResult.ErrorMessage))
                throw new InvalidOperationException($"Agent báo lỗi khi quét Dry-run: {scanResult.ErrorMessage}");

            var now = DateTime.UtcNow;
            var proposalId = Guid.NewGuid();
            var dto = new DiskCleanupProposalDto
            {
                ProposalId = proposalId,
                AgentId = agentId,
                Status = "PendingApproval",
                DiskFreeBytesBefore = scanResult.DiskFreeBytesBefore,
                EstimatedReclaimBytes = scanResult.EstimatedReclaimBytes,
                Targets = scanResult.Targets,
                CreatedAtUtc = now
            };

            _memoryProposals[proposalId] = dto;

            // Lưu đề xuất vào bảng DiskCleanupProposals và ghi vết AuditLog
            await PersistProposalCreatedAsync(dto, now);
            await _auditHistory.RecordAuditOnlyAsync(
                user, actorRole, "DiskCleanupDryRunScanned", "Agent", agentId,
                correlationId: proposalId.ToString("N"),
                details: new { proposalId, estimatedReclaimBytes = dto.EstimatedReclaimBytes },
                fallbackUserId: fallbackUserId);

            return dto;
        }
        finally
        {
            _pendingScans.TryRemove(scanId, out _);
        }
    }

    /// <summary>
    /// Nhận kết quả quét Dry-run từ AgentHubService và đánh thức luồng đang chờ ở RequestDryRunScanAsync.
    /// </summary>
    public void CompleteScan(string agentId, DiskCleanupScanResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.ScanId)
            && _pendingScans.TryGetValue(result.ScanId, out var tcs))
        {
            result.AgentId = agentId;
            tcs.TrySetResult(result);
        }
    }

    /// <summary>
    /// Pha 2 HITL: Xác nhận phê duyệt đề xuất và chỉ thị Agent thực thi dọn dẹp các mục whitelist đã chọn.
    /// </summary>
    public async Task<DiskCleanupProposalDto> ApproveAndExecuteAsync(
        Guid proposalId,
        List<string>? selectedTargetKeys,
        ClaimsPrincipal? user,
        string actorRole,
        string? fallbackUserId,
        CancellationToken ct)
    {
        var proposal = await GetProposalAsync(proposalId)
            ?? throw new KeyNotFoundException("Không tìm thấy đề xuất dọn dẹp ổ cứng.");

        // Chặn thực thi lặp lại nếu đề xuất đã được xử lý (Approved / Completed / Rejected)
        if (!string.Equals(proposal.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Đề xuất hiện ở trạng thái '{proposal.Status}', không thể phê duyệt lại.");

        if (!_connections.TryGetConnection(proposal.AgentId, out var conn) || conn is null)
            throw new InvalidOperationException("Agent hiện không còn trực tuyến để thực thi dọn dẹp.");

        // Nếu người dùng không truyền danh sách con cụ thể thì mặc định chọn tất cả mục có rác từ bản Dry-run
        var approvedKeys = (selectedTargetKeys is { Count: > 0 }
                ? selectedTargetKeys
                : proposal.Targets.Where(t => t.Exists && t.ReclaimableBytes > 0).Select(t => t.TargetKey))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (approvedKeys.Count == 0)
            throw new InvalidOperationException("Không có thư mục rác hợp lệ nào được chọn để dọn dẹp.");

        var approver = user.GetUserId(fallbackUserId);
        var approvedAt = DateTime.UtcNow;
        var executionId = proposalId.ToString("N");
        var tcs = new TaskCompletionSource<DiskCleanupExecuteResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Giữ trạng thái PendingApproval trong lúc đợi Agent; tránh bị kẹt "Approved" nếu gửi SignalR hoặc timeout lỗi.
        if (!_pendingExecutions.TryAdd(executionId, tcs))
            throw new InvalidOperationException("Đề xuất đang được thực thi, vui lòng chờ.");

        try
        {
            await _agentHubContext.Clients.Client(conn.ConnectionId)
                .SendAsync("ExecuteDiskCleanup", new DiskCleanupExecuteRequest
                {
                    ExecutionId = executionId,
                    ApprovedTargetKeys = approvedKeys
                }, ct);

            // Giới hạn tối đa 60 giây cho thao tác xóa tệp rác trên Agent
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));
            DiskCleanupExecuteResult execResult;
            try
            {
                execResult = await tcs.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new InvalidOperationException("Hết thời gian chờ kết quả dọn Disk từ Agent.");
            }

            var completedAt = DateTime.UtcNow;
            proposal.Status = execResult.Success ? "Completed" : "Failed";
            proposal.ApprovedBy = approver;
            proposal.ApprovedAtUtc = approvedAt;
            proposal.DiskFreeBytesBefore = execResult.DiskFreeBytesBefore;
            proposal.DiskFreeBytesAfter = execResult.DiskFreeBytesAfter;
            proposal.ActualReclaimBytes = execResult.ActualReclaimBytes;
            proposal.SummaryMessage = execResult.Message;

            await PersistProposalExecutedAsync(proposal, approvedAt, completedAt);
            await _auditHistory.RecordAuditOnlyAsync(
                user, actorRole, "DiskCleanupApprovedAndExecuted", "DiskCleanupProposal", executionId,
                correlationId: executionId,
                outcome: execResult.Success ? "Success" : "Failed",
                details: new
                {
                    proposalId,
                    agentId = proposal.AgentId,
                    approvedKeys,
                    actualReclaimBytes = execResult.ActualReclaimBytes,
                    deletedFiles = execResult.DeletedFileCount
                },
                fallbackUserId: fallbackUserId);

            return proposal;
        }
        finally
        {
            _pendingExecutions.TryRemove(executionId, out _);
        }
    }

    /// <summary>
    /// Nhận báo cáo kết quả dọn dẹp thực tế từ AgentHubService.
    /// </summary>
    public void CompleteExecution(string agentId, DiskCleanupExecuteResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.ExecutionId)
            && _pendingExecutions.TryGetValue(result.ExecutionId, out var tcs))
        {
            result.AgentId = agentId;
            tcs.TrySetResult(result);
        }
    }

    /// <summary>
    /// Pha 2 HITL (nhánh từ chối): Quản trị viên hủy bỏ đề xuất sau khi xem Dry-run, không xóa bất kỳ tệp nào.
    /// </summary>
    public async Task<DiskCleanupProposalDto> RejectProposalAsync(
        Guid proposalId,
        string? reason,
        ClaimsPrincipal? user,
        string actorRole,
        string? fallbackUserId)
    {
        if (_pendingExecutions.ContainsKey(proposalId.ToString("N")))
            throw new InvalidOperationException("Đề xuất đang được thực thi, không thể từ chối lúc này.");

        var proposal = await GetProposalAsync(proposalId)
            ?? throw new KeyNotFoundException("Không tìm thấy đề xuất dọn dẹp ổ cứng.");

        if (!string.Equals(proposal.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Đề xuất hiện ở trạng thái '{proposal.Status}'.");

        var rejector = user.GetUserId(fallbackUserId);
        proposal.Status = "Rejected";
        proposal.RejectedReason = string.IsNullOrWhiteSpace(reason)
            ? "Quản trị viên từ chối thao tác dọn dẹp."
            : reason.Trim();

        await PersistProposalRejectedAsync(proposalId, rejector, proposal.RejectedReason);
        await _auditHistory.RecordAuditOnlyAsync(
            user, actorRole, "DiskCleanupRejected", "DiskCleanupProposal", proposalId.ToString("N"),
            correlationId: proposalId.ToString("N"),
            details: new { proposalId, agentId = proposal.AgentId, reason = proposal.RejectedReason },
            fallbackUserId: fallbackUserId);

        return proposal;
    }

    public async Task<List<DiskCleanupProposalDto>> GetProposalsAsync(
        string? agentId = null,
        string? status = null,
        int limit = 50,
        CancellationToken ct = default)
    {
        var max = Math.Clamp(limit, 1, 100);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<NetOpsDbContext>();
            if (db is not null)
            {
                var query = db.DiskCleanupProposals.AsNoTracking();
                if (!string.IsNullOrWhiteSpace(agentId))
                    query = query.Where(x => x.AgentId == agentId.Trim());
                if (!string.IsNullOrWhiteSpace(status))
                    query = query.Where(x => x.Status == status);

                var rows = await query.OrderByDescending(x => x.CreatedAtUtc).Take(max).ToListAsync(ct);
                return rows.Select(MapToDto).ToList();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không đọc được danh sách DiskCleanupProposal từ DB, dùng bộ nhớ tạm.");
        }

        IEnumerable<DiskCleanupProposalDto> mem = _memoryProposals.Values;
        if (!string.IsNullOrWhiteSpace(agentId))
            mem = mem.Where(x => string.Equals(x.AgentId, agentId.Trim(), StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(status))
            mem = mem.Where(x => string.Equals(x.Status, status, StringComparison.OrdinalIgnoreCase));
        return mem.OrderByDescending(x => x.CreatedAtUtc).Take(max).ToList();
    }

    private async Task<DiskCleanupProposalDto?> GetProposalAsync(Guid proposalId)
    {
        if (_memoryProposals.TryGetValue(proposalId, out var cached))
            return cached;

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<NetOpsDbContext>();
            if (db is null) return null;

            var entity = await db.DiskCleanupProposals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == proposalId);
            if (entity is null) return null;

            var dto = MapToDto(entity);
            _memoryProposals[proposalId] = dto;
            return dto;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không đọc được DiskCleanupProposal {ProposalId} từ DB.", proposalId);
            return null;
        }
    }

    private static DiskCleanupProposalDto MapToDto(DiskCleanupProposalEntity entity) => new()
    {
        ProposalId = entity.Id,
        AgentId = entity.AgentId,
        Status = entity.Status,
        DiskFreeBytesBefore = entity.DiskFreeBytesBefore,
        DiskFreeBytesAfter = entity.DiskFreeBytesAfter,
        EstimatedReclaimBytes = entity.EstimatedReclaimBytes,
        ActualReclaimBytes = entity.ActualReclaimBytes,
        Targets = JsonSerializer.Deserialize<List<DiskCleanupTargetDto>>(entity.DryRunTargetsJson) ?? new(),
        CreatedAtUtc = entity.CreatedAtUtc,
        ApprovedBy = entity.ApprovedBy,
        ApprovedAtUtc = entity.ApprovedAtUtc,
        RejectedReason = entity.RejectedReason
    };

    private async Task PersistProposalCreatedAsync(DiskCleanupProposalDto dto, DateTime now)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<NetOpsDbContext>();
            if (db is null) return;

            db.DiskCleanupProposals.Add(new DiskCleanupProposalEntity
            {
                Id = dto.ProposalId,
                AgentId = dto.AgentId,
                Status = dto.Status,
                DiskFreeBytesBefore = dto.DiskFreeBytesBefore,
                EstimatedReclaimBytes = dto.EstimatedReclaimBytes,
                DryRunTargetsJson = JsonSerializer.Serialize(dto.Targets),
                ProposedRunAtUtc = now,
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Bỏ qua lưu DiskCleanupProposal vào DB (chạy chế độ bộ nhớ).");
        }
    }

    private async Task PersistProposalExecutedAsync(DiskCleanupProposalDto dto, DateTime approvedAt, DateTime completedAt)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<NetOpsDbContext>();
            if (db is null) return;

            var entity = await db.DiskCleanupProposals.FirstOrDefaultAsync(x => x.Id == dto.ProposalId);
            if (entity is null) return;

            entity.Status = dto.Status;
            entity.ApprovedBy = dto.ApprovedBy;
            entity.ApprovedAtUtc = approvedAt;
            entity.ApprovedRunAtUtc = approvedAt;
            entity.ExecutedAtUtc = approvedAt;
            entity.CompletedAtUtc = completedAt;
            entity.DiskFreeBytesBefore = dto.DiskFreeBytesBefore;
            entity.DiskFreeBytesAfter = dto.DiskFreeBytesAfter;
            entity.ActualReclaimBytes = dto.ActualReclaimBytes;
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không cập nhật được trạng thái thực thi DiskCleanupProposal {ProposalId}.", dto.ProposalId);
        }
    }

    private async Task PersistProposalRejectedAsync(Guid proposalId, string rejector, string reason)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<NetOpsDbContext>();
            if (db is null) return;

            var entity = await db.DiskCleanupProposals.FirstOrDefaultAsync(x => x.Id == proposalId);
            if (entity is null) return;

            entity.Status = "Rejected";
            entity.RejectedBy = rejector;
            entity.RejectedReason = reason;
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không cập nhật được trạng thái từ chối DiskCleanupProposal {ProposalId}.", proposalId);
        }
    }
}
