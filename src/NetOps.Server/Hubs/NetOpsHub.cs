using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using NetOps.Server.Data;
using NetOps.Server.Endpoints;
using NetOps.Server.Services;
using NetOps.Shared;
using NetOps.Shared.Messages;

namespace NetOps.Server.Hubs;

public class NetOpsHub : Hub
{
    private static readonly Uri CommandQueueUri = new("queue:agent-commands-queue");

    private readonly AgentConnectionManager _connections;
    private readonly IHubContext<AgentHubService> _agentHubContext;
    private readonly ISendEndpointProvider _sendEndpointProvider;
    private readonly CommandHistoryService _commandHistory;
    private readonly IAuthorizationService _auth;
    private readonly ILogger<NetOpsHub> _logger;

    // [BỔ SUNG - CK07] Bộ điều phối quy trình quét Dry-run và dọn rác ổ cứng an toàn theo chuẩn HITL Runbook
    private readonly DiskCleanupCoordinator _diskCleanup;

    public NetOpsHub(
        AgentConnectionManager connections,
        IHubContext<AgentHubService> agentHubContext,
        ISendEndpointProvider sendEndpointProvider,
        CommandHistoryService commandHistory,
        IAuthorizationService auth,
        DiskCleanupCoordinator diskCleanup, // [BỔ SUNG - CK07] Tiêm dịch vụ điều phối HITL Runbook
        ILogger<NetOpsHub> logger)
    {
        _connections = connections;
        _agentHubContext = agentHubContext;
        _sendEndpointProvider = sendEndpointProvider;
        _commandHistory = commandHistory;
        _auth = auth;
        _diskCleanup = diskCleanup; // [BỔ SUNG - CK07] Gán vào biến thành viên
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        // Từ chối kết nối chưa xác định được danh tính người dùng từ token.
        if (string.IsNullOrWhiteSpace(Context.UserIdentifier))
        {
            Context.Abort();
            return;
        }

        if (Context.User is not null && (await _auth.AuthorizeAsync(Context.User, "ReadMetrics")).Succeeded)
            await Groups.AddToGroupAsync(Context.ConnectionId, AlertEndpoints.DesktopAlertGroup);

        await base.OnConnectedAsync();
    }

    // Bắt buộc người gọi phải có ít nhất 1 trong 3 role NetOps (Admin / Operator / Viewer) mới xem được danh sách Agent.
    // Nếu bỏ dòng này, tài khoản mới đăng ký chưa được cấp role vẫn có thể gọi GetAgents() vì Hub chỉ yêu cầu đã đăng nhập.
    [Authorize(Policy = "ReadMetrics")]
    public List<AgentSummary> GetAgents()
    {
        return _connections.GetAgents();
    }

    [Authorize(Policy = "RunCommands")]
    public async Task<SubmitCommandResponse> SubmitCommand(SubmitCommandRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.AgentId))
            throw new HubException("AgentId không được để trống.");

        if (string.IsNullOrWhiteSpace(request.CommandText))
            throw new HubException("Nội dung lệnh không được để trống.");

        if (request.TimeoutSeconds is < 1 or > 3600)
            throw new HubException("TimeoutSeconds phải nằm trong khoảng 1–3600.");

        if (string.IsNullOrWhiteSpace(Context.UserIdentifier))
            throw new HubException("Không tìm thấy định danh người gửi lệnh.");

        var agentId = request.AgentId.Trim();
        var userId = Context.User.GetUserId(Context.UserIdentifier);
        var actorRole = await _auth.ResolveRunRoleAsync(Context.User);

        // Lá chắn CK08: chặn lệnh phá hủy hệ thống/ổ đĩa trước khi kiểm tra kết nối hay xếp hàng xuống Agent.
        if (CommandGuard.GetBlockedReason(request.CommandText) is { } blockedReason)
        {
            await _commandHistory.RecordAuditOnlyAsync(
                Context.User, actorRole, "CommandBlocked", "Agent", agentId,
                outcome: "Blocked",
                details: new
                {
                    reason = blockedReason,
                    command = AuditDbExtensions.Truncate(
                        CommandHistoryService.NormalizeCommand(request.CommandText), 512, string.Empty)
                },
                fallbackUserId: Context.UserIdentifier);
            _logger.LogWarning("Đã chặn lệnh nguy hiểm gửi tới Agent {AgentId} bởi {UserId}: {Reason}",
                agentId, userId, blockedReason);
            throw new HubException($"Lệnh bị chặn bởi CommandGuard: {blockedReason}");
        }

        if (!_connections.TryGetConnection(agentId, out var connection) || connection is null)
            throw new HubException("Không tìm thấy kết nối của Agent.");

        // Lưu tuyến trả kết quả vào RAM (IMemoryCache): "command:<CommandId>" -> (DesktopConnectionId, AgentId).
        // Phân biệt rõ:
        // - RabbitMQ (bên dưới) giữ NỘI DUNG LỆNH để xếp hàng gửi xuống Agent.
        // - IMemoryCache (dòng này) giữ cả ĐỊA CHỈ DESKTOP nhận output lẫn AGENT ĐƯỢC GIAO LỆNH,
        //   giúp AgentHubService vừa trả output về đúng cửa sổ Desktop vừa chặn Agent khác gửi output mạo danh.
        // Phải lưu TRƯỚC khi đẩy vào RabbitMQ phòng trường hợp Agent chạy quá nhanh trả kết quả về ngay lập tức.
        // Đặt thời hạn tự xóa (TTL) = TimeoutSeconds + 60 giây dự phòng:
        //   - Đủ dài để không bao giờ bị xóa nhầm khi lệnh hợp lệ còn đang chạy.
        //   - Đảm bảo tự dọn sạch RAM nếu Agent sập nguồn/mất mạng giữa chừng mà không kịp gửi gói IsCompleted = true.
        var commandId = Guid.NewGuid().ToString("N");
        var route = _commandHistory.RegisterRoute(
            commandId, connection, Context.ConnectionId, userId, TimeSpan.FromSeconds(request.TimeoutSeconds + 60));

        await _commandHistory.RecordSubmittedAsync(
            commandId, agentId, request.CommandText, request.TimeoutSeconds,
            Context.User, actorRole, Context.UserIdentifier, connection.Info, Context.ConnectionAborted);

        var message = new RunCommandMessage
        {
            AgentId = agentId,
            CommandId = commandId,
            CommandText = request.CommandText,
            TimeoutSeconds = request.TimeoutSeconds
        };

        try
        {
            var endpoint = await _sendEndpointProvider.GetSendEndpoint(CommandQueueUri);
            await endpoint.Send(message, Context.ConnectionAborted);
        }
        catch (OperationCanceledException) when (Context.ConnectionAborted.IsCancellationRequested)
        {
            await _commandHistory.FinishCommandAsync(commandId, agentId, "Cancelled", -2, "Kết nối Desktop đã hủy khi gửi lệnh.", isError: true, CancellationToken.None, route, connection);
            throw;
        }
        catch (Exception ex)
        {
            await _commandHistory.FinishCommandAsync(commandId, agentId, "Failed", -1, ex.Message, isError: true, CancellationToken.None, route, connection);
            await _commandHistory.RecordAuditOnlyAsync(
                Context.User, actorRole, "CommandQueueFailed", "Agent", agentId,
                correlationId: commandId, outcome: "Failed", details: new { commandId, error = ex.GetType().Name },
                fallbackUserId: Context.UserIdentifier);
            _logger.LogError(ex, "Lỗi gửi lệnh {CommandId} vào RabbitMQ.", commandId);
            throw new HubException("Không xác nhận được việc gửi lệnh vào hàng đợi.");
        }

        return new SubmitCommandResponse { CommandId = commandId };
    }

    // [BỔ SUNG - CK03] Nút dừng khẩn cấp lệnh đang treo: gửi trực tiếp tín hiệu ngắt tiến trình xuống Agent
    [Authorize(Policy = "RunCommands")]
    public async Task StopCommand(string? agentId, string? commandId)
    {
        if (string.IsNullOrWhiteSpace(agentId))
            throw new HubException("AgentId không được để trống.");

        if (string.IsNullOrWhiteSpace(commandId))
            throw new HubException("CommandId không được để trống.");

        var trimmedAgentId = agentId.Trim();
        var trimmedCommandId = commandId.Trim();

        // Đối chiếu tuyến lệnh trong CommandHistoryService để đảm bảo CommandId thuộc đúng Agent này và chưa hoàn tất
        if (!_commandHistory.TryGetRoute(trimmedCommandId, out var route) || route is null)
            throw new HubException("Lệnh đã kết thúc hoặc không còn tồn tại trên hệ thống.");

        if (!string.Equals(route.AgentId, trimmedAgentId, StringComparison.Ordinal))
            throw new HubException("CommandId không khớp với Agent được chỉ định.");

        var userId = Context.User.GetUserId(Context.UserIdentifier);
        if (!await _auth.IsAdminAsync(Context.User)
            && !string.IsNullOrEmpty(route.RequestedByUserId)
            && !string.Equals(route.RequestedByUserId, userId, StringComparison.Ordinal))
        {
            throw new HubException("Bạn không có quyền dừng lệnh của người dùng khác.");
        }

        if (!_connections.TryGetConnection(trimmedAgentId, out var connection) || connection is null)
            throw new HubException("Agent hiện không còn trực tuyến.");

        _logger.LogWarning("Người dùng {User} yêu cầu dừng khẩn cấp lệnh {CommandId} trên Agent {AgentId}.",
            Context.UserIdentifier, trimmedCommandId, trimmedAgentId);

        await _agentHubContext.Clients
            .Client(connection.ConnectionId)
            .SendAsync("CancelCommand", new CancelCommandRequest
            {
                CommandId = trimmedCommandId,
                Reason = "Quản trị viên đã bấm nút Stop dừng khẩn cấp."
            }, Context.ConnectionAborted);

        route.MarkStopRequested();
        var actorRole = await _auth.ResolveRunRoleAsync(Context.User);
        await _commandHistory.RecordAuditOnlyAsync(
            Context.User, actorRole, "CommandStopRequested", "Command", trimmedCommandId,
            correlationId: trimmedCommandId, details: new { agentId = trimmedAgentId }, fallbackUserId: Context.UserIdentifier);
    }

    /// <summary>
    /// [BỔ SUNG - CK07] Bước 1 HITL: Giao diện Desktop gọi để yêu cầu Agent quét xem trước (Dry-run)
    /// các thư mục rác nằm trong danh sách whitelist. Tạo bản đề xuất ở trạng thái PendingApproval.
    /// </summary>
    [Authorize(Policy = "RunCommands")]
    public async Task<DiskCleanupProposalDto> RequestDiskCleanupDryRun(string? agentId, bool includeSystemTemp = true)
    {
        if (string.IsNullOrWhiteSpace(agentId))
            throw new HubException("AgentId không được để trống.");

        // Lấy vai trò hiện tại của người vận hành (NetOpsAdmin / NetOpsOperator) để ghi vết AuditLog
        var actorRole = await _auth.ResolveRunRoleAsync(Context.User);
        try
        {
            return await _diskCleanup.RequestDryRunScanAsync(
                agentId.Trim(),
                includeSystemTemp,
                Context.User,
                actorRole,
                Context.UserIdentifier,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is not HubException)
        {
            throw new HubException(ex.Message);
        }
    }

    /// <summary>
    /// [BỔ SUNG - CK07] Bước 2 HITL (Nhánh phê duyệt): Quản trị viên xác nhận cho phép xóa các thư mục rác
    /// đã xem trước. Server chuyển trạng thái sang Approved và ra lệnh cho Agent thực thi dọn dẹp.
    /// </summary>
    [Authorize(Policy = "RunCommands")]
    public async Task<DiskCleanupProposalDto> ApproveDiskCleanupProposal(Guid proposalId, List<string>? selectedTargetKeys = null)
    {
        var actorRole = await _auth.ResolveRunRoleAsync(Context.User);
        try
        {
            return await _diskCleanup.ApproveAndExecuteAsync(
                proposalId,
                selectedTargetKeys,
                Context.User,
                actorRole,
                Context.UserIdentifier,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is not HubException)
        {
            throw new HubException(ex.Message);
        }
    }

    /// <summary>
    /// [BỔ SUNG - CK07] Bước 2 HITL (Nhánh từ chối): Quản trị viên hủy đề xuất dọn dẹp sau khi xem Dry-run,
    /// cập nhật trạng thái Rejected và lưu lý do vào nhật ký kiểm toán.
    /// </summary>
    [Authorize(Policy = "RunCommands")]
    public async Task<DiskCleanupProposalDto> RejectDiskCleanupProposal(Guid proposalId, string? reason = null)
    {
        var actorRole = await _auth.ResolveRunRoleAsync(Context.User);
        try
        {
            return await _diskCleanup.RejectProposalAsync(
                proposalId,
                reason,
                Context.User,
                actorRole,
                Context.UserIdentifier);
        }
        catch (Exception ex) when (ex is not HubException)
        {
            throw new HubException(ex.Message);
        }
    }
}