using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Shared;

namespace NetOps.Server.Services;

/// <summary>
/// Quản lý vòng đời lệnh, cắt output tối đa 128 KB UTF-8 từ CommandRoute và lưu audit_logs vào PostgreSQL.
/// </summary>
public sealed class CommandHistoryService(
    IMemoryCache cache,
    IDbContextFactory<NetOpsDbContext>? dbFactory = null,
    ILogger<CommandHistoryService>? logger = null)
{
    public const int MaxOutputBytes = 128 * 1024;
    public const int MaxCommandTextLength = 4096;
    public const int MaxNormalizedCommandLength = 512;

    public static string CacheKey(string commandId) => $"command:{commandId}";

    public static string NormalizeCommand(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText)) return string.Empty;
        var collapsed = string.Join(' ', commandText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length <= MaxNormalizedCommandLength ? collapsed : collapsed[..MaxNormalizedCommandLength];
    }

    /// <summary>
    /// Cắt chuỗi theo giới hạn byte UTF-8 và lùi khỏi continuation byte để không làm gãy ký tự đa byte.
    /// </summary>
    public static string TruncateUtf8(string? text, int maxBytes, out int byteCount, out bool truncated)
    {
        if (string.IsNullOrEmpty(text) || maxBytes <= 0)
        {
            byteCount = 0;
            truncated = !string.IsNullOrEmpty(text);
            return string.Empty;
        }

        var exactBytes = Encoding.UTF8.GetByteCount(text);
        if (exactBytes <= maxBytes)
        {
            byteCount = exactBytes;
            truncated = false;
            return text;
        }

        var bytes = Encoding.UTF8.GetBytes(text);
        var len = maxBytes;
        while (len > 0 && (bytes[len] & 0b1100_0000) == 0b1000_0000) len--;
        byteCount = len;
        truncated = true;
        return Encoding.UTF8.GetString(bytes, 0, len);
    }

    public bool TryGetRoute(string commandId, out CommandRoute? route) =>
        cache.TryGetValue(CacheKey(commandId), out route);

    public CommandRoute RegisterRoute(
        string commandId, AgentConnection conn, string desktopConnectionId, string requestedByUserId, TimeSpan ttl)
    {
        var route = new CommandRoute(desktopConnectionId, conn.AgentId, requestedByUserId);
        conn.ActiveCommandIds[commandId] = 0;

        cache.Set(CacheKey(commandId), route, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl + TimeSpan.FromSeconds(5),
            Priority = CacheItemPriority.NeverRemove
        });

        route.ArmTimeout(ttl, () => _ = FinishCommandAsync(
            commandId, conn.AgentId, "TimedOut", -1,
            "[ERROR] Hết thời gian chờ phản hồi từ Agent.", isError: true, CancellationToken.None, route, conn));

        return route;
    }

    public Task RecordSubmittedAsync(
        string commandId,
        string agentId,
        string commandText,
        int timeoutSeconds,
        ClaimsPrincipal? user,
        string actorRole,
        string? fallbackUserId,
        RegisterAgentRequest? agentInfo,
        CancellationToken ct = default)
    {
        var utcNow = DateTime.UtcNow;
        var rawCommand = commandText.Length <= MaxCommandTextLength ? commandText : commandText[..MaxCommandTextLength];
        var normalized = NormalizeCommand(rawCommand);
        var userId = user.GetUserId(fallbackUserId);

        return RunDbAsync(async db =>
        {
            var osPlatform = agentInfo is not null
                ? PostgresAgentRegistryStore.InferOsPlatform(agentInfo.OsDescription)
                : await db.Agents.Where(a => a.AgentId == agentId).Select(a => a.OsPlatform).FirstOrDefaultAsync(ct) ?? "Unknown";

            db.CommandExecutions.Add(new CommandExecutionEntity
            {
                CommandId = AuditDbExtensions.Truncate(commandId, 64, commandId),
                AgentId = AuditDbExtensions.Truncate(agentId, 128, agentId),
                ExecutionChannel = "Agent",
                CommandText = rawCommand,
                NormalizedCommand = normalized,
                OsPlatform = osPlatform,
                RequestedByUserId = userId,
                RequestedByUsername = user.GetUsername(userId),
                Status = "Queued",
                TimeoutSeconds = timeoutSeconds,
                CreatedAtUtc = utcNow
            });

            db.AddAuditLog(user, actorRole, "CommandSubmitted", "Agent", agentId,
                correlationId: commandId, details: new { commandId, normalizedCommand = normalized, timeoutSeconds }, fallbackUserId: fallbackUserId);

            await db.SaveChangesAsync(ct);
        }, "lưu Queued", commandId, ct);
    }

    public Task MarkDispatchedAsync(string commandId, CancellationToken ct = default)
    {
        var utcNow = DateTime.UtcNow;
        return RunDbAsync(db => db.CommandExecutions
            .Where(x => x.CommandId == commandId && x.Status == "Queued")
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, "Running")
                .SetProperty(x => x.StartedAtUtc, x => x.StartedAtUtc ?? utcNow), ct), "cập nhật Running", commandId, ct);
    }

    public Task RecordAuditOnlyAsync(
        ClaimsPrincipal? user, string actorRole, string action, string targetType, string targetId,
        string? correlationId = null, string outcome = "Succeeded", object? details = null, string? fallbackUserId = null) =>
        RunDbAsync(async db =>
        {
            db.AddAuditLog(user, actorRole, action, targetType, targetId, correlationId, outcome, details, fallbackUserId);
            await db.SaveChangesAsync();
        }, action, targetId, CancellationToken.None);

    public Task FinishCommandAsync(
        string commandId,
        string? expectedAgentId,
        string? status,
        int? exitCode,
        string? finalLine,
        bool isError,
        CancellationToken ct = default,
        CommandRoute? route = null,
        AgentConnection? conn = null)
    {
        var key = CacheKey(commandId);
        route ??= cache.Get<CommandRoute>(key);
        if (route is not null && expectedAgentId is not null && route.AgentId != expectedAgentId)
            return Task.CompletedTask;

        route?.CancelTimeout();
        conn?.ActiveCommandIds.TryRemove(commandId, out _);
        cache.Remove(key);

        string stdoutText = string.Empty, stderrText = string.Empty;
        int totalBytes = 0;
        bool isTruncated = false, stopRequested = false;

        if (route is not null)
        {
            (stdoutText, stderrText, totalBytes, isTruncated, stopRequested) = route.Drain(finalLine, isError);
        }
        else if (!string.IsNullOrEmpty(finalLine))
        {
            var truncatedText = TruncateUtf8(finalLine, MaxOutputBytes, out totalBytes, out isTruncated);
            if (isError) stderrText = truncatedText;
            else stdoutText = truncatedText;
        }

        var resolvedStatus = status ?? ResolveFinalStatus(exitCode, finalLine, stopRequested);

        return RunDbAsync(async db =>
        {
            var entity = await db.CommandExecutions.FindAsync([commandId], ct);
            if (entity is null || entity.CompletedAtUtc.HasValue) return;
            if (expectedAgentId is not null && entity.AgentId != expectedAgentId) return;

            entity.Status = resolvedStatus;
            entity.ExitCode = exitCode;
            entity.OutputText = stdoutText;
            entity.ErrorOutputText = stderrText;
            entity.OutputBytes = totalBytes;
            entity.IsOutputTruncated = isTruncated;
            entity.StartedAtUtc ??= entity.CreatedAtUtc;
            entity.CompletedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
        }, $"lưu {resolvedStatus}", commandId, ct);
    }

    public async Task MarkConnectionDisconnectedAsync(AgentConnection connection, CancellationToken ct = default)
    {
        foreach (var commandId in connection.ActiveCommandIds.Keys)
        {
            if (connection.ActiveCommandIds.TryRemove(commandId, out _))
            {
                await FinishCommandAsync(commandId, connection.AgentId, "AgentOffline", -1,
                    "[ERROR] Agent mất kết nối trong khi đang thực thi lệnh.", isError: true, ct, conn: connection);
            }
        }
    }

    public async Task<int> RecoverInterruptedOnStartupAsync(CancellationToken ct = default)
    {
        if (dbFactory is null) return 0;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var utcNow = DateTime.UtcNow;
        return await db.CommandExecutions
            .Where(x => x.Status == "Queued" || x.Status == "Running")
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Status, "Interrupted")
                .SetProperty(x => x.CompletedAtUtc, utcNow), ct);
    }

    private async Task RunDbAsync(Func<NetOpsDbContext, Task> work, string op, string targetId, CancellationToken ct)
    {
        if (dbFactory is null) return;
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            await work(db);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Không thể {Op} cho {TargetId}.", op, targetId);
        }
    }

    private static string ResolveFinalStatus(int? exitCode, string? finalLine, bool stopRequested)
    {
        if (exitCode == 0) return "Completed";
        if (exitCode == -2 || stopRequested) return "Cancelled";
        if (exitCode == -1 && !string.IsNullOrEmpty(finalLine) && finalLine.Contains("Timeout", StringComparison.OrdinalIgnoreCase))
            return "TimedOut";
        return "Failed";
    }
}
