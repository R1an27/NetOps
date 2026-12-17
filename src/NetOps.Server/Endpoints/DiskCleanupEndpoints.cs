using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using NetOps.Server.Data;
using NetOps.Server.Services;
using NetOps.Shared;

namespace NetOps.Server.Endpoints;

/// <summary>
/// 3 REST endpoints tối giản cho CK10: xem, duyệt chạy ngay và từ chối đề xuất dọn Disk.
/// </summary>
public static class DiskCleanupEndpoints
{
    public static IEndpointRouteBuilder MapDiskCleanupEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/disk-cleanup/proposals").RequireAuthorization("RunCommands");

        group.MapGet("/", (
            DiskCleanupCoordinator coordinator,
            string? agentId,
            string? status,
            int limit = 50,
            CancellationToken ct = default) =>
        {
            var normalized = CommandHistoryEndpoints.NormalizeExact(
                status, "PendingApproval", "Approved", "Completed", "Failed", "Rejected");
            return coordinator.GetProposalsAsync(agentId, normalized, limit, ct);
        });

        group.MapPost("/{id:guid}/approve", async (
            Guid id,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApproveDiskCleanupRequest? body,
            ClaimsPrincipal user,
            IAuthorizationService auth,
            DiskCleanupCoordinator coordinator,
            CancellationToken ct = default) =>
        {
            try
            {
                var role = await auth.ResolveRunRoleAsync(user);
                return Results.Ok(await coordinator.ApproveAndExecuteAsync(
                    id, body?.SelectedTargetKeys, user, role, user.GetUserId(), ct));
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        });

        group.MapPost("/{id:guid}/reject", async (
            Guid id,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RejectDiskCleanupRequest? body,
            ClaimsPrincipal user,
            IAuthorizationService auth,
            DiskCleanupCoordinator coordinator) =>
        {
            try
            {
                var role = await auth.ResolveRunRoleAsync(user);
                return Results.Ok(await coordinator.RejectProposalAsync(
                    id, body?.Reason, user, role, user.GetUserId()));
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        });

        return app;
    }
}
