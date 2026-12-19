using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Services;
using NetOps.Shared;

namespace NetOps.Server.Endpoints;

public static class LogEndpoints
{
    public static IEndpointRouteBuilder MapLogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/logs")
            .RequireAuthorization("ReadMetrics")
            .AddEndpointFilter(CommandHistoryEndpoints.RequireDbFilter);

        // 1. Tra cứu & lọc log đa máy có phân trang
        group.MapGet("/", async (
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? agentId,
            string? level,
            string? source,
            string? sourceIp,
            bool? isSshAuthFailure,
            string? search,
            DateTime? fromUtc,
            DateTime? toUtc,
            int page = 1,
            int pageSize = 50,
            CancellationToken ct = default) =>
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 200);

            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = db.AgentLogEntries.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(agentId))
                query = query.Where(x => x.AgentId == agentId.Trim());

            if (CommandHistoryEndpoints.NormalizeExact(level, "Warning", "Error", "Critical") is { } lvl)
                query = query.Where(x => x.Level == lvl);

            if (!string.IsNullOrWhiteSpace(source))
            {
                var src = source.Trim().ToLowerInvariant();
                query = query.Where(x => x.Source.ToLower().Contains(src));
            }

            if (!string.IsNullOrWhiteSpace(sourceIp))
                query = query.Where(x => x.SourceIp == sourceIp.Trim());

            if (isSshAuthFailure.HasValue)
                query = query.Where(x => x.IsSshAuthFailure == isSshAuthFailure.Value);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                query = query.Where(x =>
                    x.Message.ToLower().Contains(term)
                    || x.Source.ToLower().Contains(term)
                    || (x.SourceIp != null && x.SourceIp.Contains(term)));
            }

            if (fromUtc.HasValue)
                query = query.Where(x => x.OccurredAtUtc >= fromUtc.Value.ToUniversalTime());

            if (toUtc.HasValue)
                query = query.Where(x => x.OccurredAtUtc <= toUtc.Value.ToUniversalTime());

            var totalCount = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(x => x.OccurredAtUtc)
                .ThenByDescending(x => x.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(x => new AgentLogEntryDto(
                    x.Id, x.AgentId, x.Agent != null ? x.Agent.Hostname : null,
                    x.Source, x.Level, x.Message, x.SourceIp, x.IsSshAuthFailure,
                    x.OccurredAtUtc, x.IngestedAtUtc))
                .ToListAsync(ct);

            return Results.Ok(new PagedResultDto<AgentLogEntryDto>(items, page, pageSize, totalCount));
        }).WithName("GetAgentLogs");

        // 2. Danh sách các IP nghi vấn / bị đánh dấu brute-force SSH
        group.MapGet("/ssh-suspects", async (
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? agentId,
            int windowMinutes = 60,
            int threshold = LogIngestionService.DefaultFailureThreshold,
            CancellationToken ct = default) =>
        {
            windowMinutes = Math.Clamp(windowMinutes, 1, 24 * 60);
            threshold = Math.Clamp(threshold, 1, 100);
            var cutoff = DateTime.UtcNow.AddMinutes(-windowMinutes);

            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = db.AgentLogEntries.AsNoTracking()
                .Where(x => x.IsSshAuthFailure && x.SourceIp != null && x.OccurredAtUtc >= cutoff);

            if (!string.IsNullOrWhiteSpace(agentId))
                query = query.Where(x => x.AgentId == agentId.Trim());

            var hostnames = await db.Agents.AsNoTracking()
                .ToDictionaryAsync(x => x.AgentId, x => x.Hostname, ct);

            var grouped = await query
                .GroupBy(x => new { x.SourceIp, x.AgentId })
                .Select(g => new
                {
                    SourceIp = g.Key.SourceIp!,
                    g.Key.AgentId,
                    FailureCount = g.Count(),
                    FirstAttemptUtc = g.Min(x => x.OccurredAtUtc),
                    LastAttemptUtc = g.Max(x => x.OccurredAtUtc)
                })
                .OrderByDescending(x => x.FailureCount)
                .ThenByDescending(x => x.LastAttemptUtc)
                .Take(100)
                .ToListAsync(ct);

            var result = grouped
                .Select(x => new SshBruteForceSuspectDto(
                    x.SourceIp,
                    x.AgentId,
                    hostnames.GetValueOrDefault(x.AgentId),
                    x.FailureCount,
                    windowMinutes,
                    IsFlagged: x.FailureCount >= threshold,
                    x.FirstAttemptUtc,
                    x.LastAttemptUtc))
                .ToList();

            return Results.Ok(result);
        }).WithName("GetSshBruteForceSuspects");

        // 3. Thống kê nhanh KPI cho màn hình Logs (CK10)
        group.MapGet("/summary", async (
            [FromServices] IDbContextFactory<NetOpsDbContext>? dbFactory,
            string? agentId,
            int windowMinutes = 60,
            int threshold = LogIngestionService.DefaultFailureThreshold,
            CancellationToken ct = default) =>
        {
            windowMinutes = Math.Clamp(windowMinutes, 1, 24 * 60);
            var cutoff = DateTime.UtcNow.AddMinutes(-windowMinutes);

            await using var db = await dbFactory!.CreateDbContextAsync(ct);
            var query = db.AgentLogEntries.AsNoTracking()
                .Where(x => x.OccurredAtUtc >= cutoff);

            if (!string.IsNullOrWhiteSpace(agentId))
                query = query.Where(x => x.AgentId == agentId.Trim());

            var warnCount = await query.CountAsync(x => x.Level == "Warning", ct);
            var errCount = await query.CountAsync(x => x.Level == "Error", ct);
            var critCount = await query.CountAsync(x => x.Level == "Critical", ct);
            var sshFailCount = await query.CountAsync(x => x.IsSshAuthFailure, ct);
            var flaggedIps = await query
                .Where(x => x.IsSshAuthFailure && x.SourceIp != null)
                .GroupBy(x => new { x.SourceIp, x.AgentId })
                .CountAsync(g => g.Count() >= threshold, ct);

            return Results.Ok(new LogSummaryDto(
                windowMinutes, warnCount, errCount, critCount, sshFailCount, flaggedIps));
        }).WithName("GetAgentLogsSummary");

        return app;
    }
}