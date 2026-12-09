using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Shared;

namespace NetOps.Server.Services;

/// <summary>
/// Dịch vụ nền (PeriodicTimer) tự đánh giá ngưỡng CPU/RAM/Disk, Agent mất kết nối >30s, lọc Stale và chống spam/trùng.
/// </summary>
public sealed class AlertMonitorService(
    AgentConnectionManager connections,
    AlertNotificationService notifier,
    IOptions<AlertingOptions> options,
    ILogger<AlertMonitorService> logger,
    IDbContextFactory<NetOpsDbContext>? dbFactory = null,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private readonly AlertingOptions _options = options.Value;
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly DateTime _startedAtUtc = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
    private readonly ConcurrentDictionary<(Guid RuleId, string AgentId), DateTime> _breachSinceUtc = new();
    private readonly SemaphoreSlim _evalLock = new(1, 1);
    private DateTime _lastAgentDbSyncUtc = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled || dbFactory is null) return;

        try { await EnsureDefaultRulesAsync(stoppingToken); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Không thể khởi tạo 4 alert rules mặc định lúc khởi động.");
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(2, _options.EvaluationIntervalSeconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await EvaluateOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Lỗi chu kỳ đánh giá cảnh báo CK06."); }
        }
    }

    public async Task EnsureDefaultRulesAsync(CancellationToken ct = default)
    {
        if (dbFactory is null || !_options.SeedDefaultRules) return;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.AlertRules.AnyAsync(ct)) return;

        var now = _time.GetUtcNow().UtcDateTime;
        AlertRuleEntity MakeRule(string name, string metric, string op, double threshold, int duration, string severity) => new()
        {
            Id = Guid.NewGuid(), Name = name, MetricType = metric, Operator = op, ThresholdValue = threshold,
            ForDurationSeconds = duration, Severity = severity, NotifyDesktop = true, NotifyExternal = true,
            IsEnabled = true, CreatedBy = "system", CreatedAtUtc = now, UpdatedAtUtc = now
        };

        var rules = new[]
        {
            MakeRule("High CPU Usage (> 85%)", "cpu_percent", "GreaterThan", 85, 30, "Warning"),
            MakeRule("High RAM Usage (> 85%)", "memory_percent", "GreaterThan", 85, 30, "Warning"),
            MakeRule("Low Disk Space (< 10 GB)", "disk_free_gb", "LessThan", 10, 60, "Critical"),
            MakeRule("Agent Offline (> 30s)", "agent_offline", "GreaterThan", 30, 0, "Critical")
        };

        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.AlertRules.AddRange(rules);
            await db.SaveChangesAsync(ct);

            if (rules[3].ForDurationSeconds != 0)
            {
                rules[3].ForDurationSeconds = 0;
                await db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
        });
    }

    public async Task EvaluateOnceAsync(CancellationToken ct = default)
    {
        if (dbFactory is null) return;

        await _evalLock.WaitAsync(ct);
        try
        {
            var utcNow = _time.GetUtcNow().UtcDateTime;
            await using var db = await dbFactory.CreateDbContextAsync(ct);

            if ((utcNow - _lastAgentDbSyncUtc).TotalSeconds >= 60)
            {
                _lastAgentDbSyncUtc = utcNow;
                var activeIds = connections.GetActiveConnections().Select(c => c.AgentId).ToList();
                if (activeIds.Count > 0)
                {
                    await db.Agents.Where(a => activeIds.Contains(a.AgentId))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(a => a.LastSeenUtc, utcNow)
                            .SetProperty(a => a.UpdatedAtUtc, utcNow), ct);
                }
            }

            var rules = await db.AlertRules.Where(x => x.IsEnabled).AsNoTracking().ToListAsync(ct);
            if (rules.Count == 0) return;

            var agents = await db.Agents.AsNoTracking().ToListAsync(ct);
            if (agents.Count == 0) return;

            var openList = await db.AlertEvents.Where(x => x.Status == "Firing" || x.Status == "Acknowledged").ToListAsync(ct);
            var openEvents = new Dictionary<(Guid RuleId, string AgentId), AlertEventEntity>();
            foreach (var ev in openList.OrderByDescending(x => x.FiredAtUtc))
            {
                if (ev.RuleId is { } rid) openEvents.TryAdd((rid, ev.AgentId), ev);
            }

            var pending = new List<(AlertNotificationDto Notification, bool NotifyDesktop, bool NotifyExternal)>();
            foreach (var rule in rules)
            {
                foreach (var agent in agents)
                {
                    if (!string.IsNullOrWhiteSpace(rule.AgentId) && rule.AgentId != agent.AgentId) continue;

                    openEvents.TryGetValue((rule.Id, agent.AgentId), out var openEvent);
                    if (rule.MetricType == "agent_offline")
                        EvaluateOffline(db, rule, agent, openEvent, utcNow, pending);
                    else
                        EvaluateResource(db, rule, agent, openEvent, utcNow, pending);
                }
            }

            if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);

            foreach (var (notification, notifyDesktop, notifyExternal) in pending)
                await notifier.NotifyAsync(notification, notifyDesktop, notifyExternal, ct);
        }
        finally
        {
            _evalLock.Release();
        }
    }

    private void EvaluateOffline(
        NetOpsDbContext db, AlertRuleEntity rule, AgentEntity agent, AlertEventEntity? openEvent,
        DateTime utcNow, List<(AlertNotificationDto, bool, bool)> pending)
    {
        var hasConn = connections.TryGetConnection(agent.AgentId, out var conn) && conn is not null;
        var lastSeenUtc = hasConn
            ? conn!.LastHeartbeatUtc
            : connections.TryGetLastSeenUtc(agent.AgentId, out var memSeen) && memSeen > agent.LastSeenUtc
                ? memSeen
                : agent.LastSeenUtc;

        var offlineSeconds = Math.Max(0.0, (utcNow - lastSeenUtc).TotalSeconds);
        if (hasConn && offlineSeconds <= _options.StaleAfterSeconds)
        {
            _breachSinceUtc.TryRemove((rule.Id, agent.AgentId), out _);
            if (openEvent is not null)
                ResolveEvent(openEvent, rule, agent, 0.0, utcNow, $"Agent {agent.Hostname} đã kết nối lại.", pending);
            return;
        }

        if (openEvent is null && (utcNow - _startedAtUtc).TotalSeconds < _options.StartupGraceSeconds)
            return;

        ApplyThresholdResult(db, rule, agent, openEvent, Math.Round(offlineSeconds, 1), utcNow,
            $"Agent {agent.Hostname} không còn vượt ngưỡng offline.", pending);
    }

    private void EvaluateResource(
        NetOpsDbContext db, AlertRuleEntity rule, AgentEntity agent, AlertEventEntity? openEvent,
        DateTime utcNow, List<(AlertNotificationDto, bool, bool)> pending)
    {
        var value = ReadFreshMetric(rule.MetricType, agent, utcNow);
        if (value is null)
        {
            // Stale (>30s) hoặc Unavailable -> reset bộ đếm, KHÔNG bắn giả và KHÔNG resolve nhầm.
            _breachSinceUtc.TryRemove((rule.Id, agent.AgentId), out _);
            return;
        }

        ApplyThresholdResult(db, rule, agent, openEvent, value.Value, utcNow,
            $"{rule.Name} đã trở về mức bình thường ({value.Value:0.##}).", pending);
    }

    private double? ReadFreshMetric(string metricType, AgentEntity agent, DateTime utcNow)
    {
        if (!connections.TryGetConnection(agent.AgentId, out var conn) || conn?.LatestHeartbeat is not { } hb) return null;
        if ((utcNow - conn.LastHeartbeatUtc).TotalSeconds > _options.StaleAfterSeconds) return null;

        return metricType switch
        {
            "cpu_percent" when double.IsFinite(hb.CpuUsagePercent) => Math.Round(Math.Clamp(hb.CpuUsagePercent, 0, 100), 1),
            "memory_percent" when agent.TotalMemoryBytes > 0 && hb.MemoryUsedBytes >= 0
                => Math.Round(Math.Clamp(hb.MemoryUsedBytes * 100.0 / agent.TotalMemoryBytes, 0, 100), 1),
            "disk_free_gb" when hb.DiskFreeBytes >= 0 => Math.Round(hb.DiskFreeBytes / (1024.0 * 1024.0 * 1024.0), 2),
            _ => null
        };
    }

    private void ApplyThresholdResult(
        NetOpsDbContext db, AlertRuleEntity rule, AgentEntity agent, AlertEventEntity? openEvent,
        double value, DateTime utcNow, string resolvedSummary, List<(AlertNotificationDto, bool, bool)> pending)
    {
        var key = (rule.Id, agent.AgentId);
        var breached = rule.Operator switch
        {
            "GreaterThan" => value > rule.ThresholdValue,
            "GreaterThanOrEqual" => value >= rule.ThresholdValue,
            "LessThan" => value < rule.ThresholdValue,
            "LessThanOrEqual" => value <= rule.ThresholdValue,
            _ => false
        };

        if (!breached)
        {
            _breachSinceUtc.TryRemove(key, out _);
            if (openEvent is not null) ResolveEvent(openEvent, rule, agent, value, utcNow, resolvedSummary, pending);
            return;
        }

        if (openEvent is not null)
        {
            if (openEvent.Status != "Firing") return;

            var lastSent = openEvent.LastNotifiedAtUtc ?? openEvent.FiredAtUtc;
            if ((utcNow - lastSent).TotalSeconds < _options.RepeatCooldownSeconds) return;

            openEvent.MetricValue = value;
            openEvent.Summary = BuildSummary(rule, agent, value);
            openEvent.LastNotifiedAtUtc = utcNow;
            pending.Add((new AlertNotificationDto("Reminder", ToEventDto(openEvent, rule.Name, agent.Hostname), utcNow), rule.NotifyDesktop, rule.NotifyExternal));
            return;
        }

        var since = _breachSinceUtc.GetOrAdd(key, utcNow);
        if ((utcNow - since).TotalSeconds < rule.ForDurationSeconds) return;

        var ev = new AlertEventEntity
        {
            Id = Guid.NewGuid(), RuleId = rule.Id, AgentId = agent.AgentId, MetricType = rule.MetricType,
            MetricValue = value, ThresholdValue = rule.ThresholdValue, Status = "Firing", Severity = rule.Severity,
            Summary = BuildSummary(rule, agent, value), FiredAtUtc = utcNow, LastNotifiedAtUtc = utcNow
        };
        db.AlertEvents.Add(ev);
        pending.Add((new AlertNotificationDto("Fired", ToEventDto(ev, rule.Name, agent.Hostname), utcNow), rule.NotifyDesktop, rule.NotifyExternal));
    }

    private static void ResolveEvent(
        AlertEventEntity openEvent, AlertRuleEntity rule, AgentEntity agent, double value, DateTime utcNow,
        string summary, List<(AlertNotificationDto, bool, bool)> pending)
    {
        openEvent.Status = "Resolved";
        openEvent.MetricValue = value;
        openEvent.Summary = summary;
        openEvent.ResolvedAtUtc = utcNow;
        pending.Add((new AlertNotificationDto("Resolved", ToEventDto(openEvent, rule.Name, agent.Hostname), utcNow), rule.NotifyDesktop, rule.NotifyExternal));
    }

    private static string BuildSummary(AlertRuleEntity rule, AgentEntity agent, double value) =>
        rule.MetricType == "agent_offline"
            ? $"Agent {agent.Hostname} ({agent.AgentId}) mất kết nối {value:0.#}s (ngưỡng > {rule.ThresholdValue:0.#}s)."
            : $"{rule.Name}: {agent.Hostname} đạt {value:0.##} (ngưỡng {rule.Operator} {rule.ThresholdValue:0.##}).";

    internal static AlertEventDto ToEventDto(AlertEventEntity x, string? ruleName, string? hostname) => new(
        x.Id, x.RuleId, ruleName, x.AgentId, hostname, x.MetricType, x.MetricValue, x.ThresholdValue,
        x.Status, x.Severity, x.Summary, x.FiredAtUtc, x.LastNotifiedAtUtc, x.AcknowledgedBy, x.AcknowledgedAtUtc, x.ResolvedAtUtc);
}
