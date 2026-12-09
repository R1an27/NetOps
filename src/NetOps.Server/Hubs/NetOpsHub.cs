using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using NetOps.Server.Data;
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
    private readonly IMemoryCache _cache;
    private readonly CommandHistoryService _commandHistory;
    private readonly IAuthorizationService _auth;
    private readonly ILogger<NetOpsHub> _logger;

    public NetOpsHub(
        AgentConnectionManager connections,
        IHubContext<AgentHubService> agentHubContext,
        ISendEndpointProvider sendEndpointProvider,
        IMemoryCache cache,
        CommandHistoryService commandHistory,
        IAuthorizationService auth,
        ILogger<NetOpsHub> logger)
    {
        _connections = connections;
        _agentHubContext = agentHubContext;
        _sendEndpointProvider = sendEndpointProvider;
        _cache = cache;
        _commandHistory = commandHistory;
        _auth = auth;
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
            await Groups.AddToGroupAsync(Context.ConnectionId, AlertNotificationService.DesktopAlertGroup);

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
        var cacheKey = $"command:{commandId}";
        var userId = Context.User.GetUserId(Context.UserIdentifier);
        var actorRole = await _auth.ResolvePrimaryRoleAsync(Context.User);
        _cache.Set(cacheKey, new CommandRoute(Context.ConnectionId, agentId, userId), TimeSpan.FromSeconds(request.TimeoutSeconds + 60));

        await _commandHistory.RecordSubmittedAsync(
            commandId,
            agentId,
            connection.ConnectionId,
            request.CommandText,
            request.TimeoutSeconds,
            Context.User,
            actorRole,
            Context.UserIdentifier,
            connection.Info,
            Context.ConnectionAborted);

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
            _cache.Remove(cacheKey);
            await _commandHistory.FinishWithErrorAsync(commandId, agentId, "Cancelled", -2, "Kết nối Desktop đã hủy khi gửi lệnh.", CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            _cache.Remove(cacheKey);
            await _commandHistory.FinishWithErrorAsync(commandId, agentId, "Failed", -1, ex.Message, CancellationToken.None);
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

        // Đối chiếu tuyến lệnh trong cache để đảm bảo CommandId thuộc đúng Agent này và chưa hoàn tất
        var cacheKey = $"command:{trimmedCommandId}";
        if (!_cache.TryGetValue<CommandRoute>(cacheKey, out var route) || route is null)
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

        _commandHistory.MarkStopRequested(trimmedCommandId);
        var actorRole = await _auth.ResolvePrimaryRoleAsync(Context.User);
        await _commandHistory.RecordAuditOnlyAsync(
            Context.User, actorRole, "CommandStopRequested", "Command", trimmedCommandId,
            correlationId: trimmedCommandId, details: new { agentId = trimmedAgentId }, fallbackUserId: Context.UserIdentifier);
    }
}