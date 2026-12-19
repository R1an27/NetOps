using System.Net;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NetOps.Server.Data;
using NetOps.Server.Data.Entities;
using NetOps.Server.Endpoints;
using NetOps.Server.Hubs;
using NetOps.Shared;

namespace NetOps.Server.Services;

public sealed class LogIngestionService
{
    public const string SshBruteForceMetricType = "ssh_bruteforce";
    public const int DefaultWindowMinutes = 5;
    public const int DefaultFailureThreshold = 5;
    private const int MaxEntriesPerBatch = 100;

    private readonly IDbContextFactory<NetOpsDbContext>? _dbFactory;
    private readonly IHubContext<NetOpsHub> _desktopHub;
    private readonly ILogger<LogIngestionService> _logger;
    private readonly SemaphoreSlim _alertLock = new(1, 1);

    public LogIngestionService(
        IHubContext<NetOpsHub> desktopHub,
        ILogger<LogIngestionService> logger,
        IDbContextFactory<NetOpsDbContext>? dbFactory = null)
    {
        _dbFactory = dbFactory;
        _desktopHub = desktopHub;
        _logger = logger;
    }

    public async Task IngestAsync(string agentId, IReadOnlyList<AgentLogItemDto>? entries, CancellationToken ct)
    {
        if (_dbFactory is null || entries is null || entries.Count == 0)
            return;

        var utcNow = DateTime.UtcNow;
        var toInsert = new List<AgentLogEntryEntity>();
        var suspectIps = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in entries.Take(MaxEntriesPerBatch))
        {
            if (string.IsNullOrWhiteSpace(item.Message))
                continue;

            // Chạy lại bộ phân tích phía Server để đảm bảo tin cậy
            var (detectedSsh, detectedIp) = SshLogAnalyzer.Analyze(item.Source, item.Message);
            var isSshFail = item.IsSshAuthFailure || detectedSsh;

            string? validIp = null;
            var candidateIp = !string.IsNullOrWhiteSpace(item.SourceIp) ? item.SourceIp.Trim() : detectedIp;
            if (!string.IsNullOrWhiteSpace(candidateIp) && IPAddress.TryParse(candidateIp, out var parsedIp))
                validIp = parsedIp.ToString();

            var level = NormalizeLevel(item.Level, isSshFail);
            var occurredAtUtc = item.OccurredAtUtc.Year >= 2000
                ? DateTime.SpecifyKind(item.OccurredAtUtc.ToUniversalTime(), DateTimeKind.Utc)
                : utcNow;

            toInsert.Add(new AgentLogEntryEntity
            {
                AgentId = agentId,
                Source = AuditDbExtensions.Truncate(item.Source, 128, "system"),
                Level = level,
                Message = AuditDbExtensions.Truncate(item.Message, 4000, string.Empty),
                SourceIp = validIp,
                IsSshAuthFailure = isSshFail,
                OccurredAtUtc = occurredAtUtc,
                IngestedAtUtc = utcNow
            });

            if (isSshFail && !string.IsNullOrWhiteSpace(validIp))
                suspectIps.Add(validIp);
        }

        if (toInsert.Count == 0)
            return;

        var notifications = new List<AlertNotificationDto>();

        await _alertLock.WaitAsync(ct);
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);

            var agent = await db.Agents.AsNoTracking()
                .Where(x => x.AgentId == agentId)
                .Select(x => new { x.AgentId, x.Hostname })
                .FirstOrDefaultAsync(ct);

            if (agent is null)
                return;

            db.AgentLogEntries.AddRange(toInsert);
            await db.SaveChangesAsync(ct);

            _logger.LogInformation(
                "Da luu {Count} dong log CK09 tu Agent {AgentId} ({SshFailCount} SSH auth failure).",
                toInsert.Count, agentId, toInsert.Count(x => x.IsSshAuthFailure));

            // Kiểm tra brute-force SSH cho từng IP vừa phát sinh lỗi đăng nhập
            if (suspectIps.Count > 0)
            {
                var windowStart = utcNow.AddMinutes(-DefaultWindowMinutes);
                foreach (var ip in suspectIps)
                {
                    var failCount = await db.AgentLogEntries.AsNoTracking()
                        .CountAsync(x =>
                            x.AgentId == agentId
                            && x.IsSshAuthFailure
                            && x.SourceIp == ip
                            && x.OccurredAtUtc >= windowStart, ct);

                    if (failCount < DefaultFailureThreshold)
                        continue;

                    var summary = AuditDbExtensions.Truncate(
                        $"Phát hiện IP {ip} dò mật khẩu SSH ({failCount} lần/{DefaultWindowMinutes}p) trên {agent.Hostname}",
                        512,
                        $"SSH brute-force từ {ip}");

                    var ipMarker = $"IP {ip} ";

                    // Chống spam: kiểm tra đã có alert Firing/Acknowledged cho IP này trên máy này chưa
                    var existing = await db.AlertEvents
                        .Where(x => x.AgentId == agentId
                            && x.MetricType == SshBruteForceMetricType
                            && (x.Status == "Firing" || x.Status == "Acknowledged")
                            && x.Summary.Contains(ipMarker))
                        .OrderByDescending(x => x.FiredAtUtc)
                        .FirstOrDefaultAsync(ct);

                    if (existing is not null)
                    {
                        existing.MetricValue = failCount;
                        existing.Summary = summary;
                        existing.LastNotifiedAtUtc = utcNow;
                    }
                    else
                    {
                        var ev = new AlertEventEntity
                        {
                            Id = Guid.NewGuid(),
                            AgentId = agentId,
                            MetricType = SshBruteForceMetricType,
                            MetricValue = failCount,
                            ThresholdValue = DefaultFailureThreshold,
                            Status = "Firing",
                            Severity = "Critical",
                            Summary = summary,
                            FiredAtUtc = utcNow,
                            LastNotifiedAtUtc = utcNow
                        };
                        db.AlertEvents.Add(ev);

                        _logger.LogWarning("Canh bao CK09: {Summary}", summary);

                        notifications.Add(new AlertNotificationDto(
                            "Fired",
                            new AlertEventDto(
                                ev.Id, ev.RuleId, "SshBruteForce", ev.AgentId, agent.Hostname,
                                ev.MetricType, ev.MetricValue, ev.ThresholdValue,
                                ev.Status, ev.Severity, ev.Summary,
                                ev.FiredAtUtc, ev.LastNotifiedAtUtc,
                                ev.AcknowledgedBy, ev.AcknowledgedAtUtc, ev.ResolvedAtUtc),
                            utcNow));
                    }
                }

                if (db.ChangeTracker.HasChanges())
                    await db.SaveChangesAsync(ct);
            }
        }
        finally
        {
            _alertLock.Release();
        }

        // Bắn cảnh báo realtime tới Desktop (tái sử dụng đúng kênh CK06)
        foreach (var dto in notifications)
        {
            try
            {
                await _desktopHub.Clients
                    .Group(AlertEndpoints.DesktopAlertGroup)
                    .SendAsync("AlertNotification", dto, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Khong gui duoc canh bao SSH brute-force toi Desktop.");
            }
        }
    }

    private static string NormalizeLevel(string? level, bool isSshFailure)
    {
        if (string.Equals(level, "Critical", StringComparison.OrdinalIgnoreCase)) return "Critical";
        if (string.Equals(level, "Error", StringComparison.OrdinalIgnoreCase)) return "Error";
        if (string.Equals(level, "Warning", StringComparison.OrdinalIgnoreCase)) return "Warning";
        return isSshFailure ? "Warning" : "Error";
    }
}
