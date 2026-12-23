using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Services;
using NetOps.Server.Services.Agentless;
using NetOps.Shared;
using Renci.SshNet.Common;

namespace NetOps.Server.Endpoints;

/// <summary>
/// [CK11] Các REST endpoint phục vụ quản trị SSH Agentless:
/// - POST /api/ssh/probe-host-key : lấy SHA-256 Host Key để Admin xác minh (TOFU)
/// - POST /api/ssh/execute        : chạy lệnh SSH có kiểm tra Host Key, CommandGuard và AuditLog
/// </summary>
public static class SshEndpoints
{
    public static IEndpointRouteBuilder MapSshEndpoints(this IEndpointRouteBuilder app)
    {
        // Bảo vệ toàn bộ nhóm /api/ssh bằng policy RunCommands (chỉ NetOpsAdmin và NetOpsOperator; Viewer bị chặn 403)
        var group = app.MapGroup("/api/ssh")
            .RequireAuthorization("RunCommands");

        // Endpoint 1: Dò Host Key SHA-256 của máy đích trước khi nhập/gửi mật khẩu
        group.MapPost("/probe-host-key", async (
            SshProbeHostKeyRequest request,
            SshCommandService sshService,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Host) || request.Host.Trim().Length > 253 || request.Host.Any(char.IsWhiteSpace))
                return Results.BadRequest(new { error = "Địa chỉ Host/IP không hợp lệ." });

            if (request.Port is < 1 or > 65535)
                return Results.BadRequest(new { error = "Cổng SSH phải nằm trong khoảng 1–65535." });

            try
            {
                var result = await sshService.ProbeHostKeyAsync(request.Host.Trim(), request.Port, ct);
                return Results.Ok(result);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.Problem(
                    title: "Không lấy được SSH Host Key",
                    detail: ex.Message,
                    statusCode: StatusCodes.Status502BadGateway);
            }
        }).WithName("ProbeSshHostKey");

        // Endpoint 2: Thực thi lệnh SSH có kiểm tra Host Key + CommandGuard (CK08) + AuditLog
        group.MapPost("/execute", async (
            SshExecuteCommandRequest request,
            ClaimsPrincipal user,
            IAuthorizationService auth,
            SshCommandService sshService,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            CancellationToken ct) =>
        {
            // 1. Kiểm tra hợp lệ đầu vào cơ bản
            if (string.IsNullOrWhiteSpace(request.Host) || request.Host.Trim().Length > 253 || request.Host.Any(char.IsWhiteSpace))
                return Results.BadRequest(new { error = "Địa chỉ Host/IP không hợp lệ." });

            if (request.Port is < 1 or > 65535)
                return Results.BadRequest(new { error = "Cổng SSH phải nằm trong khoảng 1–65535." });

            if (string.IsNullOrWhiteSpace(request.Username))
                return Results.BadRequest(new { error = "Username SSH không được để trống." });

            if (string.IsNullOrEmpty(request.Password) && string.IsNullOrWhiteSpace(request.PrivateKeyPem))
                return Results.BadRequest(new { error = "Cần nhập Password hoặc chọn file Private Key." });

            if (string.IsNullOrWhiteSpace(request.ExpectedHostKeyFingerprint))
                return Results.BadRequest(new { error = "Bắt buộc xác minh Host Key SHA-256 trước khi chạy lệnh SSH." });

            if (string.IsNullOrWhiteSpace(request.CommandText))
                return Results.BadRequest(new { error = "Nội dung lệnh không được để trống." });

            if (request.TimeoutSeconds is < 1 or > 300)
                return Results.BadRequest(new { error = "Timeout phải nằm trong khoảng 1–300 giây." });

            var host = request.Host.Trim();
            var username = request.Username.Trim();
            var targetId = $"{host}:{request.Port}";
            var commandId = $"ssh-{Guid.NewGuid():N}";
            var actorRole = await auth.ResolveRunRoleAsync(user);
            var normalizedCmd = CommandHistoryService.NormalizeCommand(request.CommandText);

            // 2. Lá chắn CK08: chặn các lệnh phá hủy hệ thống (rm -rf /, mkfs, dd of=/dev/...) trước khi mở kết nối SSH
            if (CommandGuard.GetBlockedReason(request.CommandText) is { } blockedReason)
            {
                await TryWriteAuditAsync(dbFactory, user, actorRole,
                    action: "SshCommandBlocked",
                    targetId: targetId,
                    correlationId: commandId,
                    outcome: "Blocked",
                    details: new { username, reason = blockedReason, command = normalizedCmd },
                    ct);

                return Results.BadRequest(new { error = $"Lệnh bị chặn bởi CommandGuard: {blockedReason}" });
            }

            // 3. Thực thi lệnh qua SshCommandService
            var sanitizedReq = request with { Host = host, Username = username };
            try
            {
                var response = await sshService.ExecuteCommandAsync(sanitizedReq, commandId, ct);

                // 4. Ghi vết vào bảng audit_logs (KHÔNG ghi password/private key!)
                // Vì máy SSH không cài Agent nên dùng TargetType = "SshHost" (không đụng khóa ngoại bảng agents)
                var outcome = response.TimedOut
                    ? "TimedOut"
                    : response.ExitCode == 0 ? "Succeeded" : "Failed";

                await TryWriteAuditAsync(dbFactory, user, actorRole,
                    action: "SshCommandExecuted",
                    targetId: targetId,
                    correlationId: commandId,
                    outcome: outcome,
                    details: new
                    {
                        username,
                        hostKeyFingerprint = response.HostKeyFingerprint,
                        command = normalizedCmd,
                        exitCode = response.ExitCode,
                        timedOut = response.TimedOut,
                        durationMs = response.DurationMs
                    },
                    ct);

                return Results.Ok(response);
            }
            catch (SshAuthenticationException ex)
            {
                await TryWriteAuditAsync(dbFactory, user, actorRole,
                    action: "SshCommandExecuted", targetId: targetId, correlationId: commandId, outcome: "AuthFailed",
                    details: new { username, command = normalizedCmd, error = "Authentication failed" }, ct);
                return Results.BadRequest(new { error = $"Sai tài khoản/mật khẩu hoặc Private Key SSH: {ex.Message}" });
            }
            catch (InvalidOperationException ex)
            {
                // Bao gồm cả trường hợp Host Key không khớp (nghi ngờ MITM)
                await TryWriteAuditAsync(dbFactory, user, actorRole,
                    action: "SshCommandExecuted", targetId: targetId, correlationId: commandId, outcome: "Rejected",
                    details: new { username, command = normalizedCmd, error = ex.Message }, ct);
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await TryWriteAuditAsync(dbFactory, user, actorRole,
                    action: "SshCommandExecuted", targetId: targetId, correlationId: commandId, outcome: "Failed",
                    details: new { username, command = normalizedCmd, error = ex.Message }, ct);
                return Results.Problem(
                    title: "Lỗi kết nối SSH Agentless",
                    detail: ex.Message,
                    statusCode: StatusCodes.Status502BadGateway);
            }
        }).WithName("ExecuteSshCommand");

        return app;
    }

    /// <summary>
    /// Ghi bản ghi vào bảng audit_logs nếu PostgreSQL đang được bật (bỏ qua êm nếu chạy offline không có DB).
    /// </summary>
    private static async Task TryWriteAuditAsync(
        IDbContextFactory<NetOpsDbContext>? dbFactory,
        ClaimsPrincipal user,
        string actorRole,
        string action,
        string targetId,
        string correlationId,
        string outcome,
        object details,
        CancellationToken ct)
    {
        if (dbFactory is null)
            return;

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.AddAuditLog(user, actorRole, action, targetType: "SshHost", targetId: targetId,
                correlationId: correlationId, outcome: outcome, details: details);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Không làm hỏng luồng trả kết quả nếu ghi audit gặp sự cố tạm thời
        }
    }
}
