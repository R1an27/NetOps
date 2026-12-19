using System.Net;
using Microsoft.AspNetCore.SignalR;
using NetOps.Server.Data;
using NetOps.Server.Hubs;
using NetOps.Shared;

namespace NetOps.Server.Services;

public class AgentHubService : Hub
{
    private readonly AgentConnectionManager _connectionManager;
    private readonly IAgentRegistryStore _agentRegistryStore;
    private readonly IHubContext<NetOpsHub> _desktopHubContext;
    private readonly CommandHistoryService _commandHistory;
    private readonly ILogger<AgentHubService> _logger;
    // [BỔ SUNG - CK07] Bộ điều phối nhận kết quả quét Dry-run và kết quả dọn rác thực tế từ Agent
    private readonly DiskCleanupCoordinator _diskCleanupCoordinator;

    private readonly LogIngestionService _logIngestionService;
    public AgentHubService(
        AgentConnectionManager connectionManager,
        IAgentRegistryStore agentRegistryStore,
        IHubContext<NetOpsHub> desktopHubContext,
        CommandHistoryService commandHistory,
        DiskCleanupCoordinator diskCleanupCoordinator, // [BỔ SUNG - CK07] Tiêm dịch vụ điều phối HITL Runbook
        LogIngestionService logIngestionService,
        ILogger<AgentHubService> logger)
    {
        _connectionManager = connectionManager;
        _agentRegistryStore = agentRegistryStore;
        _desktopHubContext = desktopHubContext;
        _commandHistory = commandHistory;
        _diskCleanupCoordinator = diskCleanupCoordinator; // [BỔ SUNG - CK07] Gán vào biến thành viên
        _logIngestionService = logIngestionService;
        _logger = logger;
    }
    /// <summary>
    /// [BỔ SUNG - CK09] Nhận batch log WARN/ERROR và log đăng nhập SSH từ Agent.
    /// </summary>
    public async Task SubmitAgentLogs(SubmitAgentLogsRequest? request)
    {
        if (request is null
            || Context.Items["AgentId"] is not string agentId
            || (!string.IsNullOrWhiteSpace(request.AgentId) && request.AgentId != agentId)
            || !_connectionManager.TryGetConnection(agentId, out var active)
            || active?.ConnectionId != Context.ConnectionId)
        {
            throw new HubException("Phiên Agent không hợp lệ hoặc đã hết hiệu lực.");
        }

        await _logIngestionService.IngestAsync(agentId, request.Entries, Context.ConnectionAborted);
    }

    public async Task<RegisterAgentResponse> Register(RegisterAgentRequest? info)
    {
        if (info is null
            || string.IsNullOrWhiteSpace(info.AgentId) || info.AgentId.Length > 128
            || string.IsNullOrWhiteSpace(info.Hostname) || info.Hostname.Length > 253
            || string.IsNullOrWhiteSpace(info.OsDescription) || info.OsDescription.Length > 512
            || !IPAddress.TryParse(info.IpAddress, out _)
            || info.CpuCores <= 0 || info.TotalMemoryBytes <= 0)
        {
            throw new HubException("Thong tin dang ky Agent khong hop le.");
        }

        // AgentId trong yêu cầu do máy tự gửi. client_id trong token đã được Keycloak ký.
        // So sánh trước khi ghi vào danh bạ để mỗi máy chỉ có thể cập nhật kết nối của chính mình.
        if (info.AgentId != Context.User?.FindFirst("client_id")?.Value)
        {
            throw new HubException("AgentId phải trùng với Client ID đã cấp cho máy này.");
        }

        await _agentRegistryStore.UpsertAsync(info, DateTime.UtcNow, Context.ConnectionAborted);
        Context.Items["AgentConnection"] = _connectionManager.Register(Context.ConnectionId, info);
        Context.Items["AgentId"] = info.AgentId;
        return new RegisterAgentResponse { Success = true, Message = "Server da nhan dang ky thanh cong!" };
    }

    public void Heartbeat(HeartbeatMessage? heartbeat)
    {
        if (heartbeat is null
            || Context.Items["AgentId"] is not string agentId
            || heartbeat.AgentId != agentId
            || !_connectionManager.UpdateHeartbeat(agentId, Context.ConnectionId, SanitizeMetrics(heartbeat)))
        {
            throw new HubException("Agent chua dang ky hoac phien ket noi da het hieu luc.");
        }

        _logger.LogInformation("Nhan Heartbeat tu {AgentId}: CPU {CpuUsagePercent}%, RAM {MemoryUsedMb} MB.",
            agentId, heartbeat.CpuUsagePercent, heartbeat.MemoryUsedBytes / (1024 * 1024));
    }

    private static HeartbeatMessage SanitizeMetrics(HeartbeatMessage heartbeat)
    {
        heartbeat.CpuUsagePercent = double.IsFinite(heartbeat.CpuUsagePercent)
            ? Math.Clamp(heartbeat.CpuUsagePercent, 0, 100)
            : 0;
        heartbeat.MemoryUsedBytes = Math.Max(0, heartbeat.MemoryUsedBytes);
        heartbeat.DiskFreeBytes = Math.Max(0, heartbeat.DiskFreeBytes);
        // CK02: Xử lý lỗi NaN khi Prometheus thiếu mẫu đo
        heartbeat.NetworkRxKbps = double.IsFinite(heartbeat.NetworkRxKbps)
    ? Math.Max(0, heartbeat.NetworkRxKbps) : 0;
        heartbeat.NetworkTxKbps = double.IsFinite(heartbeat.NetworkTxKbps)
            ? Math.Max(0, heartbeat.NetworkTxKbps) : 0;
        return heartbeat;
    }

    public async Task SendCommandOutput(CommandOutput? output)
    {
        if (output is null
            || string.IsNullOrWhiteSpace(output.CommandId)
            || Context.Items["AgentId"] is not string agentId
            || !_connectionManager.TryGetConnection(agentId, out var active)
            || active?.ConnectionId != Context.ConnectionId)
        {
            throw new HubException("Agent chua dang ky hoac phien ket noi da het hieu luc.");
        }

        if (!string.IsNullOrWhiteSpace(output.AgentId) && output.AgentId != agentId)
        {
            throw new HubException("Khong duoc phep gia danh AgentId khac.");
        }

        output.AgentId = agentId;

        if (_commandHistory.TryGetRoute(output.CommandId, out var route) && route is not null)
        {
            // Ràng buộc CommandId <-> AgentId: chỉ đúng Agent đã được giao lệnh này mới được gửi output về Desktop.
            if (route.AgentId != agentId)
            {
                throw new HubException("Agent khong duoc phep gui ket qua cho lenh cua Agent khac.");
            }

            if (!string.IsNullOrWhiteSpace(route.DesktopConnectionId))
            {
                try
                {
                    await _desktopHubContext.Clients
                        .Client(route.DesktopConnectionId)
                        .SendAsync("CommandOutputReceived", output);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Khong gui duoc output lenh {CommandId} toi Desktop.", output.CommandId);
                }
            }

            if (!output.IsCompleted)
                route.AppendOutput(output.OutputLine, output.IsError);
        }

        if (output.IsCompleted)
        {
            await _commandHistory.FinishCommandAsync(output.CommandId, agentId, status: null, output.ExitCode,
                output.OutputLine, output.IsError, CancellationToken.None, route, active);
        }
    }
    /// <summary>
    /// [BỔ SUNG - CK07] Pha 1 (Dry-run): Agent gọi hàm này qua SignalR để trả về danh sách thư mục rác
    /// trong whitelist và dung lượng ước tính giải phóng (chưa xóa bất kỳ tệp nào).
    /// </summary>
    public void SubmitDiskCleanupScanResult(DiskCleanupScanResult? result)
    {
        // Xác thực phiên kết nối hiện tại đã đăng ký AgentId hợp lệ và khớp đúng ConnectionId đang hoạt động
        if (result is null
            || Context.Items["AgentId"] is not string agentId
            || !_connectionManager.TryGetConnection(agentId, out var active)
            || active?.ConnectionId != Context.ConnectionId)
        {
            throw new HubException("Phiên Agent không hợp lệ hoặc đã hết hiệu lực.");
        }

        // Đánh thức tác vụ đang chờ tại DiskCleanupCoordinator để trả bản đề xuất về giao diện Desktop
        _diskCleanupCoordinator.CompleteScan(agentId, result);
    }

    /// <summary>
    /// [BỔ SUNG - CK07] Pha 2 (HITL Execute): Agent gọi hàm này sau khi hoàn tất xóa các thư mục whitelist
    /// đã được quản trị viên phê duyệt, kèm số liệu dung lượng trống trước/sau khi dọn.
    /// </summary>
    public void SubmitDiskCleanupExecuteResult(DiskCleanupExecuteResult? result)
    {
        // Xác thực phiên kết nối hiện tại của Agent
        if (result is null
            || Context.Items["AgentId"] is not string agentId
            || !_connectionManager.TryGetConnection(agentId, out var active)
            || active?.ConnectionId != Context.ConnectionId)
        {
            throw new HubException("Phiên Agent không hợp lệ hoặc đã hết hiệu lực.");
        }

        // Cập nhật kết quả thực tế (MB giải phóng, số tệp đã xóa/bỏ qua) vào đề xuất HITL và ghi AuditLog
        _diskCleanupCoordinator.CompleteExecution(agentId, result);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items["AgentId"] is string agentId)
        {
            _connectionManager.Unregister(agentId, Context.ConnectionId);
            if (Context.Items["AgentConnection"] is AgentConnection conn)
                await _commandHistory.MarkConnectionDisconnectedAsync(conn, CancellationToken.None);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
