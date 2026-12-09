using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Shared;

namespace NetOps.Server.Services;

/// <summary>
/// Quản lý vòng đời ghi nhận lệnh và gom output trong RAM tối đa 128 KB UTF-8 trước khi lưu vào PostgreSQL.
/// </summary>
public sealed partial class CommandHistoryService(
    IDbContextFactory<NetOpsDbContext>? dbFactory = null,
    ILogger<CommandHistoryService>? logger = null)
{
    public const int MaxOutputBytes = 128 * 1024;
    public const int MaxCommandTextLength = 4096;
    public const int MaxNormalizedCommandLength = 512;

    private sealed class OutputBuffer(string agentId, string connectionId, DateTime expiresAtUtc)
    {
        public string AgentId { get; } = agentId;
        public string ConnectionId { get; } = connectionId;
        public DateTime ExpiresAtUtc { get; } = expiresAtUtc;
        public object Sync { get; } = new();
        public StringBuilder Stdout { get; } = new();
        public StringBuilder Stderr { get; } = new();
        public int TotalBytes { get; set; }
        public bool IsTruncated { get; set; }
        public DateTime? StartedAtUtc { get; set; }
        public bool StopRequested { get; set; }
    }

    private readonly ConcurrentDictionary<string, OutputBuffer> _buffers = new(StringComparer.Ordinal);

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static string NormalizeCommand(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText)) return string.Empty;
        var collapsed = MultiSpaceRegex().Replace(commandText.Trim(), " ");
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

        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= maxBytes)
        {
            byteCount = bytes.Length;
            truncated = false;
            return text;
        }

        var len = maxBytes;
        while (len > 0 && (bytes[len] & 0b1100_0000) == 0b1000_0000) len--;
        byteCount = len;
        truncated = true;
        return Encoding.UTF8.GetString(bytes, 0, len);
    }

    public async Task RecordSubmittedAsync(
        string commandId,
        string agentId,
        string connectionId,
        string commandText,
        int timeoutSeconds,
        ClaimsPrincipal? user,
        string actorRole,
        string? fallbackUserId,
        RegisterAgentRequest? agentInfo,
        CancellationToken ct = default)
    {
        if (dbFactory is null) return;

        var utcNow = DateTime.UtcNow;
        foreach (var (id, buf) in _buffers)
        {
            if (buf.ExpiresAtUtc < utcNow) _buffers.TryRemove(id, out _);
        }

        var rawCommand = commandText.Trim();
        if (rawCommand.Length > MaxCommandTextLength) rawCommand = rawCommand[..MaxCommandTextLength];
        var normalized = NormalizeCommand(rawCommand);
        var userId = user.GetUserId(fallbackUserId);

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.CommandExecutions.Add(new CommandExecutionEntity
            {
                CommandId = AuditDbExtensions.Truncate(commandId, 64, commandId),
                AgentId = AuditDbExtensions.Truncate(agentId, 128, agentId),
                ExecutionChannel = "Agent",
                CommandText = rawCommand,
                NormalizedCommand = normalized,
                OsPlatform = PostgresAgentRegistryStore.InferOsPlatform(agentInfo?.OsDescription),
                RequestedByUserId = userId,
                RequestedByUsername = user.GetUsername(userId),
                Status = "Queued",
                TimeoutSeconds = timeoutSeconds,
                CreatedAtUtc = utcNow
            });

            db.AddAuditLog(user, actorRole, "CommandSubmitted", "Agent", agentId,
                correlationId: commandId, details: new { commandId, normalizedCommand = normalized, timeoutSeconds }, fallbackUserId: fallbackUserId);

            await db.SaveChangesAsync(ct);
            _buffers[commandId] = new OutputBuffer(agentId, connectionId, utcNow.AddSeconds(timeoutSeconds + 60));
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Không thể lưu trạng thái Queued cho lệnh {CommandId}.", commandId);
        }
    }

    public async Task MarkDispatchedAsync(string commandId, CancellationToken ct = default)
    {
        var utcNow = DateTime.UtcNow;
        if (_buffers.TryGetValue(commandId, out var buffer))
        {
            lock (buffer.Sync) buffer.StartedAtUtc ??= utcNow;
        }

        if (dbFactory is null) return;

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            await db.CommandExecutions
                .Where(x => x.CommandId == commandId && x.Status == "Queued")
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, "Running")
                    .SetProperty(x => x.StartedAtUtc, x => x.StartedAtUtc ?? utcNow), ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Không thể cập nhật Running cho lệnh {CommandId}.", commandId);
        }
    }

    public void MarkStopRequested(string commandId)
    {
        if (_buffers.TryGetValue(commandId, out var buffer))
        {
            lock (buffer.Sync) buffer.StopRequested = true;
        }
    }

    public async Task RecordAuditOnlyAsync(
        ClaimsPrincipal? user, string actorRole, string action, string targetType, string targetId,
        string? correlationId = null, string outcome = "Succeeded", object? details = null, string? fallbackUserId = null)
    {
        if (dbFactory is null) return;
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            db.AddAuditLog(user, actorRole, action, targetType, targetId, correlationId, outcome, details, fallbackUserId);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Không thể ghi audit {Action} cho {TargetId}.", action, targetId);
        }
    }

    public void AppendOutputChunk(string commandId, string agentId, string? line, bool isError)
    {
        if (string.IsNullOrEmpty(line)) return;
        if (!_buffers.TryGetValue(commandId, out var buffer) || buffer.AgentId != agentId) return;

        lock (buffer.Sync) AppendLineInternal(buffer, line, isError);
    }

    public Task CompleteFromAgentAsync(CommandOutput output, CancellationToken ct = default) =>
        FinishCommandAsync(output.CommandId, output.AgentId, status: null, output.ExitCode, output.OutputLine, output.IsError, ct);

    public Task FinishWithErrorAsync(string commandId, string? expectedAgentId, string status, int? exitCode, string message, CancellationToken ct = default) =>
        FinishCommandAsync(commandId, expectedAgentId, status, exitCode, message, isError: true, ct);

    public async Task MarkConnectionDisconnectedAsync(string agentId, string connectionId, CancellationToken ct = default)
    {
        var ids = _buffers
            .Where(kv => kv.Value.AgentId == agentId && kv.Value.ConnectionId == connectionId)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var commandId in ids)
        {
            await FinishWithErrorAsync(commandId, agentId, "AgentOffline", -1,
                "[ERROR] Agent mất kết nối trong khi đang thực thi lệnh.", ct);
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

    private async Task FinishCommandAsync(
        string commandId,
        string? expectedAgentId,
        string? status,
        int? exitCode,
        string? finalLine,
        bool isError,
        CancellationToken ct)
    {
        if (_buffers.TryGetValue(commandId, out var existing) && expectedAgentId is not null && existing.AgentId != expectedAgentId)
            return;

        if (dbFactory is null)
        {
            _buffers.TryRemove(commandId, out _);
            return;
        }

        string stdoutText = string.Empty, stderrText = string.Empty;
        int totalBytes = 0;
        bool isTruncated = false, stopRequested = false;
        DateTime? startedAtUtc = null;

        if (_buffers.TryRemove(commandId, out var buffer))
        {
            lock (buffer.Sync)
            {
                if (!string.IsNullOrEmpty(finalLine)) AppendLineInternal(buffer, finalLine, isError);
                stdoutText = buffer.Stdout.ToString();
                stderrText = buffer.Stderr.ToString();
                totalBytes = buffer.TotalBytes;
                isTruncated = buffer.IsTruncated;
                startedAtUtc = buffer.StartedAtUtc;
                stopRequested = buffer.StopRequested;
            }
        }
        else if (!string.IsNullOrEmpty(finalLine))
        {
            var truncatedText = TruncateUtf8(finalLine, MaxOutputBytes, out totalBytes, out isTruncated);
            if (isError) stderrText = truncatedText;
            else stdoutText = truncatedText;
        }

        var resolvedStatus = status ?? ResolveFinalStatus(exitCode, finalLine, stopRequested);

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var entity = await db.CommandExecutions.FindAsync([commandId], ct);
            if (entity is null || entity.CompletedAtUtc.HasValue) return;
            if (expectedAgentId is not null && entity.AgentId != expectedAgentId) return;

            entity.Status = resolvedStatus;
            entity.ExitCode = exitCode;
            entity.OutputText = stdoutText;
            entity.ErrorOutputText = stderrText;
            entity.OutputBytes = totalBytes;
            entity.IsOutputTruncated = isTruncated;
            entity.StartedAtUtc ??= startedAtUtc ?? entity.CreatedAtUtc;
            entity.CompletedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Không thể lưu kết quả {Status} cho lệnh {CommandId}.", resolvedStatus, commandId);
        }
    }

    private static void AppendLineInternal(OutputBuffer buffer, string line, bool isError)
    {
        var remaining = MaxOutputBytes - buffer.TotalBytes;
        if (remaining <= 0)
        {
            buffer.IsTruncated = true;
            return;
        }

        var normalized = line.EndsWith('\n') ? line : line + "\n";
        var fitting = TruncateUtf8(normalized, remaining, out var addedBytes, out var wasTruncated);
        if (addedBytes > 0)
        {
            (isError ? buffer.Stderr : buffer.Stdout).Append(fitting);
            buffer.TotalBytes += addedBytes;
        }

        if (wasTruncated) buffer.IsTruncated = true;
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
