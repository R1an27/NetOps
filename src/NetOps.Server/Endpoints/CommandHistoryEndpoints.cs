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
                .Select(x => new CommandExecutionDto(
                    x.CommandId, x.AgentId, x.ExecutionChannel, x.CommandText, x.NormalizedCommand,
                    x.OsPlatform, x.RequestedByUserId, x.RequestedByUsername, x.Status, x.ExitCode,
                    x.TimeoutSeconds, x.OutputBytes, x.IsOutputTruncated, x.CreatedAtUtc, x.StartedAtUtc, x.CompletedAtUtc))
                .ToListAsync(ct);

            return Results.Ok(new PagedResultDto<CommandExecutionDto>(items, page, pageSize, totalCount));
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

            return Results.Ok(new CommandExecutionDto(
                x.CommandId, x.AgentId, x.ExecutionChannel, x.CommandText, x.NormalizedCommand,
                x.OsPlatform, x.RequestedByUserId, x.RequestedByUsername, x.Status, x.ExitCode,
                x.TimeoutSeconds, x.OutputBytes, x.IsOutputTruncated, x.CreatedAtUtc, x.StartedAtUtc, x.CompletedAtUtc,
                x.OutputText, x.ErrorOutputText));
        }).WithName("GetCommandDetail");

        group.MapGet("/top", (
            ClaimsPrincipal user, IAuthorizationService auth, [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? os, string? agentId, int limit = 10, CancellationToken ct = default) =>
            QueryTopAsync(dbFactory!, user, auth, os, agentId, queryText: null, limit, maxLimit: 50, ct))
            .WithName("GetTopCommands");

        group.MapGet("/autocomplete", (
            ClaimsPrincipal user, IAuthorizationService auth, [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? q, string? os, string? agentId, int limit = 10, CancellationToken ct = default) =>
            QueryTopAsync(dbFactory!, user, auth, os, agentId, queryText: q, limit, maxLimit: 20, ct))
            .WithName("GetCommandAutocomplete");

        return app;
    }

    internal static async ValueTask<object?> RequireDbFilter(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next) =>
        ctx.HttpContext.RequestServices.GetService<IDbContextFactory<NetOpsDbContext>>() is null
            ? Results.Problem("PostgreSQL persistence chưa được cấu hình.", "Chưa cấu hình ConnectionStrings:netopsdb.", StatusCodes.Status503ServiceUnavailable)
            : await next(ctx);

    internal static string? NormalizeExact(string? input, params string[] allowedValues)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var trimmed = input.Trim();
        return string.Equals(trimmed, "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : Array.Find(allowedValues, c => string.Equals(c, trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    private static async Task<IResult> QueryTopAsync(
        IDbContextFactory<NetOpsDbContext> dbFactory, ClaimsPrincipal user, IAuthorizationService auth,
        string? os, string? agentId, string? queryText, int limit, int maxLimit, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = (await BuildScopedQueryAsync(db, user, auth, agentId, os, requestedByUserId: null))
            .Where(x => x.NormalizedCommand != string.Empty);

        var term = string.IsNullOrWhiteSpace(queryText) ? string.Empty : CommandHistoryService.NormalizeCommand(queryText).ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(x => x.NormalizedCommand.ToLower().Contains(term));

        var grouped = await query
            .GroupBy(x => new { x.OsPlatform, x.NormalizedCommand })
            .Select(g => new TopCommandDto(
                g.Key.NormalizedCommand,
                g.Key.OsPlatform,
                g.Count(),
                g.Sum(x => x.Status == "Completed" ? 1 : 0),
                g.Max(x => x.CreatedAtUtc)))
            .ToListAsync(ct);

        var result = grouped
            .OrderBy(x => string.IsNullOrEmpty(term) || x.NormalizedCommand.StartsWith(term, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(x => x.ExecutionCount)
            .ThenByDescending(x => x.LastUsedAtUtc)
            .Take(Math.Clamp(limit, 1, maxLimit))
            .ToList();

        return Results.Ok(result);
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
}
