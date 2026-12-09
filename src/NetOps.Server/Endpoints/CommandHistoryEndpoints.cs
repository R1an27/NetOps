using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Server.Services;
using NetOps.Shared;

namespace NetOps.Server.Endpoints;

/// <summary>
/// Các REST endpoint tối giản cho CK04 & CK05: lịch sử lệnh, output đối chiếu, Top lệnh và Autocomplete theo OS.
/// </summary>
public static class CommandHistoryEndpoints
{
    public static IEndpointRouteBuilder MapCommandHistoryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/commands")
            .RequireAuthorization("RunCommands")
            .AddEndpointFilter(RequireDbFilter);

        group.MapGet("/history", async (
            ClaimsPrincipal user, IAuthorizationService auth, [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? agentId, string? os, string? status, string? search, string? requestedByUserId,
            int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = await BuildScopedQueryAsync(db, user, auth, agentId, os, requestedByUserId);

            if (NormalizeExact(status, "Queued", "Running", "Completed", "Failed", "TimedOut", "Cancelled", "AgentOffline", "Interrupted") is { } st)
                query = query.Where(x => x.Status == st);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x =>
                    x.CommandText.ToLower().Contains(term)
                    || x.NormalizedCommand.ToLower().Contains(term)
                    || x.AgentId.ToLower().Contains(term));
            }

            var totalCount = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.CommandId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(x => new CommandExecutionSummaryDto(
                    x.CommandId, x.AgentId, x.ExecutionChannel, x.CommandText, x.NormalizedCommand,
                    x.OsPlatform, x.RequestedByUserId, x.RequestedByUsername, x.Status, x.ExitCode,
                    x.TimeoutSeconds, x.OutputBytes, x.IsOutputTruncated, x.CreatedAtUtc, x.StartedAtUtc, x.CompletedAtUtc))
                .ToListAsync(ct);

            return Results.Ok(new PagedResultDto<CommandExecutionSummaryDto>(items, page, pageSize, totalCount));
        }).WithName("GetCommandHistory");

        group.MapGet("/{commandId}", async (
            string commandId, ClaimsPrincipal user, IAuthorizationService auth,
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var x = await db.CommandExecutions.AsNoTracking().FirstOrDefaultAsync(e => e.CommandId == commandId, ct);
            if (x is null) return Results.NotFound();

            if (!await auth.IsAdminAsync(user) && x.RequestedByUserId != user.GetUserId())
                return Results.Forbid();

            return Results.Ok(new CommandExecutionDetailDto(
                x.CommandId, x.AgentId, x.ExecutionChannel, x.CommandText, x.NormalizedCommand,
                x.OsPlatform, x.RequestedByUserId, x.RequestedByUsername, x.Status, x.ExitCode,
                x.TimeoutSeconds, x.OutputText, x.ErrorOutputText, x.OutputBytes, x.IsOutputTruncated,
                x.CreatedAtUtc, x.StartedAtUtc, x.CompletedAtUtc));
        }).WithName("GetCommandDetail");

        group.MapGet("/top", async (
            ClaimsPrincipal user, IAuthorizationService auth, [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? os, string? agentId, int limit = 10, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = await BuildScopedQueryAsync(db, user, auth, agentId, os, requestedByUserId: null);
            var rows = await QueryGroupedStatsAsync(query, ct);

            var top = rows
                .OrderByDescending(x => x.ExecutionCount)
                .ThenByDescending(x => x.LastUsedAtUtc)
                .Take(Math.Clamp(limit, 1, 50))
                .Select(x => new TopCommandDto(x.NormalizedCommand, x.OsPlatform, x.ExecutionCount, x.SuccessCount, x.LastUsedAtUtc))
                .ToList();

            return Results.Ok(top);
        }).WithName("GetTopCommands");

        group.MapGet("/autocomplete", async (
            ClaimsPrincipal user, IAuthorizationService auth, [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? q, string? os, string? agentId, int limit = 10, CancellationToken ct = default) =>
        {
            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = await BuildScopedQueryAsync(db, user, auth, agentId, os, requestedByUserId: null);

            var term = string.IsNullOrWhiteSpace(q) ? string.Empty : CommandHistoryService.NormalizeCommand(q).ToLowerInvariant();
            if (!string.IsNullOrEmpty(term))
                query = query.Where(x => x.NormalizedCommand.ToLower().Contains(term));

            var rows = await QueryGroupedStatsAsync(query, ct);
            var suggestions = rows
                .OrderBy(x => string.IsNullOrEmpty(term) || x.NormalizedCommand.StartsWith(term, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenByDescending(x => x.ExecutionCount)
                .ThenByDescending(x => x.LastUsedAtUtc)
                .Take(Math.Clamp(limit, 1, 20))
                .Select(x => new CommandSuggestionDto(x.NormalizedCommand, x.NormalizedCommand, x.OsPlatform, x.ExecutionCount, x.LastUsedAtUtc))
                .ToList();

            return Results.Ok(suggestions);
        }).WithName("GetCommandAutocomplete");

        return app;
    }

    internal static async ValueTask<object?> RequireDbFilter(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        if (ctx.HttpContext.RequestServices.GetService<IDbContextFactory<NetOpsDbContext>>() is null)
        {
            return Results.Problem(
                title: "PostgreSQL persistence chưa được cấu hình.",
                detail: "Chưa cấu hình ConnectionStrings:netopsdb.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return await next(ctx);
    }

    internal static string? NormalizeExact(string? input, params string[] allowedValues)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var trimmed = input.Trim();
        if (string.Equals(trimmed, "All", StringComparison.OrdinalIgnoreCase)) return null;

        foreach (var candidate in allowedValues)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }

        return trimmed;
    }

    private static async Task<IQueryable<CommandExecutionEntity>> BuildScopedQueryAsync(
        NetOpsDbContext db, ClaimsPrincipal user, IAuthorizationService auth,
        string? agentId, string? os, string? requestedByUserId)
    {
        var query = db.CommandExecutions.AsNoTracking();

        if (!await auth.IsAdminAsync(user))
            query = query.Where(x => x.RequestedByUserId == user.GetUserId());
        else if (!string.IsNullOrWhiteSpace(requestedByUserId))
            query = query.Where(x => x.RequestedByUserId == requestedByUserId.Trim());

        if (!string.IsNullOrWhiteSpace(agentId))
            query = query.Where(x => x.AgentId == agentId.Trim());

        if (NormalizeExact(os, "Windows", "Linux", "macOS", "Unknown") is { } normalizedOs)
            query = query.Where(x => x.OsPlatform == normalizedOs);

        return query;
    }

    private sealed record GroupedCommandRow(string NormalizedCommand, string OsPlatform, int ExecutionCount, int SuccessCount, DateTime LastUsedAtUtc);

    private static Task<List<GroupedCommandRow>> QueryGroupedStatsAsync(IQueryable<CommandExecutionEntity> query, CancellationToken ct) =>
        query.Where(x => x.NormalizedCommand != string.Empty)
            .GroupBy(x => new { x.OsPlatform, x.NormalizedCommand })
            .Select(g => new GroupedCommandRow(
                g.Key.NormalizedCommand,
                g.Key.OsPlatform,
                g.Count(),
                g.Sum(x => x.Status == "Completed" ? 1 : 0),
                g.Max(x => x.CreatedAtUtc)))
            .ToListAsync(ct);
}
